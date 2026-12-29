'use strict';
/* The web engine helper: Electron, off-screen, one per app process, started by pogueweb.dll (dlls/pogueweb in Wine).
 * It has no window on any screen: pages are drawn in memory and their pictures given to the app's own window.
 *
 * Messages come and go through descriptor 3, a socket: a header of six 32-bit numbers (size of the data, type, page, id,
 * flags, status) and the data (numbers; strings as their length and UTF-16; all padded to 4 bytes). See
 * include/wine/webengine.h. A page's kind says which script it is given to: uwpweb.js, mshtml.js or webview2.js. */
const { app } = require('electron');
const fs = require('fs');
const net = require('net');
const path = require('path');

const PROTOCOL = 1;
const FLAG_CALL = 1, FLAG_REPLY = 2;
const T = { CONFIG: 1, OPEN: 2, CLOSE: 3, READY: 4, DIED: 5, LOG: 6, NET: 7 };
const wire = require('./wire.js');
const { Reader, Writer, E_FAIL, E_ABORT, config } = wire;

/* ---- the socket ---- */

const socket = new net.Socket({ fd: 3, readable: true, writable: true });
const calls = new Map();   // our calls waiting for the app's reply
let lastCall = 0;

function send(type, page, id, flags, status, writer) {
  const header = Buffer.allocUnsafe(24), size = writer ? writer.size : 0;
  header.writeUInt32LE(size, 0); header.writeUInt32LE(type, 4); header.writeUInt32LE(page, 8);
  header.writeUInt32LE(id, 12); header.writeUInt32LE(flags, 16); header.writeInt32LE(status | 0, 20);
  socket.cork();
  socket.write(header);
  if (writer) for (const part of writer.parts) socket.write(part);
  socket.uncork();
}

function log(level, text) {
  const w = new Writer().u32(level).str(text);
  send(T.LOG, 0, 0, 0, 0, w);
}
wire.log = log;

/* what a page's script gets to talk to the app with */
class Channel {
  constructor(id, shared) { this.id = id; this.shared = shared; this.closed = false; }
  post(type, fill) { if (this.closed) return; const w = new Writer(); if (fill) fill(w); send(type, this.id, 0, 0, 0, w); }
  /* resolves to { status, r (a Reader) }: never rejects */
  call(type, fill) {
    if (this.closed) return Promise.resolve({ status: E_ABORT, r: new Reader(Buffer.alloc(0)) });
    const w = new Writer(), id = ++lastCall;
    if (fill) fill(w);
    return new Promise(done => { calls.set(id, { done, page: this.id }); send(type, this.id, id, FLAG_CALL, 0, w); });
  }
  reply(id, status, fill) { if (!id) return; const w = new Writer(); if (fill) fill(w); send(0, this.id, id, FLAG_REPLY, status, w); }
  log(level, text) { log(level, `page ${this.id}: ${text}`); }
}

const kinds = { 1: './uwpweb.js', 2: './mshtml.js', 3: './webview2.js' };
const { pages } = require('./pages.js');

function closePage(id) {
  const page = pages.get(id);
  if (!page) return;
  pages.delete(id);
  page.channel.closed = true;
  for (const [call, c] of calls) if (c.page === id) { calls.delete(call); c.done({ status: E_ABORT, r: new Reader(Buffer.alloc(0)) }); }
  try { page.close(); } catch (e) { log(2, `closing page ${id}: ${e.stack}`); }
  if (page.channel.shared !== -1) fs.closeSync(page.channel.shared);
}

function receive(type, id, call, flags, status, data) {
  if (flags & FLAG_REPLY) {
    const c = calls.get(call);
    if (c) { calls.delete(call); c.done({ status, r: new Reader(data) }); }
    return;
  }
  const r = new Reader(data);
  if (type === T.CONFIG) {
    r.u32();
    config.language = r.str();
    config.offline = !!r.u32();
    config.blocked = Array.from({ length: r.u32() }, () => r.str().toLowerCase()).filter(Boolean);
    config.drives = new Map(Array.from({ length: r.u32() }, () => [r.str().toLowerCase(), r.str()]));
    return;
  }
  if (type === T.OPEN) {
    const kind = r.u32(), fd = r.i32();
    let shared = -1;
    try { if (fd >= 0) shared = fs.openSync(`/proc/${process.ppid}/fd/${fd}`, 'r+'); } catch (e) { log(2, `no shared memory: ${e.message}`); }
    const channel = new Channel(id, shared);
    try {
      const Page = require(kinds[kind]).Page;
      const page = new Page(channel, config);
      page.channel = channel;
      pages.set(id, page);
    } catch (e) { log(2, `page of kind ${kind}: ${e.stack}`); }
    return;
  }
  if (type === T.CLOSE) { closePage(id); return; }
  const page = pages.get(id);
  if (!page) { if (flags & FLAG_CALL) send(0, id, call, FLAG_REPLY, E_FAIL, null); return; }
  try {
    const done = page.message(type, r, flags & FLAG_CALL ? call : 0);
    if (done && done.catch) done.catch(e => failed(e));
  } catch (e) { failed(e); }
  function failed(e) {
    log(2, `message ${type}: ${e.stack}`);
    if (flags & FLAG_CALL) page.channel.reply(call, E_FAIL);
  }
}

let have = [], length = 0, wanted = 24, header = null;
function take(n) {
  if (have[0].length === n) { length -= n; return have.shift(); }
  const all = have.length === 1 ? have[0] : Buffer.concat(have);
  have = all.length > n ? [all.subarray(n)] : [];
  length -= n;
  return all.subarray(0, n);
}

