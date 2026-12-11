#!/usr/bin/env python3
"""Differential test of the ARM CPU (the JIT, through jitrun.cpp).

Generates a static 32-bit ARM Linux ELF program of random Thumb-2 and VFP test cases (encoded here; no assembler
needed), runs it under a reference user-mode ARM emulator (--ref) and under armrun (the JIT wowarmhw.dll uses, tests/armcpu/jitrun.cpp), and compares
registers r0-r12, d0-d15, the flags and all memory the cases touch.

usage: difftest.py [--cases N] [--seed S] [--runs K] [--armrun PATH] [--ref COMMAND] [--keep DIR]
"""

import argparse
import os
import random
import struct
import subprocess
import sys
import tempfile

CODE_BASE = 0x10000
DATA_BASE = 0x200000
SCRATCH = 256          # bytes of scratch memory per case
APSR_MASK = 0xf80f0000

# ---------------------------------------------------------------- encoders (each returns a list of halfwords)


def t32(h1, h2):
    return [h1 & 0xffff, h2 & 0xffff]


def movw(rd, imm):
    return t32(0xf240 | ((imm >> 11) & 1) << 10 | (imm >> 12) & 15, ((imm >> 8) & 7) << 12 | rd << 8 | imm & 0xff)


def movt(rd, imm):
    return t32(0xf2c0 | ((imm >> 11) & 1) << 10 | (imm >> 12) & 15, ((imm >> 8) & 7) << 12 | rd << 8 | imm & 0xff)


def mov32(rd, val):
    return movw(rd, val & 0xffff) + movt(rd, val >> 16)


def ldr_imm12(rt, rn, imm):
    return t32(0xf8d0 | rn, rt << 12 | imm)


MSR_APSR_R0 = t32(0xf380, 0x8c00)
MRS_R0 = t32(0xf3ef, 0x8000)
LDM_R12_ALL = t32(0xe89c, 0x1fff)
PUSHW_R0_R12 = t32(0xe92d, 0x1fff)
PUSH_R0 = [0xb401]
MOV_SP_R11 = [0x46dd]
SVC0 = [0xdf00]

# ---------------------------------------------------------------- random values

R = random.Random()


def rval():
    k = R.randrange(10)
    if k == 0:
        return R.choice([0, 1, 2, 0xffffffff, 0x80000000, 0x7fffffff, 0xfffffffe, 0x80000001, 0xffff, 0x8000, 0x7fff])
    if k == 1:
        return R.randrange(64)
    if k == 2:
        return (-R.randrange(1, 64)) & 0xffffffff
    if k == 3:
        return R.randrange(1 << 16)
    return R.getrandbits(32)


def lo():
    return R.randrange(8)


def reg():
    return R.randrange(13)


def regs(n):
    return R.sample(range(13), n)

# ---------------------------------------------------------------- generators: return (halfwords, overrides, name)
# overrides: dict reg -> ("scratch", offset) or int value


def g_t16_shift_addsub():
    return [R.randrange(0x0000, 0x4000)], {}, "t16 shift/add/sub/mov/cmp"


def g_t16_dp():
    return [0x4000 | R.randrange(0x400)], {}, "t16 data processing"


def g_t16_special():
    op = R.randrange(3)
    while True:
        rdn, rm = reg(), reg()
        if op != 1 or rdn >= 8 or rm >= 8:
            break
    return [0x4400 | op << 8 | (rdn & 8) << 4 | rm << 3 | (rdn & 7)], {}, "t16 add/cmp/mov high"


def g_t16_misc():
    if R.randrange(2):
        return [0xb200 | R.randrange(4) << 6 | lo() << 3 | lo()], {}, "t16 extend"
    return [0xba00 | R.choice([0, 1, 3]) << 6 | lo() << 3 | lo()], {}, "t16 rev"


DP_OPS = [0, 1, 2, 3, 4, 8, 10, 11, 13, 14]


def dp_fields():
    op = R.choice(DP_OPS)
    s = R.randrange(2)
    rn, rd = reg(), reg()
    if op in (2, 3) and R.randrange(4) == 0:
        rn = 15                      # MOV, MVN
    if op in (0, 4, 8, 13) and R.randrange(4) == 0:
        rd, s = 15, 1                # TST, TEQ, CMN, CMP
    return op, s, rn, rd


def g_t32_dp_imm():
    op, s, rn, rd = dp_fields()
    i, imm3, imm8 = R.randrange(2), R.randrange(8), R.randrange(256)
    return t32(0xf000 | i << 10 | op << 5 | s << 4 | rn, imm3 << 12 | rd << 8 | imm8), {}, "t32 dp modified imm"


def g_t32_dp_shift():
    imm5, typ = R.randrange(32), R.randrange(4)
    if R.randrange(8) == 0:
        op, s, rn, rd = 6, 0, reg(), reg()
        typ = R.choice([0, 2])
    else:
        op, s, rn, rd = dp_fields()
    return t32(0xea00 | op << 5 | s << 4 | rn, (imm5 >> 2) << 12 | rd << 8 | (imm5 & 3) << 6 | typ << 4 | reg()), {}, \
        "t32 dp shifted reg"


def g_t32_reg_shift():
    return t32(0xfa00 | R.randrange(4) << 5 | R.randrange(2) << 4 | reg(), 0xf000 | reg() << 8 | reg()), {}, \
        "t32 shift by reg"


