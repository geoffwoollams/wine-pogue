"""webengine/lan.js without Wine: what pages reach with WINE_UWP_NET=lan and =remote (where the app is asked about addresses), with WINE_UWP_BLOCK_NET=1, and without them, in tests/network's network"""
import os, sys, subprocess, threading, http.server; HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
from client import *
LOG = DIR + '/lan.log'; NET = REPO + '/tests/network/net.sh'
if 'IN_NETWORK' not in os.environ: sys.exit(subprocess.call([NET, LOG, sys.executable, __file__], env=dict(os.environ, IN_NETWORK='1')))
bad = 0
def check(name, got, want):
    global bad
    if got != want: bad += 1; print('FAIL', name, '\n  got ', got, '\n  want', want)
class Here(http.server.BaseHTTPRequestHandler):
    def do_GET(self): self.send_response(200); self.send_header('content-type', 'text/html'); self.end_headers(); self.wfile.write(b'<title>page here</title>')
    def log_message(self, *a): pass
here = http.server.ThreadingHTTPServer(('127.0.0.1', 0), Here); threading.Thread(target=here.serve_forever, daemon=True).start()
def outside(): return [l for l in open(LOG) if 'OUTSIDE' in l or 'outside.test' in l]
FAILED = 'failed 0x800c0005'
for net in ('lan', 'none', 'remote', ''):
    lan, none, remote = net in ('lan', 'none'), net == 'none', net == 'remote'; asked = []
    os.environ['WINE_UWP_NET'] = net if net != 'none' else ''; os.environ['WINE_UWP_BLOCK_NET'] = '1' if none else '0'
    e = Engine(profile=f'{DIR}/profile-{net}'); e.may = lambda a, port, own: asked.append((a, port, own)) or a in ('203.0.113.5', '2001:db8:1::9', '2001:0db8:0001:0000:0000:0000:0000:0009') or port == here.server_port; p = Page(e)
    def go(url):
        t = time.time(); p.events.clear(); p.nav(url); c = p.wait(203, test=lambda r: r.s().startswith('http')); c.s(); c.u(); c.u(); fine = c.u(); code = c.u()
        if lan and time.time() - t > 3: return 'late'
        time.sleep(.3)      # Chromium's own page after a failure
        return p.eval('document.title', False) if fine else 'failed ' + hex(code)
    far = lambda title: FAILED if lan else title
    check('by name', go('http://outside.test:8000/'), far('page 203.0.113.5'))
    check('by address', go('http://203.0.113.5:8000/'), far('page 203.0.113.5'))
    check('IPv6', go('http://[2001:db8:1::9]:8000/'), far('page 2001:db8:1::9'))
    check('sent on', go('http://lan.test:8000/redirect'), FAILED if remote else far('page 203.0.113.5'))
    check('this computer', go(f'http://127.0.0.1:{here.server_port}/'), 'page here')
    check('localhost', go(f'http://localhost:{here.server_port}/'), 'page here')
    for a, title in (('192.168.50.9',) * 2, ('25.9.9.9',) * 2, ('100.64.7.7',) * 2, ('[fd00:50::9]', 'fd00:50::9'), ('[2001:db8:50::9]', '2001:db8:50::9'), ('lan.test', '192.168.50.9')):
        check(a, go(f'http://{a}:8000/'), FAILED if none or remote else 'page ' + title)
    if net == 'lan': check('both', go('http://mixed.test:8000/'), 'page 192.168.50.9'); go('http://lan.test:8000/')
    if remote:
        check('both', go('http://mixed.test:8000/'), 'page 203.0.113.5')
        other = http.server.ThreadingHTTPServer(('127.0.0.1', 0), Here); threading.Thread(target=other.serve_forever, daemon=True).start()
        for name in '127.0.0.1', 'localhost': check('another program, ' + name, go(f'http://{name}:{other.server_port}/'), FAILED)
        check('told the port it comes from', bool([1 for a, port, own in asked if port == here.server_port and own]), True)
    if none or remote: go(f'http://127.0.0.1:{here.server_port}/')
    # what a page of the LAN tries: a request, a socket, and WebRTC with a server outside
    p.eval('''window.got={};fetch("http://outside.test:8000/f").then(r=>got.fetch="reached",()=>got.fetch="refused");
      fetch("http://192.168.50.9:8000/f").then(r=>got.near="reached",()=>got.near="refused");
      const w=new WebSocket("ws://outside.test:8000/ws");w.onerror=()=>got.ws="closed";
      const c=new RTCPeerConnection({iceServers:[{urls:["stun:203.0.113.5:7000","turn:203.0.113.5:7000?transport=tcp"],username:"a",credential:"b"}]});c.createDataChannel("x");c.createOffer().then(o=>c.setLocalDescription(o));0''')
    time.sleep(4)
    check('page', p.eval('[got.fetch,got.near,got.ws]'), '["%s","%s","closed"]' % ('refused' if lan else 'reached', 'refused' if none or remote else 'reached'))
    if lan: check('nothing outside', outside(), [])
    else: check('the network is there', any(' proto 17' in l for l in outside()) != remote and any(' proto 6' in l for l in outside()), True)
    e.end()
sys.exit(bad)
