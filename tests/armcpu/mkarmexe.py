#!/usr/bin/env python3
"""mkarmexe.py OUT.EXE: writes armtest.exe, a 32-bit ARM Windows program (PE, machine ARMNT, Thumb-2 code), with no
compiler: a small Thumb-2 assembler and PE writer of our own. The program uses the Visual C++ 2013 runtime for Store
apps (msvcr120_app.dll from the ARM VCLibs framework package) the way compiled apps do:

  _initterm runs an initializer of ours (a call from the runtime back into the program), malloc'd values in a
  pseudo-random order are sorted by qsort with a comparison function of ours, calloc'd memory holds a prime sieve
  below 2,000,000 (the speed test), sprintf formats the results (integers and a double: VFP code in the runtime),
  then kernel32's GetStdHandle/WriteFile print the line and ExitProcess ends with the number of failed checks.

Expected output: "initterm 42, qsort 20000 values, 0 out of order, 148933 primes below 2000000 (7.447%)".
The image has base relocations (MOVW/MOVT pairs and the data's pointers), as Windows on ARM requires.
"""
import struct, sys

BASE = 0x00400000
TEXT, RDATA, DATA, RELOC = 0x1000, 0x3000, 0x5000, 0x7000


class Asm:
    def __init__(self, base):
        self.base, self.code, self.labels, self.fixups, self.relocs = base, bytearray(), {}, [], []

    def here(self): return self.base + len(self.code)
    def label(self, name): self.labels[name] = self.here()
    def h(self, *hs):
        for x in hs: self.code += struct.pack('<H', x & 0xffff)

    # ---- data movement
    def mov32(self, rd, value):   # MOVW + MOVT; value may be a symbol resolved later (relocated: an address)
        at = len(self.code)
        self.h(0, 0, 0, 0)
        self.fixups.append(('mov32', at, rd, value))
        if isinstance(value, str): self.relocs.append(self.base + at)

    def _movw_movt(self, at, rd, v):
        def enc(op, imm):
            i, imm4, imm3, imm8 = (imm >> 11) & 1, (imm >> 12) & 15, (imm >> 8) & 7, imm & 0xff
            return struct.pack('<HH', op | (i << 10) | imm4, (imm3 << 12) | (rd << 8) | imm8)
        self.code[at:at + 8] = enc(0xf240, v & 0xffff) + enc(0xf2c0, v >> 16)

    def movr(self, rd, rm): self.h(0x4600 | ((rd >> 3) << 7) | (rm << 3) | (rd & 7))
    def movi(self, rd, imm):   # small constants
        if imm < 65536: self._w(0xf240, rd, imm)
        else: self.mov32(rd, imm)
    def _w(self, op, rd, imm):
        i, imm4, imm3, imm8 = (imm >> 11) & 1, (imm >> 12) & 15, (imm >> 8) & 7, imm & 0xff
        self.h(op | (i << 10) | imm4, (imm3 << 12) | (rd << 8) | imm8)

    def push(self, regs): self.h(0xe92d, sum(1 << r for r in regs))
    def pop(self, regs): self.h(0xe8bd, sum(1 << r for r in regs))

    # ---- memory
    def ldr(self, rt, rn, imm=0): self.h(0xf8d0 | rn, (rt << 12) | imm)
    def str_(self, rt, rn, imm=0): self.h(0xf8c0 | rn, (rt << 12) | imm)
    def ldrb(self, rt, rn, imm=0): self.h(0xf890 | rn, (rt << 12) | imm)
    def strb(self, rt, rn, imm=0): self.h(0xf880 | rn, (rt << 12) | imm)
    def ldr_idx(self, rt, rn, rm, shift=2): self.h(0xf850 | rn, (rt << 12) | (shift << 4) | rm)
    def str_idx(self, rt, rn, rm, shift=2): self.h(0xf840 | rn, (rt << 12) | (shift << 4) | rm)
    def ldrb_idx(self, rt, rn, rm): self.h(0xf810 | rn, (rt << 12) | rm)
    def strb_idx(self, rt, rn, rm): self.h(0xf800 | rn, (rt << 12) | rm)

    # ---- arithmetic
    def add(self, rd, rn, rm): self.h(0xeb00 | rn, (rd << 8) | rm)
    def sub(self, rd, rn, rm): self.h(0xeba0 | rn, (rd << 8) | rm)
    def subs(self, rd, rn, rm): self.h(0xebb0 | rn, (rd << 8) | rm)
    def addi(self, rd, rn, imm): self._w(0xf200 | rn, rd, imm)    # ADDW, imm12
    def subi(self, rd, rn, imm): self._w(0xf2a0 | rn, rd, imm)    # SUBW, imm12
    def cmp(self, rn, rm): self.h(0xebb0 | rn, 0x0f00 | rm)
    def cmpi(self, rn, imm): assert imm < 256; self.h(0xf1b0 | rn, 0x0f00 | imm)
    def mul(self, rd, rn, rm): self.h(0xfb00 | rn, 0xf000 | (rd << 8) | rm)
    def lsr(self, rd, rm, n): self.h(0xea4f, ((n >> 2) << 12) | (rd << 8) | ((n & 3) << 6) | (1 << 4) | rm)

    # ---- VFP
    def vmov_sr(self, sn, rt): self.h(0xee00 | (sn >> 1), (rt << 12) | 0x0a10 | ((sn & 1) << 7))
    def vcvt_f64_s32(self, dd, sm): self.h(0xeeb8, (dd << 12) | 0x0bc0 | ((sm & 1) << 5) | (sm >> 1))
    def vdiv_f64(self, dd, dn, dm): self.h(0xee80 | dn, (dd << 12) | 0x0b00 | dm)
    def vmul_f64(self, dd, dn, dm): self.h(0xee20 | dn, (dd << 12) | 0x0b00 | dm)
    def vmov_rrd(self, rt, rt2, dm): self.h(0xec50 | rt2, (rt << 12) | 0x0b10 | dm)

    # ---- branches
    COND = {'eq': 0, 'ne': 1, 'cs': 2, 'hs': 2, 'cc': 3, 'lo': 3, 'mi': 4, 'pl': 5, 'hi': 8, 'ls': 9,
            'ge': 10, 'lt': 11, 'gt': 12, 'le': 13}
    def b(self, target, cond=None):
        self.fixups.append(('b', len(self.code), cond, target)); self.h(0, 0)
    def bl(self, target): self.fixups.append(('bl', len(self.code), None, target)); self.h(0, 0)
    def blx(self, rm): self.h(0x4780 | (rm << 3))
    def bx_lr(self): self.h(0x4770)

    def call_import(self, sym):   # an import's IAT slot holds its address
        self.mov32(12, sym); self.ldr(12, 12); self.blx(12)

    def resolve(self, symbols):
        for kind, at, a, target in self.fixups:
            if kind == 'mov32':
                v = target
                if isinstance(target, str): v = symbols[target] if target in symbols else self.labels[target] | 1   # code: Thumb
                self._movw_movt(at, a, v)
                continue
            dest = self.labels[target] if target in self.labels else symbols[target]
            off = (dest & ~1) - (self.base + at + 4)
            if kind == 'b' and a:
                assert -(1 << 20) <= off < (1 << 20)
                s, imm = (off >> 20) & 1, off >> 1
                j1, j2, imm6, imm11 = (off >> 18) & 1, (off >> 19) & 1, (off >> 12) & 63, (off >> 1) & 0x7ff
                h1, h2 = 0xf000 | (s << 10) | (self.COND[a] << 6) | imm6, 0x8000 | (j1 << 13) | (j2 << 11) | imm11
            else:
                assert -(1 << 24) <= off < (1 << 24)
                s, i1, i2 = (off >> 24) & 1, (off >> 23) & 1, (off >> 22) & 1
                j1, j2 = (~(i1 ^ s)) & 1, (~(i2 ^ s)) & 1
                imm10, imm11 = (off >> 12) & 0x3ff, (off >> 1) & 0x7ff
                h1 = 0xf000 | (s << 10) | imm10
                h2 = (0xd000 if kind == 'bl' else 0x9000) | (j1 << 13) | (j2 << 11) | imm11
            self.code[at:at + 4] = struct.pack('<HH', h1, h2)


