"""A local test HTTP server with Range support: range_server.py DIR PORT (binds 127.0.0.1 only)."""
import http.server, os, re, sys, functools

class Handler(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
    def send_head(self):
        path = self.translate_path(self.path)
        rng = self.headers.get('Range')
        if not rng or not os.path.isfile(path):
            return super().send_head()
        m = re.match(r'bytes=(\d*)-(\d*)', rng)
        size = os.path.getsize(path)
        start = int(m.group(1)) if m.group(1) else size - int(m.group(2))
        end = int(m.group(2)) if m.group(1) and m.group(2) else size - 1
        if start >= size:
            self.send_error(416); return None
        f = open(path, 'rb'); f.seek(start)
        self.send_response(206)
        self.send_header('Content-Type', self.guess_type(path))
        self.send_header('Accept-Ranges', 'bytes')
        self.send_header('Content-Range', 'bytes %d-%d/%d' % (start, end, size))
        self.send_header('Content-Length', str(end - start + 1))
        self.end_headers()
        self.remaining = end - start + 1
        return f
    def end_headers(self):
        self.send_header('Accept-Ranges', 'bytes')
        super().end_headers()
    def copyfile(self, src, dst):
        left = getattr(self, 'remaining', None)
        while True:
            chunk = src.read(65536 if left is None else min(65536, left))
            if not chunk: break
            try: dst.write(chunk)
            except (BrokenPipeError, ConnectionResetError): break
            if left is not None:
                left -= len(chunk)
                if left <= 0: break

http.server.ThreadingHTTPServer(('127.0.0.1', int(sys.argv[2])),
    functools.partial(Handler, directory=sys.argv[1])).serve_forever()