def g_t32_plain_imm():
    rd, rn = reg(), reg()
    k = R.randrange(8)
    imm16 = R.randrange(1 << 16)
    i, imm3, imm8, imm4 = (imm16 >> 11) & 1, (imm16 >> 8) & 7, imm16 & 0xff, imm16 >> 12
    if k == 0:
        op = R.choice([0x00, 0x0a])
        return t32(0xf200 | i << 10 | op << 4 | rn, imm3 << 12 | rd << 8 | imm8), {}, "addw/subw"
    if k == 1:
        return t32(0xf200 | i << 10 | R.choice([0x04, 0x0c]) << 4 | imm4, imm3 << 12 | rd << 8 | imm8), {}, "movw/movt"
    lsb = R.randrange(32)
    if k == 2:
        w = R.randrange(32 - lsb)
        op = R.choice([0x14, 0x1c])
        return t32(0xf300 | (op & 0xf) << 4 | rn, (lsb >> 2) << 12 | rd << 8 | (lsb & 3) << 6 | w), {}, "sbfx/ubfx"
    if k == 3:
        msb = R.randrange(lsb, 32)
        if R.randrange(4) == 0:
            rn = 15
        return t32(0xf360 | rn, (lsb >> 2) << 12 | rd << 8 | (lsb & 3) << 6 | msb), {}, "bfi/bfc"
    if k == 4:
        # SSAT/USAT (sh=0 any shift, sh=1 shift 1..31)
        op = R.choice([0x10, 0x18])
        sh = R.randrange(2)
        if sh and lsb == 0:
            lsb = 1
        return t32(0xf300 | (op & 0xf) << 4 | sh << 5 | rn, (lsb >> 2) << 12 | rd << 8 | (lsb & 3) << 6 | R.randrange(32)), \
            {}, "ssat/usat"
    if k == 5:
        op = R.choice([0x12, 0x1a])
        return t32(0xf300 | (op & 0xf) << 4 | rn, rd << 8 | R.randrange(16)), {}, "ssat16/usat16"
    return g_t32_dp_imm()


def g_mul():
    k = R.randrange(6)
    rd, rn, rm, ra = reg(), reg(), reg(), reg()
    if k == 0:
        return t32(0xfb00 | rn, (R.choice([ra, 15])) << 12 | rd << 8 | rm), {}, "mul/mla"
    if k == 1:
        return t32(0xfb00 | rn, ra << 12 | rd << 8 | 0x10 | rm), {}, "mls"
    if k == 2:
        return t32(0xfb10 | rn, R.choice([ra, 15]) << 12 | rd << 8 | R.randrange(4) << 4 | rm), {}, "smla/smul xy"
    if k == 3:
        return t32(0xfb50 | rn, R.choice([ra, 15]) << 12 | rd << 8 | R.randrange(2) << 4 | rm), {}, "smmla/smmul"
    if k == 4:
        lo_, hi_ = regs(2)
        op1, op2 = R.choice([(0, 0), (2, 0), (4, 0), (6, 0), (6, 6)])
        return t32(0xfb80 | op1 << 4 | rn, lo_ << 12 | hi_ << 8 | op2 << 4 | rm), {}, "long multiply"
    ov = {}
    if R.randrange(3) == 0:
        ov[rm] = R.choice([0, 0xffffffff, 1])
        if rn != rm:
            ov[rn] = R.choice([0x80000000, 7, 0xffffffff])
    return t32(0xfb90 | R.choice([1, 3]) << 4 | rn, 0xf000 | rd << 8 | 0xf0 | rm), ov, "sdiv/udiv"


def g_misc():
    rd, rn, rm = reg(), reg(), reg()
    if R.randrange(2):
        op1, op2 = R.choice([(9, 8), (9, 9), (9, 10), (9, 11), (11, 8), (10, 8)])
        if op1 == 10:
            return t32(0xfa00 | op1 << 4 | rn, 0xf000 | rd << 8 | op2 << 4 | rm), {}, "sel"
        return t32(0xfa00 | op1 << 4 | rm, 0xf000 | rd << 8 | op2 << 4 | rm), {}, "rev/rbit/clz"
    op1 = R.randrange(6)
    if R.randrange(3) == 0:
        rn = 15
    return t32(0xfa00 | op1 << 4 | rn, 0xf000 | rd << 8 | 0x80 | R.randrange(4) << 4 | rm), {}, "extend(+add)"


def g_it():
    firstcond = R.randrange(14)
    n = R.randrange(1, 5)
    bits = [R.randrange(2) for _ in range(n - 1)]
    # mask: bits 3..(4-n+1) say then (= firstcond[0]) or else (!firstcond[0]); then a terminating 1
    mask = 0
    for k, b in enumerate(bits):
        mask |= ((firstcond & 1) if b else (1 - (firstcond & 1))) << (3 - k)
    mask |= 1 << (4 - n)
    hw = [0xbf00 | firstcond << 4 | mask]
    for _ in range(n):
        while True:
            g = R.choice([g_t16_shift_addsub, g_t16_dp, g_t16_special, g_t32_dp_imm, g_t32_dp_shift, g_mul])
            ins = g()[0]
            if not (len(ins) == 1 and (ins[0] & 0xffc0) == 0):   # MOVS (LSL #0) is UNPREDICTABLE in an IT block
                break
        hw += ins
    return hw, {}, "it block"


def scratch_reg_overrides(base_regs, index_regs=()):
    ov = {}
    for b in base_regs:
        ov[b] = ("scratch", R.randrange(64, 128, 4))
    for x in index_regs:
        ov[x] = R.randrange(0, 16)      # scaled by up to 8, still inside the scratch block
    return ov