N, LIMIT = 20000, 2000000
IMPORTS = {'msvcr120_app.dll': ['_initterm', 'malloc', 'calloc', 'free', 'qsort', 'sprintf', 'strlen'],
           'kernel32.dll': ['GetStdHandle', 'WriteFile', 'ExitProcess']}


def program(a):
    a.label('start')
    a.push([3, 4, 5, 6, 7, 8, 9, 10, 11, 14])   # an even count: the stack stays 8-byte aligned
    a.subi(13, 13, 40)
    # _initterm: the runtime calls our initializer
    a.mov32(0, 'inits'); a.mov32(1, 'inits_end'); a.call_import('_initterm')
    a.mov32(11, 'inited'); a.ldr(11, 11)                           # r11 = 42 if it ran
    # N pseudo-random values (x = x * 1103515245 + 12345, value x >> 8), sorted by qsort and our compare
    a.movi(0, N * 4); a.call_import('malloc'); a.movr(4, 0)          # r4 = values
    a.movi(5, 0); a.mov32(6, 2026); a.mov32(7, 1103515245); a.movi(8, 12345)
    a.label('fill')
    a.mul(6, 6, 7); a.add(6, 6, 8); a.lsr(9, 6, 8); a.str_idx(9, 4, 5)
    a.addi(5, 5, 1); a.movi(9, N); a.cmp(5, 9); a.b('fill', 'lt')
    a.movr(0, 4); a.movi(1, N); a.movi(2, 4); a.mov32(3, 'compare'); a.call_import('qsort')
    a.movi(10, 0); a.movi(5, 1)                                      # r10 = values out of order
    a.label('verify')
    a.subi(9, 5, 1); a.ldr_idx(0, 4, 9); a.ldr_idx(1, 4, 5); a.cmp(0, 1); a.b('inorder', 'ls'); a.addi(10, 10, 1)
    a.label('inorder')
    a.addi(5, 5, 1); a.movi(9, N); a.cmp(5, 9); a.b('verify', 'lt')
    a.movr(0, 4); a.call_import('free')
    # the sieve: primes below LIMIT
    a.mov32(0, LIMIT); a.movi(1, 1); a.call_import('calloc'); a.movr(4, 0)   # r4 = composite flags
    a.movi(5, 2); a.movi(6, 0); a.mov32(7, LIMIT); a.movi(9, 1)    # r5 = i, r6 = primes
    a.label('sieve')
    a.ldrb_idx(0, 4, 5); a.cmpi(0, 0); a.b('next', 'ne')
    a.addi(6, 6, 1); a.add(8, 5, 5)                                 # j = 2i
    a.label('mark')
    a.cmp(8, 7); a.b('next', 'hs'); a.strb_idx(9, 4, 8); a.add(8, 8, 5); a.b('mark')
    a.label('next')
    a.addi(5, 5, 1); a.cmp(5, 7); a.b('sieve', 'lo')
    a.movr(0, 4); a.call_import('free')
    # percent = primes * 100.0 / LIMIT, in VFP registers
    a.vmov_sr(0, 6); a.vcvt_f64_s32(1, 0); a.movi(0, 100); a.vmov_sr(0, 0); a.vcvt_f64_s32(2, 0)
    a.vmul_f64(1, 1, 2); a.vmov_sr(0, 7); a.vcvt_f64_s32(2, 0); a.vdiv_f64(1, 1, 2); a.vmov_rrd(2, 3, 1)
    # sprintf(text, format, inited, N, out of order, primes, LIMIT, percent): the double goes 8-aligned on the stack
    a.str_(10, 13, 0); a.str_(6, 13, 4); a.str_(7, 13, 8); a.str_(2, 13, 16); a.str_(3, 13, 20)
    a.mov32(0, 'text'); a.mov32(1, 'format'); a.movr(2, 11); a.movi(3, N); a.call_import('sprintf')
    a.movr(5, 0)                                                     # length
    # checks: initterm ran, sorted, the right prime count
    a.movi(8, 0)
    a.cmpi(11, 42); a.b('ok1', 'eq'); a.addi(8, 8, 1); a.label('ok1')
    a.cmpi(10, 0); a.b('ok2', 'eq'); a.addi(8, 8, 1); a.label('ok2')
    a.mov32(9, 148933); a.cmp(6, 9); a.b('ok3', 'eq'); a.addi(8, 8, 1); a.label('ok3')
    a.mov32(0, 0xfffffff5); a.call_import('GetStdHandle')            # STD_OUTPUT_HANDLE
    a.movi(9, 0); a.str_(9, 13, 0); a.addi(3, 13, 24); a.mov32(1, 'text'); a.movr(2, 5); a.call_import('WriteFile')
    a.movr(0, 8); a.call_import('ExitProcess')
    a.addi(13, 13, 40); a.pop([3, 4, 5, 6, 7, 8, 9, 10, 11, 15])

    a.label('compare')            # int compare(const void *a, const void *b)
    a.ldr(0, 0); a.ldr(1, 1); a.sub(0, 0, 1); a.bx_lr()
    a.label('initializer')        # void initializer(void)
    a.mov32(0, 'inited'); a.movi(1, 42); a.str_(1, 0); a.bx_lr()


