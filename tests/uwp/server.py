#!/usr/bin/env python3
"""A WebSocket server on this computer for uwp.c. Prints its port. Paths: /echo sends a ping, then echoes each
message ("close": closes with 1000 "bye"; "fragments": sends "one two" in two frames); /refuse answers 401;
/redirect answers 302."""
import base64, hashlib, socket, struct, threading


def recv_exact(conn, size):
    data = b""
    while len(data) < size:
        chunk = conn.recv(size - len(data))
        if not chunk:
            raise EOFError
        data += chunk
    return data


def frame(opcode, payload, final=True):
    head = bytes([(0x80 if final else 0) | opcode])
    if len(payload) < 126:
        head += bytes([len(payload)])
    elif len(payload) < 65536:
        head += bytes([126]) + struct.pack(">H", len(payload))
    else:
        head += bytes([127]) + struct.pack(">Q", len(payload))
    return head + payload


def read_frame(conn):
    first, second = recv_exact(conn, 2)
    size = second & 0x7F
    if size == 126:
        size = struct.unpack(">H", recv_exact(conn, 2))[0]
    elif size == 127:
        size = struct.unpack(">Q", recv_exact(conn, 8))[0]
    mask = recv_exact(conn, 4)
    data = bytes(b ^ mask[i % 4] for i, b in enumerate(recv_exact(conn, size)))
    return bool(first & 0x80), first & 0x0F, data


def serve(conn):
    try:
        request = b""
        while b"\r\n\r\n" not in request:
            request += conn.recv(4096)
        lines = request.decode().split("\r\n")
        path = lines[0].split()[1]
        headers = {k.lower(): v.strip() for k, v in (l.split(":", 1) for l in lines[1:] if ":" in l)}
        if path.startswith("/refuse"):
            conn.sendall(b"HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n")
            return
        if path.startswith("/file"):
            body = b"hello wine-pogue download"
            conn.sendall(b"HTTP/1.1 200 OK\r\nContent-Length: %d\r\nConnection: close\r\n\r\n" % len(body) + body)
            return
        if path.startswith("/redirect"):
            conn.sendall(b"HTTP/1.1 302 Found\r\nLocation: /echo\r\nContent-Length: 0\r\nConnection: close\r\n\r\n")
            return
        key = headers["sec-websocket-key"] + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
        reply = ("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                 "Sec-WebSocket-Accept: %s\r\n" % base64.b64encode(hashlib.sha1(key.encode()).digest()).decode())
        if "sec-websocket-protocol" in headers:
            reply += "Sec-WebSocket-Protocol: %s\r\n" % headers["sec-websocket-protocol"].split(",")[0].strip()
        conn.sendall((reply + "\r\n").encode())
        conn.sendall(frame(9, b"ping"))
        message, kind, ponged = b"", 0, False
        while True:
            final, opcode, data = read_frame(conn)
            if opcode == 8:
                conn.sendall(frame(8, data[:2]))
                return
            if opcode == 9:
                conn.sendall(frame(10, data))
                continue
            if opcode == 10:
                if data not in (b"ping", b""):
                    return
                ponged = ponged or data == b"ping"
                continue
            kind = opcode or kind
            message += data
            if not final:
                continue
            if not ponged:
                return
            if message == b"close":
                conn.sendall(frame(8, struct.pack(">H", 1000) + b"bye"))
                read_frame(conn)
                return
            if message == b"fragments":
                conn.sendall(frame(1, b"one ", final=False) + frame(0, b"two"))
            elif message == b"header":
                conn.sendall(frame(1, headers.get("x-test", "").encode()))
            else:
                conn.sendall(frame(kind, message))
            message = b""
    except (EOFError, OSError):
        pass
    finally:
        conn.close()


listener = socket.socket()
listener.bind(("127.0.0.1", 0))
listener.listen()
print(listener.getsockname()[1], flush=True)
while True:
    threading.Thread(target=serve, args=(listener.accept()[0],), daemon=True).start()