def g_mem():
    k = R.randrange(10)
    if k == 0:   # T16 register offset
        rt, rn, rm = R.sample(range(8), 3)
        return [0x5000 | R.randrange(8) << 9 | rm << 6 | rn << 3 | rt], scratch_reg_overrides([rn], [rm]), "t16 ldr/str reg"
    if k == 1:   # T16 immediate word/byte/half
        rt, rn = R.sample(range(8), 2)
        top = R.choice([0x6000, 0x6800, 0x7000, 0x7800, 0x8000, 0x8800])
        return [top | R.randrange(32) << 6 | rn << 3 | rt], scratch_reg_overrides([rn]), "t16 ldr/str imm"
    if k == 2:   # T32 imm12
        rt, rn = regs(2)
        size, load, sgn = R.randrange(3), R.randrange(2), 0
        if load and size < 2:
            sgn = R.randrange(2)
        return t32(0xf880 | sgn << 8 | size << 5 | load << 4 | rn, rt << 12 | R.randrange(128)), \
            scratch_reg_overrides([rn]), "t32 ldr/str imm12"
    if k == 3:   # T32 imm8 P U W
        rt, rn = regs(2)
        size, load, sgn = R.randrange(3), R.randrange(2), 0
        if load and size < 2:
            sgn = R.randrange(2)
        p, u, w = R.choice([(1, 1, 1), (1, 0, 1), (0, 1, 1), (0, 0, 1), (1, 0, 0)])
        return t32(0xf800 | sgn << 8 | size << 5 | load << 4 | rn, rt << 12 | 0x800 | p << 10 | u << 9 | w << 8 |
                   R.randrange(64)), scratch_reg_overrides([rn]), "t32 ldr/str imm8 pre/post"
    if k == 4:   # T32 register offset
        rt, rn, rm = regs(3)
        size, load, sgn = R.randrange(3), R.randrange(2), 0
        if load and size < 2:
            sgn = R.randrange(2)
        return t32(0xf800 | sgn << 8 | size << 5 | load << 4 | rn, rt << 12 | R.randrange(4) << 4 | rm), \
            scratch_reg_overrides([rn], [rm]), "t32 ldr/str reg"
    if k == 5:   # LDRD/STRD
        rt, rt2, rn = regs(3)
        p, u, w = R.choice([(1, 1, 0), (1, 0, 0), (1, 1, 1), (1, 0, 1), (0, 1, 1), (0, 0, 1)])
        load = R.randrange(2)
        return t32(0xe840 | p << 8 | u << 7 | w << 5 | load << 4 | rn, rt << 12 | rt2 << 8 | R.randrange(8)), \
            scratch_reg_overrides([rn]), "ldrd/strd"
    if k == 6:   # T16 LDM/STM
        rn = lo()
        lst = R.randrange(1, 256)
        load = R.randrange(2)
        if not load:
            lst &= ~(1 << rn)
            if not lst:
                lst = 1 << ((rn + 1) % 8)
        return [0xc000 | load << 11 | rn << 8 | lst], scratch_reg_overrides([rn]), "t16 ldm/stm"
    if k == 7:   # T32 LDM/STM IA/DB
        rn = reg()
        lst = R.randrange(1, 1 << 13) & ~(1 << rn)
        while bin(lst).count("1") < 2:
            lst |= 1 << R.choice([x for x in range(13) if x != rn])
        op = R.choice([1, 2])
        return t32(0xe800 | op << 7 | R.randrange(2) << 5 | R.randrange(2) << 4 | rn, lst), \
            scratch_reg_overrides([rn]), "t32 ldm/stm"
    if k == 8:   # LDREX + STREX
        rt, rn, rs, rt2 = regs(4)
        hw = t32(0xe850 | rn, rt << 12 | 0xf00) + t32(0xe840 | rn, rt2 << 12 | rs << 8)
        return hw, scratch_reg_overrides([rn]), "ldrex/strex"
    # literal
    rt = reg()
    return t32(0xf85f | R.randrange(2) << 7, rt << 12 | R.randrange(64)), {}, "ldr literal"


def g_branch():
    k = R.randrange(5)
    a, b = R.sample(range(8), 2)
    add_a = 0x3000 | a << 8 | R.randrange(1, 256)          # adds a, #imm (sets flags)
    add_b = 0x3000 | b << 8 | R.randrange(1, 256)
    if k == 0:   # b<cond> over one instruction
        return [0xd000 | R.randrange(14) << 8 | 0, add_a, add_b], {}, "b<cond> 16"
    if k == 1:   # b<cond>.w over one
        cond = R.randrange(14)
        return t32(0xf000 | cond << 6, 0x8000 | 1) + [add_a, add_b], {}, "b<cond>.w"
    if k == 2:   # cbz/cbnz over one
        ov = {a: R.choice([0, 0, 5])}
        return [0xb100 | R.randrange(2) << 11 | 0 << 3 | a, add_b, add_b], ov, "cbz/cbnz"
    if k == 3:   # bl + bx lr
        c = R.sample(range(8), 1)[0]
        hw = t32(0xf000, 0xf800 | 1) + [0xe002] + [add_a, 0x4600 | 14 << 3 | c, 0x4770]
        return hw, {}, "bl/bx"
    # tbb/tbh with an index of 0..3
    h = R.randrange(2)
    idx = R.randrange(4)
    tbl = [1, 2, 3, 4] if not h else [1, 2, 3, 4]
    if h:
        table = []
        for t in tbl:
            table.append(len(tbl) + t - 1 + 0)
        hw = t32(0xe8df, 0xf010 | a)
        # halfword table: target = pc+4 + 2*entry; table starts at pc+4
        entries = [4 + i for i in range(4)]
        hw += entries
        hw += [0x3001, 0x3001, 0x3001, 0x3001]
    else:
        hw = t32(0xe8df, 0xf000 | a)
        entries = [2 + i for i in range(4)]
        hw += [entries[0] | entries[1] << 8, entries[2] | entries[3] << 8]
        hw += [0x3001, 0x3001, 0x3001, 0x3001]
    ov = {a: idx}
    if a == 0:
        ov = {0: idx}
    return hw, ov, "tbb/tbh"


GENS = [(g_t16_shift_addsub, 3), (g_t16_dp, 3), (g_t16_special, 1), (g_t16_misc, 1), (g_t32_dp_imm, 3),
        (g_t32_dp_shift, 3), (g_t32_reg_shift, 2), (g_t32_plain_imm, 3), (g_mul, 3), (g_misc, 2), (g_it, 3),
        (g_mem, 5), (g_branch, 2)]


