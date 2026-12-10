#!/usr/bin/env python3
"""The periodic URIs for tiles.c, on this computer: /tile.xml (an adaptive tile peeking at /web.png, tag "web"),
/badge.xml (a badge of 12) and /web.png. Prints its port, then serves until killed."""
import http.server, struct, sys, zlib


def png(w, h, pixel):
    rows = b"".join(b"\0" + b"".join(bytes(pixel(x, y)) for x in range(w)) for y in range(h))
    chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(rows)) + chunk(b"IEND", b""))


TILE = b"""<tile><visual branding="name"><binding template="TileMedium" hint-textStacking="bottom">
<image placement="peek" src="http://127.0.0.1:%d/web.png"/>
<text hint-style="body">From the web</text><text hint-style="captionSubtle" hint-wrap="true">Fetched by the launcher from the app's periodic URI</text>
</binding></visual></tile>"""
BADGE = b'<badge value="12"/>'
WEB = png(150, 150, lambda x, y: (40 + x, 90 + y // 2, 160))


class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        port = self.server.server_address[1]
        body, kind = {"/tile.xml": (TILE.replace(b"%d", str(port).encode()), "text/xml"), "/badge.xml": (BADGE, "text/xml"), "/web.png": (WEB, "image/png")}.get(
            self.path, (None, None))
        if body is None:
            self.send_error(404)
            return
        self.send_response(200)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(body)))
        if self.path == "/tile.xml":
            self.send_header("X-WNS-Tag", "web")
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *a):
        sys.stderr.write("server: %s\n" % (a[0] % a[1:]))


server = http.server.ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1]) if len(sys.argv) > 1 else 0), Handler)
print(server.server_address[1], flush=True)
server.serve_forever()