def build(out):
    a = Asm(BASE + TEXT)
    # .rdata: import descriptors, lookup tables, IATs, names, the format
    rdata, sym, relocs = bytearray(), {}, []
    dlls = list(IMPORTS)
    desc_size = 20 * (len(dlls) + 1)
    rdata += bytes(desc_size)
    layout = {}
    for dll in dlls:   # lookup table then address table, each zero-terminated
        layout[dll] = len(rdata); rdata += bytes(4 * (len(IMPORTS[dll]) + 1)) * 2
    names = {}
    for dll in dlls:
        for f in IMPORTS[dll]:
            if len(rdata) % 2: rdata += b'\0'
            names[f] = len(rdata); rdata += struct.pack('<H', 0) + f.encode() + b'\0'
        names[dll] = len(rdata); rdata += dll.encode() + b'\0'
    for i, dll in enumerate(dlls):
        ilt = layout[dll]; iat = ilt + 4 * (len(IMPORTS[dll]) + 1)
        struct.pack_into('<IIIII', rdata, 20 * i, RDATA + ilt, 0, 0, RDATA + names[dll], RDATA + iat)
        for j, f in enumerate(IMPORTS[dll]):
            struct.pack_into('<I', rdata, ilt + 4 * j, RDATA + names[f])
            struct.pack_into('<I', rdata, iat + 4 * j, RDATA + names[f])
            sym[f] = BASE + RDATA + iat + 4 * j
    iat_start = min(layout.values())
    while len(rdata) % 4: rdata += b'\0'
    sym['format'] = BASE + RDATA + len(rdata)
    rdata += b'initterm %d, qsort %d values, %d out of order, %d primes below %d (%.3f%%)\n\0'
    # .data: the initializer table (pointers: relocated), the flag, the text buffer
    data = bytearray()
    sym['inits'] = BASE + DATA; data += bytes(4); sym['inits_end'] = BASE + DATA + 4
    sym['inited'] = BASE + DATA + 4; data += bytes(4)
    sym['text'] = BASE + DATA + 8; data += bytes(256)

    program(a)
    a.resolve(sym)
    struct.pack_into('<I', data, 0, a.labels['initializer'] | 1)
    relocs = [(r, 7) for r in a.relocs] + [(BASE + DATA, 3)]   # IMAGE_REL_BASED_THUMB_MOV32, HIGHLOW
    entry = a.labels['start'] - BASE
    code = bytes(a.code)
    assert len(code) <= RDATA - TEXT and len(rdata) <= DATA - RDATA

    # .reloc: blocks per 4 KB page
    reloc = bytearray()
    pages = {}
    for addr, kind in relocs: pages.setdefault((addr - BASE) & ~0xfff, []).append(((addr - BASE) & 0xfff) | (kind << 12))
    for page in sorted(pages):
        ents = sorted(pages[page]) + ([0] if len(pages[page]) % 2 else [])
        reloc += struct.pack('<II', page, 8 + 2 * len(ents)) + b''.join(struct.pack('<H', e) for e in ents)

    def align(b, n=0x200): return bytes(b) + bytes(-len(b) % n)
    sections = [(b'.text', TEXT, code, 0x60000020), (b'.rdata', RDATA, rdata, 0x40000040),
                (b'.data', DATA, data, 0xc0000040), (b'.reloc', RELOC, reloc, 0x42000040)]
    headers = 0x400
    image_size = RELOC + 0x1000
    dosh = bytearray(0x80); dosh[0:2] = b'MZ'; struct.pack_into('<I', dosh, 0x3c, 0x80)
    coff = struct.pack('<4sHHIIIHH', b'PE\0\0', 0x1c4, len(sections), 0, 0, 0, 0xe0, 0x0122)
    dirs = [(0, 0)] * 16
    dirs[1] = (RDATA, desc_size); dirs[5] = (RELOC, len(reloc))
    dirs[12] = (RDATA + iat_start, sum(4 * (len(v) + 1) for v in IMPORTS.values()) * 2)
    opt = struct.pack('<HBBIIIIIIIIIHHHHHHIIIIHHIIIIII', 0x10b, 12, 0, len(align(code)), 0, 0, entry | 1, TEXT, RDATA,
                      BASE, 0x1000, 0x200, 6, 2, 0, 0, 6, 2, 0, image_size, headers, 0, 3, 0x8140,
                      0x100000, 0x1000, 0x100000, 0x1000, 0, 16)
    opt += b''.join(struct.pack('<II', *d) for d in dirs)
    sh, body, off = bytearray(), bytearray(), headers
    for name, va, content, ch in sections:
        raw = align(content)
        sh += struct.pack('<8sIIIIIIHHI', name, max(len(content), 1), va, len(raw), off, 0, 0, 0, 0, ch)
        body += raw; off += len(raw)
    head = bytes(dosh) + coff + opt + sh
    with open(out, 'wb') as f: f.write(head + bytes(headers - len(head)) + body)
    print('%s: %d bytes of Thumb-2 code, %d relocations' % (out, len(code), len(relocs)))


if __name__ == '__main__':
    build(sys.argv[1] if len(sys.argv) > 1 else 'armtest.exe')