def pick_gen():
    total = sum(w for _, w in GENS)
    x = R.randrange(total)
    for g, w in GENS:
        if x < w:
            return g
        x -= w

# ---------------------------------------------------------------- VFP

def fval_d():
    k = R.randrange(14)
    if k == 0:
        return R.choice([0.0, -0.0, 1.0, -1.0, 0.5, 2.0, 3.0, -2.5, 1e300, -1e300, 2147483647.5, -2147483648.75,
                         4294967296.0, 1e-310])
    if k == 1:
        return struct.unpack("<d", struct.pack("<Q", R.choice([0x7ff0000000000000, 0xfff0000000000000,
                                                               0x7ff8000000000000, 0x7ff4000000000001,
                                                               0xfff8000000000123])))[0]
    if k == 2:
        return float(R.randrange(-100000, 100000))
    if k == 3:
        return R.randrange(-8, 8) + 0.5
    return R.uniform(-1, 1) * 2.0 ** R.randrange(-40, 40)


def fbits_s():
    k = R.randrange(12)
    if k == 0:
        return R.choice([0x7f800000, 0xff800000, 0x7fc00000, 0x7fa00001, 0x80000000, 0x00000001, 0x7f7fffff])
    v = fval_d()
    try:
        return struct.unpack("<I", struct.pack("<f", v))[0]
    except OverflowError:
        return 0x7f800000


def fp_input():
    out = bytearray()
    for _ in range(16):
        if R.randrange(2):
            out += struct.pack("<d", fval_d()) if R.randrange(8) else struct.pack("<Q", R.getrandbits(64))
        else:
            out += struct.pack("<II", fbits_s(), fbits_s())
    return bytes(out)


def sreg():
    x = R.randrange(32)
    return x >> 1, x & 1          # Vx, low bit


def dreg():
    return R.randrange(16), 0


def g_vfp_dp():
    opc1, op = R.choice([(0, 0), (0, 1), (1, 0), (1, 1), (2, 0), (2, 1), (3, 0), (3, 1), (4, 0), (5, 0), (5, 1),
                         (6, 0), (6, 1)])
    sz = R.randrange(2)
    (vd, D), (vn, N), (vm, M) = [dreg() if sz else sreg() for _ in range(3)]
    return t32(0xee00 | (opc1 >> 2) << 7 | D << 6 | (opc1 & 3) << 4 | vn,
               vd << 12 | 0xa00 | sz << 8 | N << 7 | op << 6 | M << 5 | vm), {}, "vfp arithmetic"


def g_vfp_misc():
    sz = R.randrange(2)
    (vd, D), (vm, M) = [dreg() if sz else sreg() for _ in range(2)]
    k = R.randrange(12)
    def other(opc2, opc3, vd=vd, D=D, vm=vm, M=M, sz=sz):
        return t32(0xeeb0 | D << 6 | opc2, vd << 12 | 0xa00 | sz << 8 | opc3 << 6 | M << 5 | vm)
    if k == 0:
        imm = R.randrange(256)
        return t32(0xeeb0 | D << 6 | imm >> 4, vd << 12 | 0xa00 | sz << 8 | imm & 15), {}, "vmov imm"
    if k == 1:
        return other(R.randrange(2), R.choice([1, 3])), {}, "vmov/vabs/vneg/vsqrt"
    if k == 2:
        z = R.randrange(2)
        hw = other(4 + z, R.choice([1, 3]), vm=0 if z else vm, M=0 if z else M)
        if R.randrange(2):
            hw += t32(0xeef1, 0xfa10)                       # vmrs APSR_nzcv, fpscr
        return hw, {}, "vcmp"
    if k == 3 and R.randrange(2):   # VCVTB/VCVTT half <-> single, single registers, opc3 bit 1 = top half
        (vd, D), (vm, M) = sreg(), sreg()
        return other(2 + R.randrange(2), 1 | R.randrange(2) << 1, vd=vd, D=D, vm=vm, M=M, sz=0), {}, "vcvtb/t half"
    if k == 3:   # VCVT double <-> single: the destination has the other size
        if sz:
            (vd, D) = sreg()
        else:
            (vd, D) = dreg()
        return other(7, 3, vd=vd, D=D), {}, "vcvt f32<->f64"
    if k == 4:   # integer -> fp, source single
        (vm, M) = sreg()
        return other(8, R.choice([1, 3]), vm=vm, M=M), {}, "vcvt int->fp"
    if k == 5:   # fp -> integer, destination single
        (vd, D) = sreg()
        return other(R.choice([12, 13]), R.choice([1, 3]), vd=vd, D=D), {}, "vcvt fp->int"
    if k == 6:   # VMOV core <-> single
        vn, N = sreg()
        rt = reg()
        L = R.randrange(2)
        return t32(0xee00 | L << 4 | vn, rt << 12 | 0xa10 | N << 7), {}, "vmov core<->single"
    if k == 7:   # VMOV two core <-> double / two singles
        rt, rt2 = regs(2)
        op = R.randrange(2)
        if not sz:
            x = R.randrange(31)
            vm, M = x >> 1, x & 1
        return t32(0xec40 | op << 4 | rt2, rt << 12 | 0xa00 | sz << 8 | 0x10 | M << 5 | vm), {}, "vmov 2 core"
    if k == 8:   # scalar
        rt, dn = reg(), R.randrange(16)
        L = R.randrange(2)
        form = R.randrange(3)
        if form == 0:
            opc1, opc2, u = R.randrange(2), 0, 0
        elif form == 1:
            opc1, opc2, u = 2 | R.randrange(2), R.randrange(4), L and R.randrange(2)
        else:
            opc1, opc2, u = R.randrange(2), 1 | R.randrange(2) << 1, L and R.randrange(2)
        return t32(0xee00 | u << 7 | opc1 << 5 | L << 4 | dn, rt << 12 | 0xb10 | opc2 << 5), {}, "vmov scalar"
    rn = reg()
    if k == 9:   # VLDR/VSTR
        u, L = R.randrange(2), R.randrange(2)
        return t32(0xed00 | u << 7 | D << 6 | L << 4 | rn, vd << 12 | 0xa00 | sz << 8 | R.randrange(16)), \
            scratch_reg_overrides([rn]), "vldr/vstr"
    # VLDM/VSTM IA (optional writeback) or DB (writeback)
    L = R.randrange(2)
    if sz:
        vd = R.randrange(16)
        count = R.randrange(1, min(8, 16 - vd) + 1)
        imm8 = count * 2
    else:
        first = R.randrange(32)
        vd, D = first >> 1, first & 1
        imm8 = R.randrange(1, min(16, 32 - first) + 1)
    if R.randrange(2):
        h1 = 0xec80 | D << 6 | R.randrange(2) << 5 | L << 4 | rn
    else:
        h1 = 0xed20 | D << 6 | L << 4 | rn
    return t32(h1, vd << 12 | 0xa00 | sz << 8 | imm8), scratch_reg_overrides([rn]), "vldm/vstm"


