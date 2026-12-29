'use strict';
/* mshtml's page engine: Electron's own process. All pages of the app live in one page process whose first page, the
 * root, runs mshtml-page.js, in Chromium's sandbox. Here are the window, what pages load (asked of the app, over descriptor
 * 3), pictures, input, and that script's way to the app (descriptor 5). What the page process says is not trusted. */
const { app, BrowserWindow, ClipboardItem, clipboard, ipcMain, protocol, session } = require('electron');
const fs = require('fs'), net = require('net'), path = require('path');
const { cssUrls } = require('./mshtml-urls.js');

const ROOT = 'http://page.wine/', WORKER = ROOT + 'worker.js';
const dir = (process.argv.find(a => a.startsWith('--engine-dir=')) || '').slice(13);
const log = (...a) => console.log('[main]', ...a);

const socket = new net.Socket({ fd: 3, readable: true, writable: true });
const done = () => {
  /* the others first: they would still write in there */
  try { for (const { pid } of app.getAppMetrics()) if (pid !== process.pid) process.kill(pid, 'SIGKILL'); } catch (e) {}
  try { fs.rmSync(dir, { recursive: true, force: true, maxRetries: 5, retryDelay: 20 }); } catch (e) {}
  process.kill(process.pid, 'SIGKILL');
};
socket.on('end', done);
socket.on('error', done);
socket.on('close', done);
process.on('SIGTERM', done);
process.on('uncaughtException', e => log('uncaught', e.stack));
process.on('unhandledRejection', e => log('unhandled', e && e.stack || e));

for (const [name, value] of Object.entries({
  'disable-background-networking': '', 'disable-component-update': '', 'disable-domain-reliability': '', 'disable-sync': '',
  'disable-breakpad': '', 'no-default-browser-check': '', 'no-pings': '',
  'disable-web-security': '', 'disable-site-isolation-trials': '', 'allow-file-access-from-files': '',
  'enable-features': 'SharedArrayBuffer', 'unsafely-treat-insecure-origin-as-secure': 'http://page.wine',      /* for mshtml-worker.js */
  'disable-features': 'IsolateOrigins,site-per-process,ProactivelySwapBrowsingInstance,BackForwardCache,OptimizationHints,MediaRouter,Translate,SpareRendererForSitePerProcess,HardwareMediaKeyHandling',
  'js-flags': '--allow-natives-syntax',      /* for mshtml-page.js, which waits; nobody else's script runs there */
  'autoplay-policy': 'no-user-gesture-required',
  'disable-renderer-backgrounding': '', 'disable-backgrounding-occluded-windows': '',
})) app.commandLine.appendSwitch(name, value);

const lan = require('./lan.js');

/* Windows' own address schemes a page's parts may come from; wine-url is how mshtml-page.js gives pages those addresses */
const SCHEMES = ['res', 'its', 'ms-its', 'mk'];
const allowed = { supportFetchAPI: true, corsEnabled: true, stream: true, secure: true };
protocol.registerSchemesAsPrivileged([{ scheme: 'wine-url', privileges: { standard: true, ...allowed } }, ...SCHEMES.map(scheme => ({ scheme, privileges: allowed }))]);

/* a script in the sandbox can't load others: they go into one */
const preload = path.join(dir, 'page.js');
const source = name => fs.readFileSync(path.join(__dirname, name), 'utf8');
const part = name => `'./${name}': (() => { const exports = {}, module = { exports };\n${source(name)}\nreturn module.exports; })(),\n`;
fs.writeFileSync(preload, `((require) => {\n${source('mshtml-page.js')}\n})((parts => name => parts[name] || require(name))({ ${part('mshtml-ops.js')}${part('mshtml-urls.js')} }));\n`, { mode: 0o600 });

const prefs = {
  preload, offscreen: true, sandbox: true, contextIsolation: false, nodeIntegration: false,
  webSecurity: false, backgroundThrottling: false, spellcheck: false, allowRunningInsecureContent: true, additionalArguments: process.env.WINE_MSHTML_ENGINE_DEBUG ? ['--engine-debug'] : [],
};

/* ---- messages: their size and kind, then as mshtml-page.js has them ---- */
const REQUEST = 1, CANCEL = 2, PAINT = 3, CURSOR = 4, COPIED = 5, PDF = 6, SNAPPED = 7, NET = 8;       /* to the app */
const RESPONSE = 1, DATA = 2, END = 3, PAINTED = 4, MOUSE = 5, TOUCH = 6, KEY = 7, IME = 8, FOCUS = 9, CLIPBOARD = 10, PRINT = 11, NET_ANSWER = 12;     /* from it */

