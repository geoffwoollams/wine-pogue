#!/usr/bin/env python3
"""Drives webengine/main.js without Wine: the app's side of the socket. Used by the t_*.py tests beside it."""
import os, socket, struct, subprocess, sys, threading, time, queue, mmap
REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
E = os.environ.get('WINE_UWP_ELECTRON') or REPO + '/build/wine-root/share/wine/electron'
DIR = os.environ.get('WEB_TEST_DIR') or REPO + '/build/webengine/test'
def pad(b): return b + b'\0' * (-len(b) & 3)
def u32(v): return struct.pack('<I', v & 0xffffffff)
def f64(v): return struct.pack('<d', v)
def s(t): b = t.encode('utf-16-le'); return u32(len(b) // 2) + pad(b)
def by(b): return u32(len(b)) + pad(b)
class R:
    def __init__(self, d): self.d, self.at = d, 0
    def u(self): v = struct.unpack_from('<I', self.d, self.at)[0] if self.at + 4 <= len(self.d) else 0; self.at += 4; return v
    def i(self): v = self.u(); return v - (1 << 32) if v >> 31 else v
    def f(self): v = struct.unpack_from('<d', self.d, self.at)[0]; self.at += 8; return v
    def s(self): n = self.u() * 2; v = self.d[self.at:self.at + n].decode('utf-16-le', 'surrogatepass'); self.at += (n + 3) & ~3; return v
    def b(self): n = self.u(); v = self.d[self.at:self.at + n]; self.at += (n + 3) & ~3; return v
class Engine:
    def __init__(self, extra=(), profile=None, blocked=('blocked.test',), drives={}):
        self.t0 = time.time(); a, b = socket.socketpair()
        profile = profile or f'{DIR}/profile-{os.getpid()}'
        os.set_inheritable(b.fileno(), True)
        def pre(): os.dup2(b.fileno(), 3)
        env = {k: v for k, v in os.environ.items() if k not in ('DISPLAY', 'WAYLAND_DISPLAY')}; env['DBUS_SESSION_BUS_ADDRESS'] = 'disabled:'; env['__VK_LAYER_NV_optimus'] = 'non_NVIDIA_only'
        self.p = subprocess.Popen([E + '/electron', REPO + '/webengine/main.js', '--ozone-platform=headless', '--screen-info={1920x1080}', '--user-data-dir=' + profile, '--password-store=basic',
            '--enable-unsafe-swiftshader', '--use-angle=vulkan', *extra], pass_fds=(3, b.fileno()), preexec_fn=pre, env=env, stderr=None if os.environ.get('V') else subprocess.DEVNULL, stdout=None if os.environ.get('V') else subprocess.DEVNULL, start_new_session=True)
        b.close(); self.sock = a; self.pages = {}; self.replies = {}; self.next = 0; self.lock = threading.Lock(); self.ready = threading.Event(); self.log = []
        threading.Thread(target=self.read, daemon=True).start()
        assert self.ready.wait(20), 'no READY'
        self.send(1, 0, 0, 0, u32(1) + s("en-GB") + u32(0) + u32(len(blocked)) + b"".join(map(s, blocked)) + u32(len(drives)) + b"".join(s(k) + s(v) for k, v in drives.items()))
    def exactly(self, n):
        out = b''
        while len(out) < n:
            c = self.sock.recv(n - len(out))
            if not c: raise EOFError
            out += c
        return out
    def send(self, type, page, id, flags, data=b'', status=0):
        with self.lock: self.sock.sendall(struct.pack('<IIIIIi', len(data), type, page, id, flags, status) + data)
    def read(self):
        try:
            while True:
                size, type, page, id, flags, status = struct.unpack('<IIIIIi', self.exactly(24)); d = self.exactly(size)
                if type == 4: self.ready.set()
                elif type == 6 and page == 0: r = R(d); lv, t = r.u(), r.s(); self.log.append(t); (lv or os.environ.get('L')) and print(f'[{time.time()-self.t0:.2f}] log{lv}: {t}')
                elif type == 7 and page == 0: r = R(d); self.send(7, 0, id, 2, status=0 if self.may(r.s(), r.u(), r.u()) else -1)
                elif flags & 2: self.replies.pop(id).put((status, d))
                elif page in self.pages: self.pages[page].got(type, id if flags & 1 else 0, R(d))
        except (EOFError, OSError): pass
    may = staticmethod(lambda address, port, own: False)      # whether the app may connect there, with WINE_UWP_NET=remote
    def end(self): self.sock.shutdown(2); self.sock.close(); return self.p.wait(5)
class Page:
    """on: {event type: function(page, R) -> None or (status, reply data)}"""
    last = 0
    def __init__(self, eng, w=800, h=600, flags=3, scale=1, agent='Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/156.0.0.0 Safari/537.36 Edg/156.0.0.0', on=None, package='', name='Test.App', kind=1):
        Page.last += 1; self.id = Page.last; self.e = eng; self.on = on or {}; self.events = []; self.cond = threading.Condition(); self.fd = os.memfd_create('t'); self.frames = 0; self.pic = None
        eng.pages[self.id] = self
        eng.send(2, self.id, 0, 0, u32(kind) + u32(self.fd))
        eng.send(100, self.id, 0, 0, u32(w) + u32(h) + u32(flags) + f64(scale) + s(agent) + s(name) + s(package) + s(package) + s('') + s('') + s(''))
        self.q = queue.Queue(); threading.Thread(target=self.work, daemon=True).start()
    def got(self, type, id, r): self.q.put((type, id, r))
    def work(self):
        while True:
            type, id, r = self.q.get()
            if type == 212:
                off, w, h, x, y, dw, dh = (r.u() for _ in range(7)); self.frames += 1
                if self.pic is None or self.pic[:2] != (w, h): self.pic = (w, h, bytearray(w * h * 4))
                self.pic[2][y * w * 4:(y + dh) * w * 4] = os.pread(self.fd, dh * w * 4, off + y * w * 4); self.post(123); continue
            f = self.on.get(type); start = r.at
            def run(type=type, id=id, r=r):
                res = f(self, r) if f else None; r.at = start
                if id: st, d = res if res else ((1, b'') if type == 214 else (0, b'')); self.e.send(0, self.id, id, 2, d, st)
                with self.cond: self.events.append((type, r)); self.cond.notify_all()
            threading.Thread(target=run, daemon=True).start() if id else run()
    def post(self, type, data=b""):
        try: self.e.send(type, self.id, 0, 0, data)
        except OSError: pass
    def call(self, type, data=b'', timeout=10):
        with self.e.lock: self.e.next += 1; id = self.e.next
        q = queue.Queue(); self.e.replies[id] = q; self.e.send(type, self.id, id, 1, data); return q.get(timeout=timeout)
    def nav(self, url): self.post(102, s(url) + s('') + s('') + by(b''))
    def html(self, t): self.post(103, s(t))
    def wait(self, type, timeout=10, test=None):
        end = time.time() + timeout
        with self.cond:
            while True:
                for i, (t, r) in enumerate(self.events):
                    if t == type and (not test or test(R(r.d))): del self.events[:i + 1]; return R(r.d)
                left = end - time.time()
                if left <= 0: raise TimeoutError(f'event {type}; have {[t for t, _ in self.events]}')
                self.cond.wait(left)
    def eval(self, code, json=True, timeout=10): st, d = self.call(104, s(code) + u32(json), timeout); v = R(d).s(); return v if st == 0 else ('FAILED', v)
    def png(self, path):
        import zlib
        w, h, d = self.pic; rows = b''.join(b'\0' + bytes(c for i in range(0, w * 4, 4) for c in (d[y * w * 4 + i + 2], d[y * w * 4 + i + 1], d[y * w * 4 + i])) for y in range(h))
        ch = lambda t, b: struct.pack('>I', len(b)) + t + b + struct.pack('>I', zlib.crc32(t + b))
        open(path, 'wb').write(b'\x89PNG\r\n\x1a\n' + ch(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 2, 0, 0, 0)) + ch(b'IDAT', zlib.compress(rows, 1)) + ch(b'IEND', b''))