def g_neon_ldst():
    # VLD1/VST1 of 1-4 whole d registers (multiple single elements), no alignment hint; writeback none (Rm=15),
    # by the size (Rm=13) or by a register
    regs = R.randrange(1, 5)
    vd = R.randrange(0, 16 - regs + 1)
    rn = lo() if R.randrange(2) else R.randrange(13)
    kind = R.randrange(3)
    rm = 15 if kind == 0 else 13 if kind == 1 else R.choice([r for r in range(13) if r != rn])
    L, size = R.randrange(2), R.randrange(4)
    typ = {1: 7, 2: 10, 3: 6, 4: 2}[regs]
    ov = scratch_reg_overrides([rn], [rm] if rm < 13 else [])
    return t32(0xf900 | L << 5 | rn, vd << 12 | typ << 8 | size << 6 | rm), ov, "vld1/vst1"


def g_neon_ldst_struct():
    # VLD1-4/VST1-4: whole registers (multiple structures), one lane, or one structure to all lanes (loads only);
    # no alignment hints
    rn = lo() if R.randrange(2) else R.randrange(13)
    kind = R.randrange(3)
    wb = R.randrange(3)
    rm = 15 if wb == 0 else 13 if wb == 1 else R.choice([r for r in range(13) if r != rn])
    ov = scratch_reg_overrides([rn], [rm] if rm < 13 else [])
    L = R.randrange(2)
    if kind == 0:
        typ = R.choice([7, 10, 6, 2, 8, 9, 3, 4, 5, 0, 1])
        n, regs, inc = {7: (1, 1, 1), 10: (1, 2, 1), 6: (1, 3, 1), 2: (1, 4, 1), 8: (2, 1, 1), 9: (2, 1, 2),
                        3: (2, 2, 2), 4: (3, 1, 1), 5: (3, 1, 2), 0: (4, 1, 1), 1: (4, 1, 2)}[typ]
        size = R.randrange(4 if n == 1 else 3)
        vd = R.randrange(0, 16 - ((n - 1) * inc + regs) + 1)
        return t32(0xf900 | L << 5 | rn, vd << 12 | typ << 8 | size << 6 | rm), ov, "vld/vst structures"
    n = R.randrange(1, 5)
    if kind == 1:
        size = R.randrange(3)
        inc = R.randrange(1, 3) if n > 1 and size else 1
        index = R.randrange(8 >> size)
        ia = index << (size + 1) | (inc - 1) << size
        vd = R.randrange(0, 16 - (n - 1) * inc)
        return t32(0xf980 | L << 5 | rn, vd << 12 | size << 10 | (n - 1) << 8 | ia << 4 | rm), ov, "vld/vst lane"
    sz, t = R.randrange(3), R.randrange(2)
    regs, inc = (t + 1, 1) if n == 1 else (1, t + 1)
    vd = R.randrange(0, 16 - ((n - 1) * inc + regs) + 1)
    return t32(0xf9a0 | rn, vd << 12 | 3 << 10 | (n - 1) << 8 | sz << 6 | t << 5 | rm), ov, "vld all lanes"


GENS += [(g_vfp_dp, 6), (g_vfp_misc, 6), (g_neon_ldst, 3), (g_neon_ldst_struct, 3)]


# ---------------------------------------------------------------- NEON data processing (A32 fields in Thumb form)


def neon(u, hi, lo):
    """111U 1111 <A32 bits 23-16> | <A32 bits 15-0>"""
    return t32(0xef00 | u << 12 | hi, lo)


def nregs(q, n=3):
    return [R.randrange(8) * 2 if q else R.randrange(16) for _ in range(n)]


def three(u, size, opc, b4, q, d, n, m, top=0):
    return neon(u, top << 7 | size << 4 | n, d << 12 | opc << 8 | q << 6 | b4 << 4 | m)