class Out {
  constructor(kind) { this.parts = [Buffer.alloc(4)]; this.u32(kind); }
  u32(v) { const b = Buffer.alloc(4); b.writeUInt32LE(v >>> 0); this.parts.push(b); return this; }
  str(s) { const b = Buffer.from(s, 'utf16le'); this.u32(s.length); this.parts.push(b, Buffer.alloc(-b.length & 3)); return this; }
  bytes(b) { this.u32(b.length); this.parts.push(b, Buffer.alloc(-b.length & 3)); return this; }
  send() { const b = Buffer.concat(this.parts); b.writeUInt32LE(b.length - 4); socket.write(b); }
}

let input = Buffer.alloc(0);
socket.on('data', chunk => {
  input = input.length ? Buffer.concat([input, chunk]) : chunk;
  while (input.length >= 4) {
    const size = input.readUInt32LE(0);
    if (input.length < size + 4) break;
    const m = input.subarray(4, size + 4);
    input = input.subarray(size + 4);
    let p = 0;
    message({
      u32: () => { const v = m.readUInt32LE(p); p += 4; return v; },
      i32: () => { const v = m.readInt32LE(p); p += 4; return v; },
      f64: () => { const v = m.readDoubleLE(p); p += 8; return v; },
      str: () => { const n = m.readUInt32LE(p); p += 4; if (n === 0xffffffff) return null; const s = m.toString('utf16le', p, p + n * 2); p += (n * 2 + 3) & ~3; return s; },
      bytes: () => { const n = m.readUInt32LE(p); p += 4; const b = Buffer.from(m.subarray(p, p + n)); p += (n + 3) & ~3; return b; },
    });
  }
});

/* ---- the page script's messages ---- */

/* on the wire: size, the message's number, how many of the other side's records in the shared file were taken, the message.
 * Number 0: the other side has to look into that file (it sleeps); to the app also: the file's name */
const pageSocket = new net.Socket({ fd: 5, readable: true, writable: true });
pageSocket.on('end', done);
pageSocket.on('error', done);
const forPage = [];             /* messages it hasn't taken yet */
let waiting = null, rung = false, woken = false, fromApp = [], fromAppSize = 0;

function toApp(number, taken, data) {
  const head = Buffer.alloc(12);
  head.writeUInt32LE(8 + data.length, 0);
  head.writeInt32LE(number, 4);
  head.writeInt32LE(taken, 8);
  pageSocket.cork();
  pageSocket.write(head);
  if (data.length) pageSocket.write(data);
  pageSocket.uncork();
}
function tellPage() {
  if (!forPage.length && !rung) return;
  if (!waiting) { if (!woken) { woken = true; contents.send('wake'); } return; }
  const event = waiting;
  waiting = null;
  answer(event);
}
function answer(event) {
  rung = false;
  event.returnValue = forPage.splice(0);
}
pageSocket.on('data', chunk => {
  fromApp.push(chunk);
  fromAppSize += chunk.length;
  while (fromAppSize >= 4) {
    if (fromApp[0].length < 4) fromApp = [Buffer.concat(fromApp)];
    const size = fromApp[0].readUInt32LE(0) + 4;
    if (fromAppSize < size) break;
    const all = fromApp.length > 1 ? Buffer.concat(fromApp) : fromApp[0], number = all.readInt32LE(4);
    if (number) forPage.push([number, all.readInt32LE(8), new Uint8Array(all.subarray(12, size))]); else rung = true;
    fromAppSize -= size;
    fromApp = fromAppSize ? [all.subarray(size)] : [];
  }
  tellPage();
});

