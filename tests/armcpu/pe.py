#!/usr/bin/env python3
# pe.py DLL...: a PE image's machine, entry point, imports and exports count (for the ARM loader's shims)
import struct, sys

def parse(path):
    d = open(path, 'rb').read()
    pe = struct.unpack_from('<I', d, 0x3c)[0]
    ns = struct.unpack_from('<H', d, pe + 6)[0]; osz = struct.unpack_from('<H', d, pe + 20)[0]; opt = pe + 24
    secs = []
    for i in range(ns):
        o = opt + osz + 40 * i
        vs, va, rs, rp = struct.unpack_from('<IIII', d, o + 8); secs.append((va, vs, rp, rs))
    def r2o(r):
        for va, vs, rp, rs in secs:
            if va <= r < va + max(vs, rs): return r - va + rp
    dd = lambda i: struct.unpack_from('<II', d, opt + 96 + 8 * i)
    imports = {}
    irva, _ = dd(1)
    o = r2o(irva) if irva else None
    while o is not None:
        ilt, _, _, nm, iat = struct.unpack_from('<IIIII', d, o)
        if not nm: break
        name = d[r2o(nm):].split(b'\0')[0].decode(); fs = []; p = r2o(ilt or iat)
        while True:
            e, = struct.unpack_from('<I', d, p); p += 4
            if not e: break
            fs.append(d[r2o(e) + 2:].split(b'\0')[0].decode() if not e & 0x80000000 else '#%d' % (e & 0xffff))
        imports[name] = fs; o += 20
    return struct.unpack_from('<H', d, pe + 4)[0], imports

if __name__ == '__main__':
    for f in sys.argv[1:]:
        m, imp = parse(f)
        for k, v in imp.items():
            for n in v: print(k, n)
