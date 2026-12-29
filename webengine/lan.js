'use strict';
/* WINE_UWP_NET=lan: pages reach this computer and its networks, not the internet, as the app itself does (Wine's ntdll
 * has the same list); with WINE_UWP_BLOCK_NET=1 this computer alone, and no name is looked up. WINE_UWP_NET=remote is
 * the internet and nothing nearer, of this computer only what the app itself listens on: the app is asked about each
 * address, as only the kernel's routes and Wine's server know. Everything Chromium opens goes through a proxy in here, which looks the names up and connects only to
 * addresses of those networks; WebRTC and QUIC, which would go past a proxy, are kept to it or off. */
const { app } = require('electron');
const dns = require('dns'), net = require('net'), os = require('os');

const alone = /^[^0]/.test(process.env.WINE_UWP_BLOCK_NET || ''), remote = !alone && process.env.WINE_UWP_NET === 'remote';
const on = alone || remote || process.env.WINE_UWP_NET === 'lan';

const ranges = new net.BlockList();
ranges.addSubnet('127.0.0.0', 8, 'ipv4');
ranges.addAddress('::1', 'ipv6');
if (!alone) for (const [address, bits] of [['10.0.0.0', 8], ['172.16.0.0', 12], ['192.168.0.0', 16], ['169.254.0.0', 16], ['100.64.0.0', 10], ['224.0.0.0', 4]])
  ranges.addSubnet(address, bits, 'ipv4');
if (!alone) for (const [address, bits] of [['fe80::', 10], ['fc00::', 7], ['ff00::', 8]]) ranges.addSubnet(address, bits, 'ipv6');
ranges.addAddress('0.0.0.0');
ranges.addAddress('::', 'ipv6');
if (!alone) ranges.addAddress('255.255.255.255');

/* a network of one of the computer's interfaces counts too, whatever its range */
function isLocal(address) {
  address = address.replace(/%.*/, '');
  if (net.isIPv6(address)) {
    const mapped = /^\[::ffff:([0-9a-f]+):([0-9a-f]+)\]$/.exec(new URL(`http://[${address}]`).host);
    if (mapped) { const n = parseInt(mapped[1], 16) * 65536 + parseInt(mapped[2], 16); address = [n >>> 24, n >>> 16 & 255, n >>> 8 & 255, n & 255].join('.'); }
  }
  const family = net.isIPv6(address) ? 'ipv6' : 'ipv4';
  if (ranges.check(address, family)) return true;
  if (alone) return false;
  for (const each of Object.values(os.networkInterfaces()).flat()) {
    const m = /^([^/]*)\/(\d+)$/.exec(each.cidr || '');
    if (!m || m[2] < 8 || (net.isIPv6(m[1]) ? 'ipv6' : 'ipv4') !== family) continue;
    const list = new net.BlockList();
    list.addSubnet(m[1], +m[2], family);
    if (list.check(address, family)) return true;
  }
  return false;
}

/* set by the main script: resolves to whether the app may connect to an address and port, from a port of ours (0: any) */
let ask = async () => false;

/* the app takes connections of this computer from its own programs only, so it is told which port this one comes from */
const isHere = address => /^(?:127\.|::1$|::ffff:(?:127\.|7f))/i.test(address) || Object.values(os.networkInterfaces()).flat().some(each => each.address === address);
async function openRemote(address, port) {
  if (!isHere(address)) return await ask(address, port, 0) ? net.connect({ host: address, port, noDelay: true }) : null;
  for (let i = 0; ; i++) {
    const localPort = 49152 + Math.floor(Math.random() * 16000);
    if (!await ask(address, port, localPort)) return null;
    const far = net.connect({ host: address, port, localPort, noDelay: true });
    const taken = await new Promise(done => { far.once('connect', () => done(false)); far.once('error', e => done(e.code === 'EADDRINUSE' && i < 5)); });
    if (!taken) return far;
  }
}

/* SOCKS 5 (RFC 1928), without a password, connections only */
const REFUSED = 2, NO_NETWORK = 3, NO_HOST = 4, UNSUPPORTED = 7;