/* the script of our own page, and nobody else */
const fromPage = (name, handler) => ipcMain.on(name, (event, ...args) => {
  if (contents && event.sender === contents && event.senderFrame === contents.mainFrame && event.senderFrame.url === ROOT) handler(event, ...args);
  else { log('refused', name); event.returnValue = null; }
});
const isNumber = v => Number.isInteger(v) && v >= -0x80000000 && v <= 0x7fffffff;
fromPage('message', (event, number, taken, data) => { if (isNumber(number) && number && isNumber(taken) && data instanceof Uint8Array) toApp(number, taken, data); });
fromPage('ring', () => toApp(0, 0, []));
fromPage('take', event => { woken = false; answer(event); });
fromPage('wait', event => { woken = false; if (forPage.length || rung) answer(event); else waiting = event; });
if (process.env.WINE_MSHTML_ENGINE_DEBUG) fromPage('debug', (event, text) => process.stderr.write(text + '\n'));
/* the file the worker made, which has a name of Chromium's own choice: the only one of its size in there */
fromPage('file', (event, size) => {
  const walk = at => fs.readdirSync(at, { withFileTypes: true }).flatMap(e => e.isDirectory() ? walk(path.join(at, e.name)) : e.isFile() ? [path.join(at, e.name)] : []);
  try {
    const found = walk(path.join(dir, 'profile', 'File System')).filter(f => fs.statSync(f).size >= size);
    if (found.length === 1) toApp(0, 0, Buffer.from(path.relative(dir, found[0])));
    else log('no shared file', found.length);
  } catch (e) { log('no shared file', e.message); }
});

/* ---- what pages load ---- */
const requests = new Map();
let lastRequest = 0;
const asked = new Map();        /* addresses the app was asked about, with WINE_UWP_NET=remote */
let lastAsked = 0;
lan.setAsk((address, port, ownPort) => new Promise(done => { asked.set(++lastAsked, done); new Out(NET).u32(lastAsked).str(address).u32(port).u32(ownPort).send(); }));
const pages = new Map();        /* how many requests by address are for a page or frame itself, which the app loads */