NEON_INT3 = [  # (opc, b4, u choices, sizes)
    (0, 0, (0, 1), (0, 1, 2)), (0, 1, (0, 1), (0, 1, 2, 3)), (1, 0, (0, 1), (0, 1, 2)), (1, 1, (0, 1), (0, 1, 2, 3)),
    (2, 0, (0, 1), (0, 1, 2)), (2, 1, (0, 1), (0, 1, 2, 3)), (3, 0, (0, 1), (0, 1, 2)), (3, 1, (0, 1), (0, 1, 2)),
    (4, 0, (0, 1), (0, 1, 2, 3)), (5, 0, (0, 1), (0, 1, 2, 3)), (6, 0, (0, 1), (0, 1, 2)), (6, 1, (0, 1), (0, 1, 2)),
    (7, 0, (0, 1), (0, 1, 2)), (7, 1, (0, 1), (0, 1, 2)), (8, 0, (0, 1), (0, 1, 2, 3)), (8, 1, (0, 1), (0, 1, 2)),
    (9, 0, (0, 1), (0, 1, 2)), (9, 1, (0,), (0, 1, 2)), (9, 1, (1,), (0,)),
    (10, 0, (0, 1), (0, 1, 2)), (10, 1, (0, 1), (0, 1, 2)), (11, 1, (0,), (0, 1, 2)),
    (4, 1, (0, 1), (0, 1, 2, 3)), (5, 1, (0, 1), (0, 1, 2, 3)), (11, 0, (0, 1), (1, 2)),
]


def g_neon_int3():
    opc, b4, us, sizes = R.choice(NEON_INT3)
    q = 0 if opc == 10 or (opc == 11 and b4) else R.randrange(2)
    d, n, m = nregs(q)
    return three(R.choice(us), R.choice(sizes), opc, b4, q, d, n, m), {}, "neon int 3-same"


NEON_F3 = [  # (opc, b4, u, ops, pairwise)
    (12, 1, 0, (0, 1), 0), (13, 0, 0, (0, 1), 0), (13, 0, 1, (0,), 1), (13, 0, 1, (1,), 0), (13, 1, 0, (0, 1), 0),
    (13, 1, 1, (0,), 0), (14, 0, 0, (0,), 0), (14, 0, 1, (0, 1), 0), (14, 1, 1, (0, 1), 0), (15, 0, 0, (0, 1), 0),
    (15, 0, 1, (0, 1), 1), (15, 1, 0, (0, 1), 0),
]


def g_neon_float3():
    opc, b4, u, ops, pair = R.choice(NEON_F3)
    q = 0 if pair else R.randrange(2)
    d, n, m = nregs(q)
    return three(u, R.choice(ops) << 1, opc, b4, q, d, n, m), {}, "neon float 3-same"


def g_neon_modimm():
    cmode, op = R.randrange(16), R.randrange(2)
    if cmode == 15:
        op = 0
    q = R.randrange(2)
    d = nregs(q, 1)[0]
    imm = R.getrandbits(8)
    return neon(imm >> 7, 1 << 7 | (imm >> 4) & 7, d << 12 | cmode << 8 | q << 6 | op << 5 | 1 << 4 | imm & 15), {}, \
        "neon modified immediate"


def g_neon_shift():
    kind = R.randrange(10)
    if kind < 7:   # VSHR, VSRA, VRSHR, VRSRA, VSRI, VSHL, VSLI, VQSHLU, VQSHL, VCVT fixed point
        opc = R.choice([0, 1, 2, 3, 4, 5, 6, 7, 14, 15])
        u = 1 if opc in (4, 6) else R.randrange(2)
        L = 0 if opc >= 14 else R.randrange(2)
        imm6 = R.randrange(32, 64) if opc >= 14 else R.randrange(64) if L else R.randrange(8, 64)
        q = R.randrange(2)
        d, m = nregs(q, 2)
        return neon(u, 1 << 7 | imm6, d << 12 | opc << 8 | L << 7 | q << 6 | 1 << 4 | m), {}, "neon shift"
    imm6 = R.randrange(8, 64)
    if kind < 9:   # VSHRN, VRSHRN, VQSHRUN, VQRSHRUN, VQSHRN, VQRSHRN
        d, m = R.randrange(16), R.randrange(8) * 2
        return neon(R.randrange(2), 1 << 7 | imm6, d << 12 | R.choice([8, 9]) << 8 | R.randrange(2) << 6 | 1 << 4 | m), \
            {}, "neon shift narrow"
    d, m = R.randrange(8) * 2, R.randrange(16)   # VSHLL, VMOVL
    return neon(R.randrange(2), 1 << 7 | imm6, d << 12 | 10 << 8 | 1 << 4 | m), {}, "neon shift long"


def g_neon_3diff():
    opc = R.choice([0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 14, 9, 11, 13])
    size = 0 if opc == 14 else R.randrange(1, 3) if opc in (9, 11, 13) else R.randrange(3)
    u = 0 if opc in (14, 9, 11, 13) else R.randrange(2)
    if opc in (4, 6):
        d, n, m = R.randrange(16), R.randrange(8) * 2, R.randrange(8) * 2
    else:
        d, m = R.randrange(8) * 2, R.randrange(16)
        n = R.randrange(8) * 2 if opc in (1, 3) else R.randrange(16)
    return three(u, size, opc, 0, 0, d, n, m, 1), {}, "neon 3-different"


def g_neon_scalar():
    opc = R.choice([0, 4, 8, 1, 5, 9, 2, 6, 10, 3, 7, 11, 12, 13])
    size = 2 if opc in (1, 5, 9) else R.randrange(1, 3)
    long_ = opc in (2, 6, 10, 3, 7, 11)
    q = 0 if long_ else R.randrange(2)
    u = (0 if opc & 1 else R.randrange(2)) if long_ else q
    d = R.randrange(8) * 2 if long_ or q else R.randrange(16)
    n = R.randrange(8) * 2 if q else R.randrange(16)
    m = R.randrange(8) if size == 1 else R.randrange(16)
    idx = R.randrange(4) if size == 1 else R.randrange(2)
    mfield = (m | (idx & 1) << 3) if size == 1 else m
    M = idx >> 1 if size == 1 else idx
    return neon(u, 1 << 7 | size << 4 | n, d << 12 | opc << 8 | 1 << 6 | M << 5 | mfield), {}, "neon by scalar"