function serve(client) {
  let have = Buffer.alloc(0), greeted = false, far = null;
  const answer = code => Buffer.from([5, code, 0, 1, 0, 0, 0, 0, 0, 0]);
  const fail = code => client.end(answer(code));
  client.setNoDelay(true);
  client.on('error', () => client.destroy());
  client.on('close', () => { if (far) far.destroy(); });
  client.on('data', read);

  function read(data) {
    have = Buffer.concat([have, data]);
    if (!greeted) {
      if (have.length < 2 || have.length < 2 + have[1]) return;
      have = have.subarray(2 + have[1]);
      greeted = true;
      client.write(Buffer.from([5, 0]));
    }
    if (have.length < 5) return;
    const type = have[3], size = type === 1 ? 4 : type === 4 ? 16 : 1 + have[4];
    if (have.length < 6 + size) return;
    client.off('data', read);
    client.pause();
    const port = have.readUInt16BE(4 + size), address = have.subarray(4, 4 + size), rest = have.subarray(6 + size);
    if (have[1] !== 1) { fail(UNSUPPORTED); return; }
    if (rest.length) client.unshift(rest);
    if (type === 1) connect([[...address].join('.')], port);
    else if (type === 4) connect([address.toString('hex').replace(/(.{4})(?!$)/g, '$1:')], port);
    else if (alone && !/^(?:.*\.)?localhost\.?$/i.test(address.toString('latin1', 1))) fail(NO_HOST);
    else dns.lookup(address.toString('latin1', 1), { all: true }, (e, found) => {
      if (e) fail(NO_HOST); else connect(found.map(f => f.address), port);
    });
  }

  async function connectRemote(addresses, port) {
    let refused = NO_NETWORK;
    for (const address of addresses) {
      const socket = await openRemote(address, port);
      if (!socket) continue;
      refused = REFUSED;
      if (client.destroyed) { socket.destroy(); return; }
      far = socket;
      if (socket.connecting) await new Promise(done => { socket.once('connect', done); socket.once('error', done); socket.once('close', done); });
      if (client.destroyed) { socket.destroy(); return; }
      if (!socket.destroyed && !socket.errored) { join(); return; }
    }
    fail(refused);
  }

  function connect(addresses, port) {
    if (remote) { connectRemote(addresses, port); return; }
    const local = addresses.filter(isLocal);
    if (!local.length) { fail(NO_NETWORK); return; }
    next();
    function next() {
      if (client.destroyed) return;
      far = net.connect({ host: local.shift(), port, noDelay: true });
      far.once('error', () => { if (local.length) next(); else fail(REFUSED); });
      far.once('connect', join);
    }
  }

  function join() {
    far.removeAllListeners('error');
    far.on('error', () => client.destroy());
    far.on('close', () => client.destroy());
    client.write(answer(0));
    client.pipe(far);
    far.pipe(client);
  }
}

/* until a session has its proxy, there is none that works */
if (on) {
  for (const name of ['no-proxy-server', 'proxy-pac-url', 'proxy-bypass-list']) app.commandLine.removeSwitch(name);
  app.commandLine.appendSwitch('proxy-server', 'socks5://127.0.0.1:9');
  app.commandLine.appendSwitch('disable-quic');
  app.on('web-contents-created', (e, contents) => contents.setWebRTCIPHandlingPolicy('disable_non_proxied_udp'));
}
const listening = on && new Promise((done, failed) => {
  const server = net.createServer({ pauseOnConnect: false }, serve);
  server.on('error', failed);
  server.listen(0, '127.0.0.1', () => done(server.address().port));
});

/* resolves when a session may load something */
const guard = async ses => on && ses.setProxy({ proxyRules: `socks5://127.0.0.1:${await listening}`,
  ...remote && { proxyBypassRules: '<-loopback>' } });   // which Chromium would otherwise connect to itself

module.exports = { on, guard, isLocal, setAsk: f => { ask = f; } };