/* nothing is sent to a page's script before Electron is ready */
function start() {
  socket.on('data', chunk => {
    have.push(chunk);
    length += chunk.length;
    while (length >= wanted) {
      if (!header) {
        const h = take(24);
        header = { size: h.readUInt32LE(0), type: h.readUInt32LE(4), page: h.readUInt32LE(8), id: h.readUInt32LE(12), flags: h.readUInt32LE(16), status: h.readInt32LE(20) };
        wanted = header.size;
        if (wanted) continue;
      }
      const h = header, data = wanted ? take(wanted) : Buffer.alloc(0);
      header = null;
      wanted = 24;
      receive(h.type, h.page, h.id, h.flags, h.status, data);
    }
  });
  send(T.READY, 0, 0, 0, 0, new Writer().u32(PROTOCOL).str(process.versions.chrome));
}

/* the app has ended (or closed its last page for good): what pages stored is written out, then we go too */
let ending = false;
async function end() {
  if (ending) return;
  ending = true;
  const { sessions, copied } = require('./sessions.js');
  await copied();       // a finished download on its way to where the app wants it
  setTimeout(() => process.kill(process.pid, 'SIGKILL'), 700).unref();
  for (const id of [...pages.keys()]) closePage(id);
  for (const s of sessions) { try { s.flushStorageData(); await s.cookies.flushStore(); } catch (e) {} }
  await new Promise(done => setTimeout(done, 100));
  process.kill(process.pid, 'SIGKILL');   // app.exit() waits for services that aren't there
}
socket.on('end', end);
socket.on('error', end);
socket.on('close', end);
process.on('SIGTERM', end);
process.on('uncaughtException', e => log(2, `uncaught: ${e.stack}`));
process.on('unhandledRejection', e => log(2, `unhandled: ${e && e.stack || e}`));

/* ---- Chromium ---- */

const switches = {
  'disable-background-networking': '',      // no variations, safe browsing lists or other requests of its own
  'disable-component-update': '',
  'disable-domain-reliability': '',
  'disable-sync': '',
  'disable-breakpad': '',
  'disable-client-side-phishing-detection': '',
  'no-default-browser-check': '',
  'no-pings': '',
  'metrics-recording-only': '',
  'disable-site-isolation-trials': '',      // one process per page: a call that waits holds all of its frames alike
  'autoplay-policy': 'no-user-gesture-required',
  'disable-features': 'IsolateOrigins,site-per-process,OptimizationHints,MediaRouter,DialMediaRouteProvider,CertificateTransparencyComponentUpdater,AutofillServerCommunication,Translate,HardwareMediaKeyHandling,MediaSessionService,WebRtcHideLocalIpsWithMdns,SpareRendererForSitePerProcess,GpuPersistentCache,UsePersistentCacheForCodeCache,DeclarativePerformanceObserver,DIPS,Btm',
  'disable-renderer-backgrounding': '',
  'disable-backgrounding-occluded-windows': '',
  'touch-events': 'enabled',
  /* no store of compiled shaders: the graphics process waits for the disk to write it, and pages take no input meanwhile
   * (seconds, while a new app is still being copied). The driver keeps its own. */
  'disable-gpu-shader-disk-cache': '',
  /* off-screen, the pictures of the graphics card's video decoder can't be shared with the page's (seen with VA-API on AMD:
   * the graphics process ends, and every video fails) */
  'disable-accelerated-video-decode': '',
  'disable-accelerated-video-encode': '',
};
for (const [name, value] of Object.entries(switches)) app.commandLine.appendSwitch(name, value);
/* what the app gives Chromium itself (WebView2's AdditionalBrowserArguments): only switches that change how pages are
 * loaded and shown, none that would run programs, write files or replace ours */
const allowed = /^(autoplay-policy|disable-web-security|allow-file-access-from-files|allow-running-insecure-content|disable-features|enable-features|enable-blink-features|disable-blink-features|js-flags|lang|proxy-server|proxy-bypass-list|proxy-pac-url|no-proxy-server|host-resolver-rules|ignore-certificate-errors|unsafely-treat-insecure-origin-as-secure|force-dark-mode|disable-popup-blocking|disable-pinch|overscroll-history-navigation|remote-debugging-port|remote-allow-origins|disable-gpu|disable-gpu-compositing|enable-smooth-scrolling|disable-smooth-scrolling|max-old-space-size|force-color-profile|blink-settings|disable-threaded-scrolling|use-fake-ui-for-media-stream|use-fake-device-for-media-stream|enable-experimental-web-platform-features)$/;
for (const m of (process.env.WINE_UWP_WEBENGINE_SWITCHES || '').matchAll(/--([\w-]+)(?:=("[^"]*"|\S*))?/g)) {
  const name = m[1], value = (m[2] || '').replace(/^"|"$/g, '');
  if (!allowed.test(name)) continue;
  if (name === 'disable-features') app.commandLine.appendSwitch(name, `${switches[name]},${value}`);
  else app.commandLine.appendSwitch(name, value);
}
/* whether the app may connect somewhere, with WINE_UWP_NET=remote */
require('./lan.js').setAsk((address, port, ownPort) => new Promise(done => {
  const id = ++lastCall;
  calls.set(id, { done: ({ status }) => done(!status), page: 0 });
  send(T.NET, 0, id, FLAG_CALL, 0, new Writer().str(address).u32(port).u32(ownPort));
}));
app.setName('WebEngine');
require('./sessions.js').registerSchemes();
/* offline, WebRTC goes the way of requests too: to the proxy that isn't there (sessions.js) */
app.on('web-contents-created', (e, contents) => { if (config.offline) contents.setWebRTCIPHandlingPolicy('disable_non_proxied_udp'); });
app.on('window-all-closed', () => {});      // ends with the app, not with its last page
app.whenReady().then(start);