NEON_MISC = [  # (opa, opb>>1 or full opb, sizes, q allowed)
    (0, 0, (0, 1, 2), 1), (0, 1, (0, 1), 1), (0, 2, (0,), 1), (0, 4, (0, 1, 2), 1), (0, 5, (0, 1, 2), 1),
    (0, 12, (0, 1, 2), 1), (0, 13, (0, 1, 2), 1), (0, 8, (0, 1, 2), 1), (0, 9, (0, 1, 2), 1), (0, 10, (0,), 1),
    (0, 11, (0,), 1), (0, 14, (0, 1, 2), 1), (0, 15, (0, 1, 2), 1),
    (1, 0, (0, 1, 2), 1), (1, 1, (0, 1, 2), 1), (1, 2, (0, 1, 2), 1), (1, 3, (0, 1, 2), 1), (1, 4, (0, 1, 2), 1),
    (1, 6, (0, 1, 2), 1), (1, 7, (0, 1, 2), 1),
    (1, 8, (2,), 1), (1, 9, (2,), 1), (1, 10, (2,), 1), (1, 11, (2,), 1), (1, 12, (2,), 1), (1, 14, (2,), 1),
    (1, 15, (2,), 1),
    (2, 0, (0,), 1), (2, 1, (0, 1, 2), 1), (2, 2, (0, 1, 2), 2), (2, 3, (0, 1, 2), 2),
    (3, 12, (2,), 1), (3, 13, (2,), 1), (3, 14, (2,), 1), (3, 15, (2,), 1),
    (3, 8, (2,), 1), (3, 9, (2,), 1), (3, 10, (2,), 1), (3, 11, (2,), 1),
]


def g_neon_misc():
    kind = R.randrange(12)
    if kind == 0:   # VMOVN, VQMOVUN, VQMOVN
        d, m = R.randrange(16), R.randrange(8) * 2
        return neon(1, 1 << 7 | 3 << 4 | R.randrange(3) << 2 | 2, d << 12 | (8 | R.randrange(4)) << 6 | m), {}, \
            "neon narrow"
    if kind == 2:   # VCVT between half and single precision
        op = R.randrange(2)
        d, m = (R.randrange(8) * 2, R.randrange(16)) if op else (R.randrange(16), R.randrange(8) * 2)
        return neon(1, 1 << 7 | 3 << 4 | 1 << 2 | 2, d << 12 | (0x18 | op << 2) << 6 | m), {}, "neon vcvt half"
    if kind == 1:   # VSHLL by the element size
        d, m = R.randrange(8) * 2, R.randrange(16)
        return neon(1, 1 << 7 | 3 << 4 | R.randrange(3) << 2 | 2, d << 12 | 12 << 6 | m), {}, "neon vshll max"
    opa, op, sizes, qa = R.choice(NEON_MISC)
    size = R.choice(sizes)
    q = R.randrange(2)
    if qa == 2 and size == 2:
        q = 1
    d, m = nregs(q, 2)
    while opa == 2 and op and d == m:   # VTRN, VUZP, VZIP of a register with itself are unpredictable
        d, m = nregs(q, 2)
    return neon(1, 1 << 7 | 3 << 4 | size << 2 | opa, d << 12 | op << 7 | q << 6 | m), {}, "neon two-register misc"


def g_neon_perm():
    kind = R.randrange(3)
    if kind == 0:   # VEXT
        q = R.randrange(2)
        d, n, m = nregs(q)
        imm = R.randrange(16 if q else 8)
        return neon(0, 1 << 7 | 3 << 4 | n, d << 12 | imm << 8 | q << 6 | m), {}, "neon vext"
    if kind == 1:   # VTBL, VTBX
        ln = R.randrange(4)
        n = R.randrange(16 - ln)
        return neon(1, 1 << 7 | 3 << 4 | n, R.randrange(16) << 12 | 2 << 10 | ln << 8 | R.randrange(2) << 6 |
                    R.randrange(16)), {}, "neon vtbl"
    q = R.randrange(2)   # VDUP (scalar)
    d = nregs(q, 1)[0]
    es = R.randrange(3)
    imm4 = (1 << es) | (R.randrange(8 >> es) << (es + 1))
    return neon(1, 1 << 7 | 3 << 4 | imm4, d << 12 | 12 << 8 | q << 6 | R.randrange(16)), {}, "neon vdup"


def g_neon_vdup_core():
    q, be = R.randrange(2), R.randrange(3)
    d = nregs(q, 1)[0]
    return t32(0xee80 | (be >> 1) << 6 | q << 5 | d, R.randrange(13) << 12 | 0xb10 | (be & 1) << 5), {}, "neon vdup core"


GENS += [(g_neon_vdup_core, 1), (g_neon_int3, 4), (g_neon_float3, 4), (g_neon_modimm, 1), (g_neon_shift, 3), (g_neon_3diff, 3),
         (g_neon_scalar, 2), (g_neon_misc, 4), (g_neon_perm, 2)]

# ---------------------------------------------------------------- program


IN_SIZE = 15 * 4      # r0-r12, apsr, fpscr
FPIN_SIZE = 128       # d0-d15
OUT_SIZE = 128 + 8 + 13 * 4   # d0-d15, fpscr, apsr, r0-r12
CASE_SIZE = IN_SIZE + FPIN_SIZE + OUT_SIZE + SCRATCH
SCRATCH_OFF = IN_SIZE + FPIN_SIZE + OUT_SIZE
OUT_OFF = IN_SIZE + FPIN_SIZE