const fromEngine = url => url.replace(/^wine-url:\/\/([xy])\.([0-9a-f.]+)(?:\/(.*))?$/i, (all, slash, hex, rest) =>
  Buffer.from(hex.replace(/\./g, ''), 'hex').toString() + (slash === 'x' || rest && !/^[?#]/.test(rest) ? '/' : '') + (rest || ''));

const DROP = new Set(['host', 'referer', 'user-agent', 'accept-encoding', 'origin', 'connection', 'cookie', 'accept-language', 'upgrade-insecure-requests']);

function handle(request) {
  const url = request.url;
  if (url === ROOT)
    return new Response('<!DOCTYPE html><html><head></head><body></body></html>', { headers: {
      'content-type': 'text/html', 'content-security-policy': `script-src 'none'; object-src 'none'; worker-src ${WORKER}` } });
  if (url === WORKER) return new Response(source('mshtml-worker.js'), { headers: { 'content-type': 'text/javascript' } });
  if (printing.has(url)) {
    const html = printing.get(url);
    return new Response(html, { headers: { 'content-type': 'text/html; charset=utf-8', 'content-security-policy': "script-src 'none'" } });
  }
  if (pages.has(url)) {
    if (pages.get(url) > 1) pages.set(url, pages.get(url) - 1); else pages.delete(url);
    return new Response(null, { status: 204 });
  }
  const id = ++lastRequest;
  if (process.env.WINE_MSHTML_ENGINE_DEBUG) log('request', id, url);
  const w = new Out(REQUEST).u32(id).str(url).str(fromEngine(url));
  for (const [name, value] of request.headers) if (!DROP.has(name) && !name.startsWith('sec-')) w.str(name).str(value);
  w.str('').send();
  return new Promise((resolve, reject) => {
    requests.set(id, { resolve, reject, style: /^text\/css/.test(request.headers.get('accept') || ''), web: /^https?:/.test(url) });
    request.signal.addEventListener('abort', () => { if (requests.delete(id)) new Out(CANCEL).u32(id).send(); });
  });
}

function message(r) {
  const kind = r.u32();
  switch (kind) {
  case NET_ANSWER: {
    const id = r.u32(), done = asked.get(id);
    asked.delete(id);
    if (done) done(!r.u32());
    break;
  }
  case RESPONSE: {
    const id = r.u32(), q = requests.get(id), status = r.u32(), headers = new Headers();
    let type = r.str(), charset = r.str();
    const docCharset = r.str();
    if (!q) return;
    if (q.style) {
      /* style sheets have the document's encoding if they say nothing, and those of local kinds may have any type */
      charset = charset || docCharset;
      q.parts = [];
      if (!q.web) type = 'text/css';
    }
    for (let name; (name = r.str());) {
      const value = r.str();
      if (!/^(content-encoding|content-length|transfer-encoding|set-cookie|content-security-policy|x-frame-options)$/i.test(name))
        try { headers.append(name, value); } catch (e) {}
    }
    headers.set('cache-control', 'no-store');    /* wininet has a cache of its own */
    if (type) headers.set('content-type', charset ? `${type.replace(/;.*/, '')}; charset=${charset}` : type);
    const body = new ReadableStream({
      start(c) { q.body = c; },
      cancel() { if (requests.delete(id)) new Out(CANCEL).u32(id).send(); },
    });
    if (process.env.WINE_MSHTML_ENGINE_DEBUG) log('response', id, status, type, charset, docCharset);
    const empty = status === 204 || status === 205 || status === 304;
    q.resolve(new Response(empty ? null : body, { status: status >= 200 && status < 600 ? status : 200, headers }));
    break;
  }
  case DATA: {
    const q = requests.get(r.u32());
    if (q && q.style) q.parts.push(r.bytes());
    else if (q && q.body) try { q.body.enqueue(new Uint8Array(r.bytes())); } catch (e) {}
    break;
  }
  case PRINT: print(r); break;
  default: viewMessage(kind, r); break;
  case END: {
    const id = r.u32(), ok = r.u32(), q = requests.get(id);
    requests.delete(id);
    if (process.env.WINE_MSHTML_ENGINE_DEBUG) log('end', id, ok);
    if (!q) return;
    if (!q.body) q.reject(new Error('not loaded'));
    else try {
      if (q.style && q.parts.length) {
        /* its addresses of Windows' own kinds; latin1 keeps every byte of the others */
        const css = Buffer.concat(q.parts);
        q.body.enqueue(new Uint8Array(css[0] >= 0xfe ? css : Buffer.from(cssUrls(css.toString('latin1')), 'latin1')));
      }
      if (ok) q.body.close(); else q.body.error(new Error('broken off'));
    } catch (e) {}
    break;
  }
  }
}

/* ---- printing: a PDF of what mshtml-page.js made of a document ---- */
const printing = new Map();     /* pages by address */
async function print(r) {
  const id = r.u32(), url = `http://print.wine/${id}`;
  printing.set(url, r.str());
  const title = r.str(), address = r.str(), pageRanges = r.str(), width = r.f64(), height = r.f64(), margins = { top: r.f64(), right: r.f64(), bottom: r.f64(), left: r.f64() };
  const text = v => v.replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
  const part = v => v.replace(/&(.)|[<>"]|&/g, (all, c) => ({ P: '<span class="pageNumber"></span>', L: '<span class="totalPages"></span>', T: text(title), U: text(address), '&': '&amp;' })[c] || text(all));
  const line = side => `<div style="display:flex;width:100%;font:9px Arial,sans-serif;margin:0 ${margins.right}in 0 ${margins.left}in">` +
    ['left', 'center', 'right'].map(align => `<span style="flex:1;text-align:${align}">${part(r.str())}</span>`).join('') + '</div>';
  const headerTemplate = line(), footerTemplate = line();
  let win = null, data = Buffer.alloc(0);
  try {
    win = new BrowserWindow({ show: false, webPreferences: { javascript: false, sandbox: true, webSecurity: false, backgroundThrottling: false } });
    await win.loadURL(url);
    data = await win.webContents.printToPDF({ pageSize: { width, height }, margins, pageRanges, displayHeaderFooter: true, headerTemplate, footerTemplate, printBackground: false });
  } catch (e) { log('print', e.message); }
  printing.delete(url);
  if (win) win.destroy();
  new Out(PDF).u32(id).bytes(data).send();
}

/* ---- views: parts of the one page's picture, a window of the app each ---- */

const views = new Map();        /* those that are shown, by the page's number for them */
let window_ = null, contents = null;
const command = (method, params) => contents.debugger.sendCommand(method, params || {}).catch(e => log(method, e.message));
const DEBUG = process.env.WINE_MSHTML_ENGINE_DEBUG;

let under = null;               /* the view the mouse is in */
let picture = null;             /* the newest one, while a view is not done with its last */

class View {
  constructor(id) { this.id = id; this.file = -1; this.files = 0; this.drawing = false; this.dirty = null; }
  close() {
    if (this.file !== -1) { fs.closeSync(this.file); try { fs.unlinkSync(path.join(dir, this.name)); } catch (e) {} }
    this.file = -1;
  }
  place(top, width, height) {
    if (top === this.top && width === this.width && height === this.height) return;
    Object.assign(this, { top, width, height });
    this.moved = true;
  }
  changed(d) {
    const x = Math.max(0, d.x), y = Math.max(0, d.y - this.top), right = Math.min(this.width, d.x + d.width), bottom = Math.min(this.height, d.y + d.height - this.top);
    if (right <= x || bottom <= y) return;
    const e = this.dirty;
    this.dirty = e ? { x: Math.min(x, e.x), y: Math.min(y, e.y), right: Math.max(right, e.right), bottom: Math.max(bottom, e.bottom) } : { x, y, right, bottom };
  }
  draw() {
    if (!this.dirty || this.drawing || !picture) return;
    const { width: pw, height: ph } = picture.size, stride = this.width * 4, from = pw * 4;
    let { x, y, right, bottom } = this.dirty;
    if (this.top + bottom > ph || right > pw) return;   /* a picture from before the window grew */
    this.dirty = null;
    if (this.moved || this.file === -1) {
      if (this.file === -1 || this.fileWidth !== this.width || this.fileHeight !== this.height) {
        this.close();
        this.name = `view${this.id}-${++this.files}`;
        this.file = fs.openSync(path.join(dir, this.name), 'w', 0o600);
        fs.ftruncateSync(this.file, stride * this.height);
        this.fileWidth = this.width; this.fileHeight = this.height;
      }
      if (this.top + this.height > ph || this.width > pw) { this.dirty = { x, y, right, bottom }; return; }
      x = y = 0; right = this.width; bottom = this.height;
      this.moved = false;
    }
    const bits = picture.bits || (picture.bits = picture.image.toBitmap());
    if (pw === this.width) {
      for (let at = y * stride, end = bottom * stride; at < end;) at += fs.writeSync(this.file, bits, this.top * from + at, end - at, at);
    } else for (let row = y; row < bottom; row++) fs.writeSync(this.file, bits, (this.top + row) * from + x * 4, (right - x) * 4, row * stride + x * 4);
    this.drawing = true;
    new Out(PAINT).u32(this.id).str(this.name).u32(this.width).u32(this.height).u32(x).u32(y).u32(right - x).u32(bottom - y).send();
  }

  /* the app waits for the picture that was asked for: it has it with the second one from then */
  snapped() {
    if (!this.snap || this.dirty) return;
    if (--this.snap) contents.invalidate();
    else new Out(SNAPPED).u32(this.id).send();
  }

  cursor(type, image, hotspot) {
    if (type === this.lastCursor && type !== 'custom') return;
    this.lastCursor = type;
    if (type !== 'custom' || !image || image.isEmpty()) { new Out(CURSOR).u32(this.id).str(type).u32(0).u32(0).u32(0).u32(0).bytes(Buffer.alloc(0)).send(); return; }
    const { width, height } = image.getSize();
    new Out(CURSOR).u32(this.id).str(type).u32(width).u32(height).u32(hotspot.x).u32(hotspot.y).bytes(image.toBitmap()).send();
  }

  mouse(r) {
    const kind = r.u32(), button = ['left', 'middle', 'right', 'back', 'forward'][r.u32()] || 'left', x = r.i32(), y = r.i32(), left = r.i32(), above = r.i32();
    const flags = r.u32(), clickCount = r.u32(), dx = r.i32(), dy = r.i32(), pen = r.u32(), force = r.f64(), tiltX = r.i32(), tiltY = r.i32();
    if (under !== this) { under = this; this.lastCursor = ''; }
    if (pen) {
      const buttons = flags >> 8;
      command('Input.dispatchMouseEvent', {
        type: ['mouseMoved', 'mousePressed', 'mouseReleased'][kind] || 'mouseMoved', x, y: y + this.top, button: kind === 0 && !buttons ? 'none' : button, buttons,
        clickCount, pointerType: 'pen', force, tiltX, tiltY, modifiers: devModifiers(flags),
      });
      return;
    }
    const event = { type: ['mouseMove', 'mouseDown', 'mouseUp', 'mouseWheel', 'mouseLeave'][kind], x, y: kind === 4 ? -1 : y + this.top, globalX: x + left, globalY: y + above, modifiers: inputModifiers(flags) };
    if (kind === 3) Object.assign(event, { deltaX: dx, deltaY: dy, wheelTicksX: dx / 120, wheelTicksY: dy / 120, canScroll: true, hasPreciseScrollingDeltas: false });
    if (kind === 1 || kind === 2) { event.button = button; event.clickCount = clickCount || 1; }
    contents.sendInputEvent(event);
  }
  touch(r) {
    const type = ['touchStart', 'touchMove', 'touchEnd', 'touchCancel'][r.u32()], modifiers = devModifiers(r.u32()), touchPoints = [];
    for (let i = r.u32(); i > 0; i--) touchPoints.push({ id: r.u32(), x: r.f64(), y: r.f64() + this.top, radiusX: r.f64() || 1, radiusY: r.f64() || 1, force: r.f64() || 1 });
    command('Input.dispatchTouchEvent', { type, modifiers, touchPoints });
  }
  key(r) {
    const kind = r.u32(), vk = r.u32(), scan = r.u32(), flags = r.u32(), repeat = !!r.u32(), text = r.str(), modifiers = devModifiers(flags);
    if (kind === 2) return command('Input.dispatchKeyEvent', { type: 'char', text, unmodifiedText: text, key: text, windowsVirtualKeyCode: text.charCodeAt(0), modifiers });
    const [key, code, location] = keyNames(vk, scan, text, !!(scan & 0x100));
    return command('Input.dispatchKeyEvent', {
      type: kind ? 'keyUp' : 'rawKeyDown', windowsVirtualKeyCode: vk, nativeVirtualKeyCode: vk, key, code, location, autoRepeat: repeat, modifiers,
      isKeypad: location === 3, unmodifiedText: text, isSystemKey: !!(flags & 2) && !(flags & 1), commands: kind ? undefined : editing(vk, flags),
    });
  }
  ime(r) {
    const kind = r.u32(), text = r.str(), at = r.u32();
    if (kind === 1) return command('Input.insertText', { text });
    return command('Input.imeSetComposition', { text: kind ? '' : text, selectionStart: kind ? 0 : at, selectionEnd: kind ? 0 : at });
  }
}

/* a view's messages wait while the clipboard is being set: a key after it may paste */
let focusTimer = 0, focused = true;
let clipboardSet = null, lastText = '', lastHtml = '';
async function setClipboard(text, html) {
  lastText = text;
  lastHtml = html;
  if (!text && !html) return clipboard.clear();
  const parts = {};
  if (text) parts['text/plain'] = new Blob([text], { type: 'text/plain' });
  if (html) parts['text/html'] = new Blob([html], { type: 'text/html' });
  await clipboard.write([new ClipboardItem(parts)]);
}
const isSize = v => Number.isInteger(v) && v >= 0 && v <= 0xffff;
fromPage('views', (event, width, height, list) => {
  if (!isSize(width) || !isSize(height) || !Array.isArray(list) || !list.every(v => Array.isArray(v) && v.length === 4 && isNumber(v[0]) && v.slice(1).every(isSize))) return;
  if (DEBUG) log('views', width, height, JSON.stringify(list));
  window_.setContentSize(width, height);
  for (const [id, view] of views) if (!list.some(v => v[0] === id)) { view.close(); views.delete(id); }
  for (const [id, ...place] of list) {
    if (!views.has(id)) views.set(id, new View(id));
    views.get(id).place(...place);
  }
  /* what only moves in the page is drawn again; ask for all, as that needn't be so for one that stays where it was */
  contents.invalidate();
});
function painted(event, dirty, image) {
  picture = { image, size: image.getSize(), bits: null };
  if (DEBUG) log('paint', JSON.stringify(picture.size), JSON.stringify(dirty));
  for (const view of views.values()) { view.changed(dirty); view.draw(); view.snapped(); }
}
fromPage('snapshot', (event, id) => { const view = views.get(id); if (!view) return; view.snap = 2; view.moved = true; view.dirty = { x: 0, y: 0, right: view.width, bottom: view.height }; contents.invalidate(); });
fromPage('redraw', () => contents.invalidate());
fromPage('copied', (event, id) => setTimeout(async () => {
  if (!views.has(id)) return;
  const text = await clipboard.readText();
  let html = '';
  for (const item of await clipboard.read()) if (item.types.includes('text/html')) html = await (await item.getType('text/html')).text();
  if (text === lastText && html === lastHtml) return;
  lastText = text;
  lastHtml = html;
  new Out(COPIED).u32(id).str(text).str(html).send();
}, 20));

function viewMessage(kind, r) {
  const view = views.get(r.u32());
  if (!view) return;
  if (kind === CLIPBOARD) {
    const mine = clipboardSet = setClipboard(r.str(), r.str()).catch(e => log('clipboard', e.message)).then(() => { if (clipboardSet === mine) clipboardSet = null; });
    return;
  }
  const run = () => {
    switch (kind) {
    case PAINTED: view.drawing = false; view.draw(); view.snapped(); break;
    case MOUSE: view.mouse(r); break;
    case TOUCH: view.touch(r); break;
    case KEY: view.key(r); break;
    case IME: view.ime(r); break;
    case FOCUS: {
      /* the focus may only pass by: the page isn't told of a loss that is over at once */
      const enabled = !!r.u32(), tell = () => command('Emulation.setFocusEmulationEnabled', { enabled });
      clearTimeout(focusTimer);
      if (enabled) { if (!focused) tell(); focused = true; } else focusTimer = setTimeout(() => { focused = false; tell(); }, 100);
      break;
    }
    }
  };
  if (clipboardSet) clipboardSet = clipboardSet.then(run); else run();
}

/* flags: 1 control, 2 alt, 4 shift, 8 windows, 16 caps lock, 32 num lock; buttons held from bit 8: left, right, middle */
function inputModifiers(f) {
  const list = [];
  if (f & 1) list.push('control');
  if (f & 2) list.push('alt');
  if (f & 4) list.push('shift');
  if (f & 8) list.push('meta');
  if (f & 16) list.push('capsLock');
  if (f & 32) list.push('numLock');
  if (f & 0x100) list.push('leftButtonDown');
  if (f & 0x200) list.push('rightButtonDown');
  if (f & 0x400) list.push('middleButtonDown');
  return list;
}
const devModifiers = f => (f & 2 ? 1 : 0) | (f & 1 ? 2 : 0) | (f & 8 ? 4 : 0) | (f & 4 ? 8 : 0);

/* what Windows' editing keys do, which Chromium leaves to the browser */
function editing(vk, f) {
  const control = (f & 3) === 1, shift = !!(f & 4), plain = !(f & 11);
  const c = control ? { 65: 'selectAll', 67: 'copy', 86: shift ? 'pasteAndMatchStyle' : 'paste', 88: 'cut', 89: 'redo', 90: shift ? 'redo' : 'undo', 45: 'copy' }[vk]
    : plain && shift ? { 45: 'paste', 46: 'cut' }[vk] : null;
  return c ? [c] : undefined;
}

/* KeyboardEvent.key, .code and .location of a virtual key and its scan code */
const named = {
  8: ['Backspace', 'Backspace'], 9: ['Tab', 'Tab'], 12: ['Clear', 'Numpad5'], 13: ['Enter', 'Enter'], 16: ['Shift', 'ShiftLeft'], 17: ['Control', 'ControlLeft'], 18: ['Alt', 'AltLeft'],
  19: ['Pause', 'Pause'], 20: ['CapsLock', 'CapsLock'], 27: ['Escape', 'Escape'], 32: [' ', 'Space'], 33: ['PageUp', 'PageUp'], 34: ['PageDown', 'PageDown'], 35: ['End', 'End'],
  36: ['Home', 'Home'], 37: ['ArrowLeft', 'ArrowLeft'], 38: ['ArrowUp', 'ArrowUp'], 39: ['ArrowRight', 'ArrowRight'], 40: ['ArrowDown', 'ArrowDown'], 44: ['PrintScreen', 'PrintScreen'],
  45: ['Insert', 'Insert'], 46: ['Delete', 'Delete'], 91: ['Meta', 'MetaLeft'], 92: ['Meta', 'MetaRight'], 93: ['ContextMenu', 'ContextMenu'], 144: ['NumLock', 'NumLock'],
  145: ['ScrollLock', 'ScrollLock'], 166: ['BrowserBack', 'BrowserBack'], 167: ['BrowserForward', 'BrowserForward'], 173: ['AudioVolumeMute', 'AudioVolumeMute'],
  174: ['AudioVolumeDown', 'AudioVolumeDown'], 175: ['AudioVolumeUp', 'AudioVolumeUp'], 176: ['MediaTrackNext', 'MediaTrackNext'], 177: ['MediaTrackPrevious', 'MediaTrackPrevious'],
  178: ['MediaStop', 'MediaStop'], 179: ['MediaPlayPause', 'MediaPlayPause'],
};
/* a key's place on the keyboard is its scan code's, whatever the layout */
const scans = {};
[[0x02, 'Digit1 Digit2 Digit3 Digit4 Digit5 Digit6 Digit7 Digit8 Digit9 Digit0 Minus Equal'], [0x10, 'KeyQ KeyW KeyE KeyR KeyT KeyY KeyU KeyI KeyO KeyP BracketLeft BracketRight'],
  [0x1e, 'KeyA KeyS KeyD KeyF KeyG KeyH KeyJ KeyK KeyL Semicolon Quote Backquote'], [0x2b, 'Backslash KeyZ KeyX KeyC KeyV KeyB KeyN KeyM Comma Period Slash'], [0x56, 'IntlBackslash']]
  .forEach(([first, names]) => names.split(' ').forEach((n, i) => { scans[first + i] = n; }));
const pad = { 0x37: 'NumpadMultiply', 0x47: 'Numpad7', 0x48: 'Numpad8', 0x49: 'Numpad9', 0x4a: 'NumpadSubtract', 0x4b: 'Numpad4', 0x4c: 'Numpad5', 0x4d: 'Numpad6', 0x4e: 'NumpadAdd', 0x4f: 'Numpad1', 0x50: 'Numpad2', 0x51: 'Numpad3', 0x52: 'Numpad0', 0x53: 'NumpadDecimal' };

function keyNames(vk, scan, text, extended) {
  const s = scan & 0xff;
  if (vk === 16) return s === 0x36 ? ['Shift', 'ShiftRight', 2] : ['Shift', 'ShiftLeft', 1];
  if (vk === 17) return extended ? ['Control', 'ControlRight', 2] : ['Control', 'ControlLeft', 1];
  if (vk === 18) return extended ? ['Alt', 'AltRight', 2] : ['Alt', 'AltLeft', 1];
  if (vk === 13 && extended) return ['Enter', 'NumpadEnter', 3];
  if (vk === 111) return ['/', 'NumpadDivide', 3];
  if (!extended && pad[s]) return [named[vk] ? named[vk][0] : text || pad[s].slice(6), pad[s], 3];
  if (named[vk]) return [...named[vk], vk === 91 ? 1 : vk === 92 ? 2 : 0];
  if (vk >= 112 && vk <= 135) return [`F${vk - 111}`, `F${vk - 111}`, 0];
  return [text || (vk >= 65 && vk <= 90 ? String.fromCharCode(vk + 32) : vk >= 48 && vk <= 57 ? String.fromCharCode(vk) : 'Unidentified'),
    scans[s] || (vk >= 65 && vk <= 90 ? `Key${String.fromCharCode(vk)}` : vk >= 48 && vk <= 57 ? `Digit${String.fromCharCode(vk)}` : ''), 0];
}

app.on('window-all-closed', () => {});
app.on('web-contents-created', (event, contents) => {
  contents.on('will-frame-navigate', e => { if (e.url !== ROOT && e.url !== 'about:srcdoc') e.preventDefault(); });
  contents.setWindowOpenHandler(() => ({ action: 'deny' }));
  contents.on('console-message', e => log('page:', e.level, e.message, e.sourceId + ':' + e.lineNumber));
  contents.on('render-process-gone', (e, details) => { log('page process gone', details.reason); if (!window_ || contents === window_.webContents) done(); });
  try {
    contents.debugger.attach('1.3');
    contents.debugger.sendCommand('Emulation.setFocusEmulationEnabled', { enabled: true }).catch(e => log('focus', e.message));
  } catch (e) { log('debugger', e.message); }
});
app.whenReady().then(async () => {
  await lan.guard(session.defaultSession);
  session.defaultSession.webRequest.onBeforeRequest((d, callback) => {
    if (printing.has(d.url)) return callback({});
    if (d.resourceType === 'mainFrame' || d.resourceType === 'subFrame') pages.set(d.url, (pages.get(d.url) || 0) + 1);
    callback({});
  });
  for (const scheme of ['http', 'https', 'file', 'ftp', 'wine-url', ...SCHEMES]) protocol.handle(scheme, handle);
  window_ = new BrowserWindow({ show: false, frame: false, useContentSize: true, enableLargerThanScreen: true, backgroundColor: '#ffffff', width: 100, height: 100, webPreferences: prefs });
  contents = window_.webContents;
  contents.setFrameRate(60);
  contents.on('paint', painted);
  contents.on('cursor-changed', (event, type, image, scale, size, hotspot) => { if (under) under.cursor(type, image, hotspot); });
  window_.loadURL(ROOT);
});