def build(ncases):
    code = []
    data = bytearray()
    cases = []
    for i in range(ncases):
        gen = pick_gen()
        body, ov, name = gen()
        base = DATA_BASE + len(data)
        scratch = base + SCRATCH_OFF
        vals = [rval() for _ in range(13)]
        for r_, v in ov.items():
            vals[r_] = scratch + v[1] if isinstance(v, tuple) else v
        apsr = R.getrandbits(5) << 27 | R.getrandbits(4) << 16
        fpscr = R.getrandbits(4) << 28 | (R.choice([0, 0, 0, 1, 2, 3]) << 22)
        data += struct.pack("<15I", *vals, apsr, fpscr)
        data += fp_input()
        data += bytes(OUT_SIZE)
        data += bytes(R.getrandbits(8) for _ in range(SCRATCH))
        out_end = base + SCRATCH_OFF
        code += mov32(11, out_end) + MOV_SP_R11 + mov32(10, base + IN_SIZE) + t32(0xec9a, 0x0b20)
        code += mov32(12, base) + ldr_imm12(0, 12, 56) + t32(0xeee1, 0x0a10) + ldr_imm12(0, 12, 52) + MSR_APSR_R0
        code += LDM_R12_ALL + body + PUSHW_R0_R12 + MRS_R0 + PUSH_R0 + t32(0xeef1, 0x0a10) + PUSH_R0
        code += t32(0xed2d, 0x0b20)
        cases.append((name, body, base))
    code += mov32(1, DATA_BASE) + mov32(2, len(data)) + [0x2001, 0x2704] + SVC0 + [0x2000, 0x2701] + SVC0
    return code, bytes(data), cases


def elf(code, data):
    code_bytes = struct.pack("<%dH" % len(code), *code)
    code_off = 0x100
    data_off = (code_off + len(code_bytes) + 0xfff) & ~0xfff
    eh = struct.pack("<16sHHIIIIIHHHHHH", b"\x7fELF\x01\x01\x01" + bytes(9), 2, 40, 1, (CODE_BASE + code_off) | 1, 52, 0,
                     0x05000000, 52, 32, 2, 0, 0, 0)
    ph1 = struct.pack("<8I", 1, 0, CODE_BASE, CODE_BASE, code_off + len(code_bytes), code_off + len(code_bytes), 7, 0x1000)
    ph2 = struct.pack("<8I", 1, data_off, DATA_BASE, DATA_BASE, len(data), len(data), 6, 0x1000)
    img = bytearray(eh + ph1 + ph2)
    img += bytes(code_off - len(img)) + code_bytes
    img += bytes(data_off - len(img)) + data
    return bytes(img)


VERBOSE = False


def compare(cases, ref, out):
    bad = 0
    if len(ref) != len(out):
        print("output sizes differ: %d vs %d" % (len(ref), len(out)))
        return 1
    for name, body, base in cases:
        o = base - DATA_BASE
        a = list(struct.unpack_from("<47I", ref, o + OUT_OFF))
        b = list(struct.unpack_from("<47I", out, o + OUT_OFF))
        for x in (a, b):
            x[32] &= 0xf0000000      # FPSCR: only NZCV (the cumulative exception bits aren't emulated)
            x[33] &= APSR_MASK
        sa = ref[o + SCRATCH_OFF:o + CASE_SIZE]
        sb = out[o + SCRATCH_OFF:o + CASE_SIZE]
        if a != b or sa != sb:
            bad += 1
            if bad <= 10:
                inp = struct.unpack_from("<15I", ref, o)
                fin = struct.unpack_from("<32I", ref, o + IN_SIZE)
                print("MISMATCH %s: %s" % (name, " ".join("%04x" % h for h in body)))
                print("  in   apsr=%08x fpscr=%08x %s" % (inp[13], inp[14], " ".join("%08x" % x for x in inp[:13])))
                print("  ref  apsr=%08x fpscr=%08x %s" % (a[33], a[32], " ".join("%08x" % x for x in a[34:])))
                print("  ours apsr=%08x fpscr=%08x %s" % (b[33], b[32], " ".join("%08x" % x for x in b[34:])))
                if VERBOSE:
                    print("  fp in  " + " ".join("%08x" % x for x in fin))
                for k in range(32):
                    if a[k] != b[k]:
                        print("  s%d: in %08x ref %08x ours %08x" % (k, fin[k], a[k], b[k]))
                if sa != sb:
                    print("  scratch differs")
    return bad


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--cases", type=int, default=2000)
    ap.add_argument("--seed", type=int, default=None)
    ap.add_argument("--runs", type=int, default=1)
    ap.add_argument("--armrun", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "armrun"))
    ap.add_argument("--ref", default="qemu-arm")
    ap.add_argument("--keep", default=None)
    ap.add_argument("--verbose", action="store_true", help="show every input register of a mismatch")
    ap.add_argument("--only", default=None, help="only the generators whose name contains this (e.g. neon)")
    args = ap.parse_args()
    global VERBOSE
    VERBOSE = args.verbose
    if args.only:
        GENS[:] = [(g, w) for g, w in GENS if args.only in g.__name__]
    seed = args.seed if args.seed is not None else random.randrange(1 << 30)
    total_bad = 0
    with tempfile.TemporaryDirectory() as tmp:
        for run in range(args.runs):
            R.seed(seed + run)
            code, data, cases = build(args.cases)
            path = os.path.join(args.keep or tmp, "difftest-%d.elf" % (seed + run))
            with open(path, "wb") as f:
                f.write(elf(code, data))
            os.chmod(path, 0o755)
            ref = subprocess.run([args.ref, "-cpu", "cortex-a15", path], capture_output=True)
            out = subprocess.run([args.armrun, path], capture_output=True)
            if ref.returncode or out.returncode:
                print("seed %d: reference exit %d, armrun exit %d %s" % (seed + run, ref.returncode, out.returncode,
                                                                    out.stderr.decode().strip()))
                if out.stderr:
                    total_bad += 1
                    continue
            bad = compare(cases, ref.stdout, out.stdout)
            print("seed %d: %d cases, %d mismatches" % (seed + run, len(cases), bad))
            total_bad += bad
    sys.exit(1 if total_bad else 0)


if __name__ == "__main__":
    main()
