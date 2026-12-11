/*
 * ARMv7-A user-mode CPU interpreter (Thumb-2)
 *
 * Copyright 2026 wine-pogue contributors
 *
 * This library is free software; you can redistribute it and/or modify it under the terms of the GNU Lesser
 * General Public License as published by the Free Software Foundation; either version 2.1 of the License, or (at
 * your option) any later version.
 */

#include <fenv.h>
#include <string.h>
#include "armcpu.h"

#ifdef ARMCPU_NO_LIBM
/* built into a Windows DLL that links no C library (Wine's WoW64 CPU DLL): the few math functions the
 * interpreter needs, on SSE2 (every x86-64 CPU), with FMA when the CPU has it */
#include <emmintrin.h>
#include <cpuid.h>

static double arm_sqrt( double x ) { return _mm_cvtsd_f64( _mm_sqrt_sd( _mm_set_sd( x ), _mm_set_sd( x ) ) ); }
static float arm_sqrtf( float x ) { return _mm_cvtss_f32( _mm_sqrt_ss( _mm_set_ss( x ) ) ); }
static double arm_copysign( double x, double y ) { return __builtin_copysign( x, y ); }
static double arm_nearbyint( double x )   /* in the current rounding mode */
{
    volatile double t = arm_copysign( 4503599627370496.0, x ), r;
    if (!(__builtin_fabs( x ) < 4503599627370496.0)) return x;
    r = x + t;
    r = r - t;
    return arm_copysign( r, x );
}
static double arm_trunc( double x )
{
    if (!(__builtin_fabs( x ) < 4503599627370496.0)) return x;
    return arm_copysign( (double)(long long)x, x );
}
static double arm_floor( double x ) { double t = arm_trunc( x ); return t > x ? t - 1.0 : t; }
static double arm_ceil( double x ) { double t = arm_trunc( x ); return t < x ? arm_copysign( t + 1.0, x ) : t; }
static double arm_ldexp( double x, int n )   /* x * 2^n, for the small n used here */
{
    while (n > 0) { int k = n > 60 ? 60 : n; x *= (double)(1ull << k); n -= k; }
    while (n < 0) { int k = -n > 60 ? 60 : -n; x /= (double)(1ull << k); n += k; }
    return x;
}
static int have_fma = -1;
static int cpu_has_fma(void)
{
    unsigned a, b, c, d;
    if (have_fma < 0) have_fma = __get_cpuid( 1, &a, &b, &c, &d ) && (c & (1u << 12)) && (c & (1u << 27));
    return have_fma;
}
__attribute__((target("fma"))) static double fma_hw( double x, double y, double z ) { return __builtin_fma( x, y, z ); }
__attribute__((target("fma"))) static float fmaf_hw( float x, float y, float z ) { return __builtin_fmaf( x, y, z ); }
static double arm_fma( double x, double y, double z )
{
    if (cpu_has_fma()) return fma_hw( x, y, z );
    return x * y + z;   /* old CPUs: rounded twice */
}
static float arm_fmaf( float x, float y, float z )
{
    if (cpu_has_fma()) return fmaf_hw( x, y, z );
    return (float)((double)x * y + z);   /* the product is exact in double */
}
static unsigned arm_popcount( unsigned x )
{
    x = x - ((x >> 1) & 0x55555555);
    x = (x & 0x33333333) + ((x >> 2) & 0x33333333);
    return (((x + (x >> 4)) & 0x0f0f0f0f) * 0x01010101) >> 24;
}
static void host_round( int mode )   /* 0 nearest, 1 up, 2 down, 3 toward zero: MXCSR.RC */
{
    static const unsigned rc[4] = { 0, 2, 1, 3 };
    _mm_setcsr( (_mm_getcsr() & ~0x6000u) | (rc[mode] << 13) );
}
#define __builtin_sqrt arm_sqrt
#define __builtin_sqrtf arm_sqrtf
#define __builtin_nearbyint arm_nearbyint
#define __builtin_trunc arm_trunc
#define __builtin_floor arm_floor
#define __builtin_ceil arm_ceil
#define __builtin_ldexp arm_ldexp
#define __builtin_fma arm_fma
#define __builtin_fmaf arm_fmaf
#define __builtin_popcount arm_popcount
#else
static void host_round( int mode )
{
    static const int modes[4] = { FE_TONEAREST, FE_UPWARD, FE_DOWNWARD, FE_TOWARDZERO };
    fesetround( modes[mode] );
}
#endif

/* guest memory is host memory */
static inline uint32_t rd8( uint32_t a ) { return *(volatile uint8_t *)(uintptr_t)a; }
static inline uint32_t rd16( uint32_t a ) { uint16_t v; memcpy( &v, (void *)(uintptr_t)a, 2 ); return v; }
static inline uint32_t rd32( uint32_t a ) { uint32_t v; memcpy( &v, (void *)(uintptr_t)a, 4 ); return v; }
static inline void wr8( uint32_t a, uint32_t v ) { *(volatile uint8_t *)(uintptr_t)a = v; }
static inline void wr16( uint32_t a, uint32_t v ) { uint16_t x = v; memcpy( (void *)(uintptr_t)a, &x, 2 ); }
static inline void wr32( uint32_t a, uint32_t v ) { memcpy( (void *)(uintptr_t)a, &v, 4 ); }

static inline uint32_t ror32( uint32_t x, unsigned n ) { n &= 31; return n ? (x >> n) | (x << (32 - n)) : x; }
static inline int32_t sext( uint32_t x, unsigned bits ) { return (int32_t)(x << (32 - bits)) >> (32 - bits); }

enum { SH_LSL, SH_LSR, SH_ASR, SH_ROR, SH_RRX };

struct exec
{
    struct arm_cpu *cpu;
    uint32_t pc;     /* address of the current instruction */
    uint32_t next;   /* address of the next one */
    int in_it;       /* inside an IT block */
    int last_in_it;  /* last instruction of an IT block, or outside one */
};

static inline uint32_t R( struct exec *e, unsigned n )
{
    return n == 15 ? e->pc + 4 : e->cpu->r[n];
}

/* ALUWritePC / BranchWritePC: stays in Thumb */
static inline void branch( struct exec *e, uint32_t target )
{
    e->next = target & ~1u;
}

/* BXWritePC / LoadWritePC */
static inline void bx( struct exec *e, uint32_t target )
{
    if (target & 1) e->next = target & ~1u;
    else
    {
        e->cpu->stop = ARM_STOP_ARMMODE;
        e->next = target;
    }
}

static inline void W( struct exec *e, unsigned n, uint32_t v )
{
    if (n == 15) branch( e, v );
    else e->cpu->r[n] = v;
}

static uint32_t add_c( uint32_t x, uint32_t y, uint32_t cin, uint32_t *c, uint32_t *v )
{
    uint64_t u = (uint64_t)x + y + cin;
    int64_t s = (int64_t)(int32_t)x + (int32_t)y + cin;
    uint32_t r = (uint32_t)u;
    *c = (uint32_t)(u >> 32);
    *v = (int64_t)(int32_t)r != s;
    return r;
}

static uint32_t shift_c( uint32_t x, unsigned type, unsigned amount, uint32_t cin, uint32_t *cout )
{
    *cout = cin;
    if (type == SH_RRX)
    {
        *cout = x & 1;
        return (cin << 31) | (x >> 1);
    }
    if (!amount) return x;
    switch (type)
    {
    case SH_LSL:
        if (amount > 32) { *cout = 0; return 0; }
        *cout = (x >> (32 - amount)) & 1;
        return amount == 32 ? 0 : x << amount;
    case SH_LSR:
        if (amount > 32) { *cout = 0; return 0; }
        *cout = (x >> (amount - 1)) & 1;
        return amount == 32 ? 0 : x >> amount;
    case SH_ASR:
        if (amount >= 32) { *cout = x >> 31; return (uint32_t)((int32_t)x >> 31); }
        *cout = (x >> (amount - 1)) & 1;
        return (uint32_t)((int32_t)x >> amount);
    default: /* ROR */
    {
        uint32_t r = ror32( x, amount );
        *cout = r >> 31;
        return r;
    }
    }
}

/* DecodeImmShift */
static void decode_imm_shift( unsigned type, unsigned imm5, unsigned *t, unsigned *amount )
{
    *t = type;
    *amount = imm5;
    switch (type)
    {
    case SH_LSR: case SH_ASR: if (!imm5) *amount = 32; break;
    case SH_ROR: if (!imm5) { *t = SH_RRX; *amount = 1; } break;
    }
}

static uint32_t thumb_expand_imm_c( unsigned imm12, uint32_t cin, uint32_t *cout )
{
    uint32_t b = imm12 & 0xff;
    *cout = cin;
    if (!(imm12 & 0xc00))
    {
        switch ((imm12 >> 8) & 3)
        {
        case 0: return b;
        case 1: return b | (b << 16);
        case 2: return (b << 8) | (b << 24);
        default: return b | (b << 8) | (b << 16) | (b << 24);
        }
    }
    else
    {
        uint32_t r = ror32( 0x80 | (imm12 & 0x7f), imm12 >> 7 );
        *cout = r >> 31;
        return r;
    }
}

static int cond_pass( const struct arm_cpu *c, unsigned cond )
{
    int r;
    switch (cond >> 1)
    {
    case 0: r = c->z; break;
    case 1: r = c->c; break;
    case 2: r = c->n; break;
    case 3: r = c->v; break;
    case 4: r = c->c && !c->z; break;
    case 5: r = c->n == c->v; break;
    case 6: r = c->n == c->v && !c->z; break;
    default: return 1;
    }
    return (cond & 1) ? !r : r;
}

uint32_t arm_get_apsr( const struct arm_cpu *c )
{
    return (c->n << 31) | (c->z << 30) | (c->c << 29) | (c->v << 28) | (c->q << 27) | (c->ge << 16);
}

void arm_set_apsr( struct arm_cpu *c, uint32_t v, uint32_t mask )
{
    if (mask & 0xf8000000)
    {
        c->n = v >> 31; c->z = (v >> 30) & 1; c->c = (v >> 29) & 1; c->v = (v >> 28) & 1; c->q = (v >> 27) & 1;
    }
    if (mask & 0x000f0000) c->ge = (v >> 16) & 0xf;
}

static inline void set_nz( struct arm_cpu *c, uint32_t r )
{
    c->n = r >> 31;
    c->z = !r;
}

/* Thumb-2 data processing opcodes (also used by the 16-bit forms) */
enum { DP_AND = 0, DP_BIC = 1, DP_ORR = 2, DP_ORN = 3, DP_EOR = 4, DP_ADD = 8, DP_ADC = 10, DP_SBC = 11,
       DP_SUB = 13, DP_RSB = 14, DP_MOV = 16, DP_MVN = 17 };

static int dp( struct exec *e, unsigned op, int s, int write, unsigned rd, uint32_t a, uint32_t b, uint32_t carry )
{
    struct arm_cpu *c = e->cpu;
    uint32_t res, cf = carry, vf = c->v;

    switch (op)
    {
    case DP_AND: res = a & b; break;
    case DP_BIC: res = a & ~b; break;
    case DP_ORR: res = a | b; break;
    case DP_ORN: res = a | ~b; break;
    case DP_EOR: res = a ^ b; break;
    case DP_MOV: res = b; break;
    case DP_MVN: res = ~b; break;
    case DP_ADD: res = add_c( a, b, 0, &cf, &vf ); break;
    case DP_ADC: res = add_c( a, b, c->c, &cf, &vf ); break;
    case DP_SBC: res = add_c( a, ~b, c->c, &cf, &vf ); break;
    case DP_SUB: res = add_c( a, ~b, 1, &cf, &vf ); break;
    case DP_RSB: res = add_c( ~a, b, 1, &cf, &vf ); break;
    default: return 0;
    }
    if (write) W( e, rd, res );
    if (s)
    {
        set_nz( c, res );
        c->c = cf;
        c->v = vf;
    }
    return 1;
}

static void load_multiple( struct exec *e, uint32_t addr, unsigned list )
{
    unsigned i;
    for (i = 0; i < 15; i++)
        if (list & (1u << i)) { e->cpu->r[i] = rd32( addr ); addr += 4; }
    if (list & 0x8000) bx( e, rd32( addr ) );
}

static void store_multiple( struct exec *e, uint32_t addr, unsigned list )
{
    unsigned i;
    for (i = 0; i < 16; i++)
        if (list & (1u << i)) { wr32( addr, R( e, i ) ); addr += 4; }
}

static inline unsigned popcount( unsigned x ) { return __builtin_popcount( x ); }

static int udf( struct exec *e, uint32_t insn )
{
    e->cpu->stop = ARM_STOP_UDF;
    e->cpu->stop_info = insn;
    e->next = e->pc;
    return 0;
}

/* ------------------------------------------------------------------ 16-bit Thumb */

static int exec16( struct exec *e, unsigned h )
{
    struct arm_cpu *c = e->cpu;
    int sf = !e->in_it;  /* the flag-setting 16-bit forms don't set flags inside an IT block */
    uint32_t carry, a, b;
    unsigned rd = h & 7, rn = (h >> 3) & 7, rm = (h >> 6) & 7, t, amt;

    switch (h >> 12)
    {
    case 0x0: case 0x1:
        if ((h >> 11) == 3)  /* add/sub register / imm3 */
        {
            b = (h & 0x400) ? rm : c->r[rm];
            dp( e, (h & 0x200) ? DP_SUB : DP_ADD, sf, 1, rd, c->r[rn], b, c->c );
            return 1;
        }
        /* LSL/LSR/ASR #imm (LSL #0 = MOVS) */
        decode_imm_shift( h >> 11, (h >> 6) & 31, &t, &amt );
        b = shift_c( c->r[rn], t, amt, c->c, &carry );
        dp( e, DP_MOV, sf, 1, rd, 0, b, carry );
        return 1;
    case 0x2: case 0x3:
    {
        static const unsigned ops[4] = { DP_MOV, DP_SUB, DP_ADD, DP_SUB };
        unsigned op = (h >> 11) & 3, rdn = (h >> 8) & 7;
        dp( e, ops[op], op == 1 ? 1 : sf, op != 1, rdn, c->r[rdn], h & 0xff, c->c );
        return 1;
    }
    case 0x4:
        if ((h >> 10) == 0x10)  /* data processing */
        {
            unsigned op = (h >> 6) & 15;
            a = c->r[rd];
            b = c->r[rn];
            switch (op)
            {
            case 0: return dp( e, DP_AND, sf, 1, rd, a, b, c->c );
            case 1: return dp( e, DP_EOR, sf, 1, rd, a, b, c->c );
            case 2: case 3: case 4: case 7:
            {
                static const unsigned types[8] = { 0, 0, SH_LSL, SH_LSR, SH_ASR, 0, 0, SH_ROR };
                uint32_t r = shift_c( a, types[op], b & 0xff, c->c, &carry );
                return dp( e, DP_MOV, sf, 1, rd, 0, r, carry );
            }
            case 5: return dp( e, DP_ADC, sf, 1, rd, a, b, c->c );
            case 6: return dp( e, DP_SBC, sf, 1, rd, a, b, c->c );
            case 8: return dp( e, DP_AND, 1, 0, rd, a, b, c->c );
            case 9: return dp( e, DP_RSB, sf, 1, rd, b, 0, c->c );
            case 10: return dp( e, DP_SUB, 1, 0, rd, a, b, c->c );
            case 11: return dp( e, DP_ADD, 1, 0, rd, a, b, c->c );
            case 12: return dp( e, DP_ORR, sf, 1, rd, a, b, c->c );
            case 13:
                c->r[rd] = a * b;
                if (sf) set_nz( c, c->r[rd] );
                return 1;
            case 14: return dp( e, DP_BIC, sf, 1, rd, a, b, c->c );
            default: return dp( e, DP_MVN, sf, 1, rd, a, b, c->c );
            }
        }
        if ((h >> 10) == 0x11)  /* special data processing, BX, BLX */
        {
            unsigned rdn = (h & 7) | ((h >> 4) & 8), rmh = (h >> 3) & 15;
            switch ((h >> 8) & 3)
            {
            case 0: W( e, rdn, R( e, rdn ) + R( e, rmh ) ); return 1;
            case 1: return dp( e, DP_SUB, 1, 0, rdn, R( e, rdn ), R( e, rmh ), c->c );
            case 2: W( e, rdn, R( e, rmh ) ); return 1;
            default:
                if (h & 0x80) { a = R( e, rmh ); c->r[14] = e->next | 1; bx( e, a ); }
                else bx( e, R( e, rmh ) );
                return 1;
            }
        }
        /* LDR literal */
        c->r[(h >> 8) & 7] = rd32( ((e->pc + 4) & ~3u) + (h & 0xff) * 4 );
        return 1;
    case 0x5:  /* load/store register offset */
        a = c->r[rn] + c->r[rm];
        switch ((h >> 9) & 7)
        {
        case 0: wr32( a, c->r[rd] ); break;
        case 1: wr16( a, c->r[rd] ); break;
        case 2: wr8( a, c->r[rd] ); break;
        case 3: c->r[rd] = sext( rd8( a ), 8 ); break;
        case 4: c->r[rd] = rd32( a ); break;
        case 5: c->r[rd] = rd16( a ); break;
        case 6: c->r[rd] = rd8( a ); break;
        default: c->r[rd] = sext( rd16( a ), 16 ); break;
        }
        return 1;
    case 0x6: case 0x7:
    {
        unsigned imm = (h >> 6) & 31;
        if (h & 0x1000)  /* byte */
        {
            if (h & 0x800) c->r[rd] = rd8( c->r[rn] + imm );
            else wr8( c->r[rn] + imm, c->r[rd] );
        }
        else
        {
            if (h & 0x800) c->r[rd] = rd32( c->r[rn] + imm * 4 );
            else wr32( c->r[rn] + imm * 4, c->r[rd] );
        }
        return 1;
    }
    case 0x8:
        a = c->r[rn] + ((h >> 6) & 31) * 2;
        if (h & 0x800) c->r[rd] = rd16( a );
        else wr16( a, c->r[rd] );
        return 1;
    case 0x9:
        a = c->r[13] + (h & 0xff) * 4;
        if (h & 0x800) c->r[(h >> 8) & 7] = rd32( a );
        else wr32( a, c->r[(h >> 8) & 7] );
        return 1;
    case 0xa:
        if (h & 0x800) c->r[(h >> 8) & 7] = c->r[13] + (h & 0xff) * 4;
        else c->r[(h >> 8) & 7] = ((e->pc + 4) & ~3u) + (h & 0xff) * 4;
        return 1;
    case 0xb:  /* miscellaneous */
        if ((h & 0xff00) == 0xb000)
        {
            if (h & 0x80) c->r[13] -= (h & 0x7f) * 4;
            else c->r[13] += (h & 0x7f) * 4;
            return 1;
        }
        if ((h & 0xf500) == 0xb100)  /* CBZ, CBNZ */
        {
            unsigned imm = ((h >> 2) & 0x3e) | ((h >> 3) & 0x40);
            if (e->in_it) return udf( e, h );
            if ((c->r[rd] != 0) == !!(h & 0x800)) branch( e, e->pc + 4 + imm );
            return 1;
        }
        if ((h & 0xff00) == 0xb200)  /* SXTH, SXTB, UXTH, UXTB */
        {
            b = c->r[rn];
            switch ((h >> 6) & 3)
            {
            case 0: c->r[rd] = sext( b, 16 ); break;
            case 1: c->r[rd] = sext( b, 8 ); break;
            case 2: c->r[rd] = b & 0xffff; break;
            default: c->r[rd] = b & 0xff; break;
            }
            return 1;
        }
        if ((h & 0xfe00) == 0xb400)  /* PUSH */
        {
            unsigned list = (h & 0xff) | ((h & 0x100) << 6);
            if (!list) return udf( e, h );
            a = c->r[13] - 4 * popcount( list );
            store_multiple( e, a, list );
            c->r[13] = a;
            return 1;
        }
        if ((h & 0xfe00) == 0xbc00)  /* POP */
        {
            unsigned list = (h & 0xff) | ((h & 0x100) << 7);
            if (!list) return udf( e, h );
            a = c->r[13];
            c->r[13] = a + 4 * popcount( list );
            load_multiple( e, a, list );
            return 1;
        }
        if ((h & 0xff00) == 0xba00)
        {
            b = c->r[rn];
            switch ((h >> 6) & 3)
            {
            case 0: c->r[rd] = __builtin_bswap32( b ); return 1;
            case 1: c->r[rd] = ((b & 0x00ff00ff) << 8) | ((b >> 8) & 0x00ff00ff); return 1;
            case 3: c->r[rd] = sext( ((b & 0xff) << 8) | ((b >> 8) & 0xff), 16 ); return 1;
            }
            return udf( e, h );
        }
        if ((h & 0xff00) == 0xbe00)
        {
            c->stop = ARM_STOP_BKPT;
            c->stop_info = h & 0xff;
            e->next = e->pc;
            return 0;
        }
        if ((h & 0xff00) == 0xbf00)
        {
            if (h & 0xf)  /* IT */
            {
                if (e->in_it || ((h >> 4) & 15) == 15 || (((h >> 4) & 15) == 14 && popcount( h & 0xf ) != 1))
                    return udf( e, h );
                c->it = h & 0xff;
                return 2;
            }
            return 1;  /* NOP, YIELD, WFE, WFI, SEV */
        }
        return udf( e, h );
    case 0xc:
    {
        unsigned list = h & 0xff, base = (h >> 8) & 7;
        if (!list) return udf( e, h );
        a = c->r[base];
        if (h & 0x800)
        {
            if (!(list & (1u << base))) c->r[base] = a + 4 * popcount( list );
            load_multiple( e, a, list );
        }
        else
        {
            store_multiple( e, a, list );
            c->r[base] = a + 4 * popcount( list );
        }
        return 1;
    }
    case 0xd:
    {
        unsigned cond = (h >> 8) & 15;
        if (cond == 15)
        {
            c->stop = ARM_STOP_SVC;
            c->stop_info = h & 0xff;
            return 0;
        }
        if (cond == 14) return udf( e, h );
        if (e->in_it) return udf( e, h );
        if (cond_pass( c, cond )) branch( e, e->pc + 4 + sext( h & 0xff, 8 ) * 2 );
        return 1;
    }
    case 0xe:
        if (e->in_it && !e->last_in_it) return udf( e, h );
        branch( e, e->pc + 4 + sext( h & 0x7ff, 11 ) * 2 );
        return 1;
    }
    return udf( e, h );
}

/* ------------------------------------------------------------------ 32-bit Thumb-2 */

static int ldst_single( struct exec *e, unsigned h1, unsigned h2 )
{
    struct arm_cpu *c = e->cpu;
    unsigned rn = h1 & 15, rt = h2 >> 12, size = (h1 >> 5) & 3, load = (h1 >> 4) & 1, sgn = (h1 >> 8) & 1;
    uint32_t addr, offaddr, base;
    int wback = 0;

    if (size == 3) return udf( e, (h1 << 16) | h2 );
    if (sgn && !load) return udf( e, (h1 << 16) | h2 );
    if (rn == 15)
    {
        if (!load) return udf( e, (h1 << 16) | h2 );
        base = (e->pc + 4) & ~3u;
        addr = (h1 & 0x80) ? base + (h2 & 0xfff) : base - (h2 & 0xfff);
    }
    else if (h1 & 0x80) addr = c->r[rn] + (h2 & 0xfff);
    else if (h2 & 0x800)
    {
        unsigned p = (h2 >> 10) & 1, u = (h2 >> 9) & 1, w = (h2 >> 8) & 1, imm = h2 & 0xff;
        if (!p && !w) return udf( e, (h1 << 16) | h2 );
        offaddr = u ? c->r[rn] + imm : c->r[rn] - imm;
        addr = p ? offaddr : c->r[rn];
        if (w) { wback = 1; base = offaddr; }
    }
    else if (!(h2 & 0x7c0)) addr = c->r[rn] + (c->r[h2 & 15] << ((h2 >> 4) & 3));
    else return udf( e, (h1 << 16) | h2 );

    if (load && rt == 15 && size != 2) return 1;  /* PLD, PLI */
    if (load)
    {
        uint32_t v;
        switch (size)
        {
        case 0: v = sgn ? (uint32_t)sext( rd8( addr ), 8 ) : rd8( addr ); break;
        case 1: v = sgn ? (uint32_t)sext( rd16( addr ), 16 ) : rd16( addr ); break;
        default: v = rd32( addr ); break;
        }
        if (wback) c->r[rn] = base;
        if (rt == 15) bx( e, v );
        else c->r[rt] = v;
    }
    else
    {
        uint32_t v = R( e, rt );
        switch (size)
        {
        case 0: wr8( addr, v ); break;
        case 1: wr16( addr, v ); break;
        default: wr32( addr, v ); break;
        }
        if (wback) c->r[rn] = base;
    }
    return 1;
}

static int dp_reg( struct exec *e, unsigned h1, unsigned h2 )  /* 1111 1010 */
{
    struct arm_cpu *c = e->cpu;
    unsigned op1 = (h1 >> 4) & 15, op2 = (h2 >> 4) & 15, rn = h1 & 15, rd = (h2 >> 8) & 15, rm = h2 & 15;
    uint32_t carry, r, b;

    if ((h2 & 0xf000) != 0xf000) return udf( e, (h1 << 16) | h2 );
    if (op1 < 8 && !op2)  /* LSL, LSR, ASR, ROR (register) */
    {
        r = shift_c( c->r[rn], op1 >> 1, c->r[rm] & 0xff, c->c, &carry );
        c->r[rd] = r;
        if (op1 & 1) { set_nz( c, r ); c->c = carry; }
        return 1;
    }
    if (op1 < 8 && (op2 & 8))  /* extend and add */
    {
        b = ror32( c->r[rm], ((h2 >> 4) & 3) * 8 );
        switch (op1)
        {
        case 0: r = sext( b, 16 ); break;
        case 1: r = b & 0xffff; break;
        case 2: r = (uint32_t)(uint16_t)sext( b & 0xff, 8 ) | ((uint32_t)sext( (b >> 16) & 0xff, 8 ) << 16); break;
        case 3: r = b & 0x00ff00ff; break;
        case 4: r = sext( b, 8 ); break;
        case 5: r = b & 0xff; break;
        default: return udf( e, (h1 << 16) | h2 );
        }
        if (rn != 15)
        {
            if (op1 == 2 || op1 == 3)
                r = ((c->r[rn] + r) & 0xffff) | (((c->r[rn] >> 16) + (r >> 16)) << 16);
            else r += c->r[rn];
        }
        c->r[rd] = r;
        return 1;
    }
    if ((op1 & 0xc) == 8 && (op2 & 0xc) == 8)  /* miscellaneous */
    {
        b = c->r[rm];
        switch (((op1 & 3) << 2) | (op2 & 3))
        {
        case 4: r = __builtin_bswap32( b ); break;
        case 5: r = ((b & 0x00ff00ff) << 8) | ((b >> 8) & 0x00ff00ff); break;
        case 6:
        {
            unsigned i;
            for (r = i = 0; i < 32; i++) if (b & (1u << i)) r |= 1u << (31 - i);
            break;
        }
        case 7: r = sext( ((b & 0xff) << 8) | ((b >> 8) & 0xff), 16 ); break;
        case 8:  /* SEL */
        {
            unsigned i;
            for (r = i = 0; i < 4; i++)
                r |= (((c->ge >> i) & 1) ? c->r[rn] : b) & (0xffu << (i * 8));
            break;
        }
        case 12: r = b ? __builtin_clz( b ) : 32; break;
        default: return udf( e, (h1 << 16) | h2 );
        }
        c->r[rd] = r;
        return 1;
    }
    return udf( e, (h1 << 16) | h2 );
}

static int multiply( struct exec *e, unsigned h1, unsigned h2 )  /* 1111 1011 0 */
{
    struct arm_cpu *c = e->cpu;
    unsigned op1 = (h1 >> 4) & 7, op2 = (h2 >> 4) & 3, rn = h1 & 15, ra = h2 >> 12, rd = (h2 >> 8) & 15, rm = h2 & 15;
    uint32_t a = c->r[rn], b = c->r[rm];

    if (op1 == 0 && op2 == 0) { c->r[rd] = a * b + (ra == 15 ? 0 : c->r[ra]); return 1; }
    if (op1 == 0 && op2 == 1) { c->r[rd] = c->r[ra] - a * b; return 1; }
    if (op1 == 1)  /* SMLA<x><y>, SMUL<x><y> */
    {
        int32_t x = (h2 & 0x20) ? (int32_t)a >> 16 : (int16_t)a, y = (h2 & 0x10) ? (int32_t)b >> 16 : (int16_t)b;
        int64_t p = (int64_t)x * y;
        if (ra != 15)
        {
            p += (int32_t)c->r[ra];
            if (p != (int32_t)p) c->q = 1;
        }
        c->r[rd] = (uint32_t)p;
        return 1;
    }
    if (op1 == 5 && op2 < 2)  /* SMMLA, SMMUL */
    {
        int64_t p = (int64_t)(int32_t)a * (int32_t)b;
        if (ra != 15) p += (int64_t)c->r[ra] << 32;
        if (op2) p += 0x80000000;
        c->r[rd] = (uint32_t)((uint64_t)p >> 32);
        return 1;
    }
    return udf( e, (h1 << 16) | h2 );
}

static int long_multiply( struct exec *e, unsigned h1, unsigned h2 )  /* 1111 1011 1 */
{
    struct arm_cpu *c = e->cpu;
    unsigned op1 = (h1 >> 4) & 7, op2 = (h2 >> 4) & 15, rn = h1 & 15, lo = h2 >> 12, hi = (h2 >> 8) & 15, rm = h2 & 15;
    uint32_t a = c->r[rn], b = c->r[rm];
    uint64_t r;

    switch ((op1 << 4) | op2)
    {
    case 0x00: r = (uint64_t)((int64_t)(int32_t)a * (int32_t)b); break;
    case 0x1f:
        if ((h2 & 0xf000) != 0xf000) return udf( e, (h1 << 16) | h2 );
        c->r[hi] = !b ? 0 : (a == 0x80000000 && b == 0xffffffff) ? a : (uint32_t)((int32_t)a / (int32_t)b);
        return 1;
    case 0x20: r = (uint64_t)a * b; break;
    case 0x3f:
        if ((h2 & 0xf000) != 0xf000) return udf( e, (h1 << 16) | h2 );
        c->r[hi] = b ? a / b : 0;
        return 1;
    case 0x40: r = (uint64_t)((int64_t)(int32_t)a * (int32_t)b) + (((uint64_t)c->r[hi] << 32) | c->r[lo]); break;
    case 0x60: r = (uint64_t)a * b + (((uint64_t)c->r[hi] << 32) | c->r[lo]); break;
    case 0x66: r = (uint64_t)a * b + c->r[hi] + c->r[lo]; break;
    default: return udf( e, (h1 << 16) | h2 );
    }
    c->r[lo] = (uint32_t)r;
    c->r[hi] = (uint32_t)(r >> 32);
    return 1;
}

static uint32_t saturate( struct arm_cpu *c, int64_t v, unsigned bits, int is_signed )
{
    int64_t lo, hi;
    if (is_signed) { hi = (1ll << (bits - 1)) - 1; lo = -(1ll << (bits - 1)); }
    else { hi = (1ll << bits) - 1; lo = 0; }
    if (v > hi) { c->q = 1; return (uint32_t)hi; }
    if (v < lo) { c->q = 1; return (uint32_t)lo; }
    return (uint32_t)v;
}

static int plain_imm( struct exec *e, unsigned h1, unsigned h2 )  /* 1111 0x1 */
{
    struct arm_cpu *c = e->cpu;
    unsigned op = (h1 >> 4) & 31, rn = h1 & 15, rd = (h2 >> 8) & 15;
    unsigned imm12 = ((h1 >> 10) & 1) << 11 | ((h2 >> 12) & 7) << 8 | (h2 & 0xff);
    unsigned lsb = ((h2 >> 12) & 7) << 2 | ((h2 >> 6) & 3), w = h2 & 31;
    uint32_t a = R( e, rn );

    switch (op)
    {
    case 0x00: c->r[rd] = (rn == 15 ? (e->pc + 4) & ~3u : a) + imm12; return 1;
    case 0x0a: c->r[rd] = (rn == 15 ? (e->pc + 4) & ~3u : a) - imm12; return 1;
    case 0x04: c->r[rd] = (h1 & 15) << 12 | imm12; return 1;
    case 0x0c: c->r[rd] = (c->r[rd] & 0xffff) | ((h1 & 15) << 12 | imm12) << 16; return 1;
    case 0x10: case 0x12: case 0x18: case 0x1a:  /* SSAT, USAT (SSAT16/USAT16 when the shift field is 0) */
    {
        int is_signed = op < 0x18;
        unsigned sh = (h1 >> 5) & 1, amt = lsb;
        int32_t v;
        if (sh && !amt)  /* SSAT16, USAT16 */
        {
            unsigned bits = (h2 & 15) + is_signed;
            c->r[rd] = (saturate( c, (int16_t)a, bits, is_signed ) & 0xffff)
                     | (saturate( c, (int32_t)a >> 16, bits, is_signed ) << 16);
            return 1;
        }
        v = sh ? (int32_t)a >> amt : (int32_t)(a << amt);
        c->r[rd] = saturate( c, v, w + is_signed, is_signed );
        return 1;
    }
    case 0x14:  /* SBFX */
        if (lsb + w > 31) return udf( e, (h1 << 16) | h2 );
        c->r[rd] = sext( a >> lsb, w + 1 );
        return 1;
    case 0x1c:  /* UBFX */
        if (lsb + w > 31) return udf( e, (h1 << 16) | h2 );
        c->r[rd] = (a >> lsb) & (w == 31 ? 0xffffffffu : (2u << w) - 1);
        return 1;
    case 0x16:  /* BFI, BFC */
    {
        uint32_t mask;
        if (w < lsb) return udf( e, (h1 << 16) | h2 );
        mask = (w - lsb == 31 ? 0xffffffffu : (2u << (w - lsb)) - 1) << lsb;
        c->r[rd] = (c->r[rd] & ~mask) | ((rn == 15 ? 0 : a << lsb) & mask);
        return 1;
    }
    }
    return udf( e, (h1 << 16) | h2 );
}

static int branch_misc( struct exec *e, unsigned h1, unsigned h2 )  /* 1111 0, h2 bit 15 */
{
    struct arm_cpu *c = e->cpu;
    unsigned op = (h1 >> 4) & 0x7f, s = (h1 >> 10) & 1, j1 = (h2 >> 13) & 1, j2 = (h2 >> 11) & 1;

    if (h2 & 0x1000)  /* B.W (T4), BL */
    {
        uint32_t imm = (s << 24) | ((!(j1 ^ s)) << 23) | ((!(j2 ^ s)) << 22) | ((h1 & 0x3ff) << 12) | ((h2 & 0x7ff) << 1);
        uint32_t target = e->pc + 4 + sext( imm, 25 );
        if (e->in_it && !e->last_in_it) return udf( e, (h1 << 16) | h2 );
        if (h2 & 0x4000) c->r[14] = e->next | 1;
        branch( e, target );
        return 1;
    }
    if (h2 & 0x4000)  /* BLX imm: to ARM code */
    {
        uint32_t imm = (s << 24) | ((!(j1 ^ s)) << 23) | ((!(j2 ^ s)) << 22) | ((h1 & 0x3ff) << 12) | ((h2 & 0x7fe) << 1);
        c->r[14] = e->next | 1;
        bx( e, ((e->pc + 4) & ~3u) + sext( imm, 25 ) );
        return 1;
    }
    if ((op & 0x38) != 0x38)  /* B<cond>.W (T3) */
    {
        uint32_t imm = (s << 20) | (j2 << 19) | (j1 << 18) | ((h1 & 0x3f) << 12) | ((h2 & 0x7ff) << 1);
        if (e->in_it) return udf( e, (h1 << 16) | h2 );
        if (cond_pass( c, (h1 >> 6) & 15 )) branch( e, e->pc + 4 + sext( imm, 21 ) );
        return 1;
    }
    switch (op)
    {
    case 0x38: case 0x39:  /* MSR APSR */
    {
        uint32_t mask = 0;
        if (h2 & 0x800) mask |= 0xf8000000;
        if (h2 & 0x400) mask |= 0x000f0000;
        if ((h2 & 0x300) || !mask || (h1 & 0x10)) return udf( e, (h1 << 16) | h2 );
        arm_set_apsr( c, c->r[h1 & 15], mask );
        return 1;
    }
    case 0x3a:  /* hints */
        if ((h2 & 0x7ff) <= 4 || (h2 & 0xf0) == 0xf0) return 1;
        return udf( e, (h1 << 16) | h2 );
    case 0x3b:  /* CLREX, DSB, DMB, ISB */
        switch ((h2 >> 4) & 15)
        {
        case 2: c->excl_valid = 0; return 1;
        case 4: case 5: case 6: __atomic_thread_fence( __ATOMIC_SEQ_CST ); return 1;
        }
        return udf( e, (h1 << 16) | h2 );
    case 0x3e: case 0x3f:  /* MRS APSR */
        if (h1 & 0x10) return udf( e, (h1 << 16) | h2 );
        c->r[(h2 >> 8) & 15] = arm_get_apsr( c );
        return 1;
    case 0x7f:
        if ((h2 & 0xf000) == 0xa000) return udf( e, (h1 << 16) | h2 );  /* UDF.W */
        break;
    }
    return udf( e, (h1 << 16) | h2 );
}

static int ldst_dual_excl( struct exec *e, unsigned h1, unsigned h2 )  /* 1110 100x x1 */
{
    struct arm_cpu *c = e->cpu;
    unsigned rn = h1 & 15, rt = h2 >> 12, rt2 = (h2 >> 8) & 15, load = (h1 >> 4) & 1;
    unsigned op1 = (h1 >> 7) & 3, wbit = (h1 >> 5) & 1;

    if (op1 == 0 && !wbit)  /* STREX, LDREX */
    {
        uint32_t addr = c->r[rn] + (h2 & 0xff) * 4;
        if (load)
        {
            c->excl_addr = addr;
            c->excl_value = c->r[rt] = __atomic_load_n( (uint32_t *)(uintptr_t)addr, __ATOMIC_SEQ_CST );
            c->excl_valid = 4;
        }
        else
        {
            uint32_t expect = c->excl_value;
            int ok = c->excl_valid == 4 && c->excl_addr == addr &&
                     __atomic_compare_exchange_n( (uint32_t *)(uintptr_t)addr, &expect, c->r[rt], 0,
                                                  __ATOMIC_SEQ_CST, __ATOMIC_SEQ_CST );
            c->r[rt2] = !ok;
            c->excl_valid = 0;
        }
        return 1;
    }
    if (op1 == 1 && !wbit)  /* STREXB/H/D, TBB/TBH, LDREXB/H/D */
    {
        unsigned op3 = (h2 >> 4) & 15, rd = h2 & 15;
        uint32_t addr = R( e, rn );
        if (load && op3 < 2)
        {
            uint32_t off = op3 ? rd16( addr + c->r[rd] * 2 ) : rd8( addr + c->r[rd] );
            if (e->in_it && !e->last_in_it) return udf( e, (h1 << 16) | h2 );
            branch( e, e->pc + 4 + off * 2 );
            return 1;
        }
        if (load)
        {
            switch (op3)
            {
            case 4: c->excl_value = c->r[rt] = __atomic_load_n( (uint8_t *)(uintptr_t)addr, __ATOMIC_SEQ_CST ); c->excl_valid = 1; break;
            case 5: c->excl_value = c->r[rt] = __atomic_load_n( (uint16_t *)(uintptr_t)addr, __ATOMIC_SEQ_CST ); c->excl_valid = 2; break;
            case 7:
            {
                uint64_t v = __atomic_load_n( (uint64_t *)(uintptr_t)addr, __ATOMIC_SEQ_CST );
                c->r[rt] = (uint32_t)v; c->r[rt2] = (uint32_t)(v >> 32);
                c->excl_value = c->r[rt]; c->excl_valid = 8;
                c->excl_hi = c->r[rt2];
                break;
            }
            default: return udf( e, (h1 << 16) | h2 );
            }
            c->excl_addr = addr;
            return 1;
        }
        else
        {
            int ok = 0;
            unsigned rs = h2 & 15;
            if (c->excl_addr == addr)
            {
                switch (op3)
                {
                case 4: if (c->excl_valid == 1) { uint8_t x = c->excl_value; ok = __atomic_compare_exchange_n( (uint8_t *)(uintptr_t)addr, &x, (uint8_t)c->r[rt], 0, __ATOMIC_SEQ_CST, __ATOMIC_SEQ_CST ); } break;
                case 5: if (c->excl_valid == 2) { uint16_t x = c->excl_value; ok = __atomic_compare_exchange_n( (uint16_t *)(uintptr_t)addr, &x, (uint16_t)c->r[rt], 0, __ATOMIC_SEQ_CST, __ATOMIC_SEQ_CST ); } break;
                case 7: if (c->excl_valid == 8) { uint64_t x = ((uint64_t)c->excl_hi << 32) | c->excl_value; ok = __atomic_compare_exchange_n( (uint64_t *)(uintptr_t)addr, &x, ((uint64_t)c->r[rt2] << 32) | c->r[rt], 0, __ATOMIC_SEQ_CST, __ATOMIC_SEQ_CST ); } break;
                default: return udf( e, (h1 << 16) | h2 );
                }
            }
            c->r[rs] = !ok;
            c->excl_valid = 0;
            return 1;
        }
    }
    /* LDRD, STRD (immediate, literal) */
    {
        unsigned p = (h1 >> 8) & 1, u = (h1 >> 7) & 1, w = (h1 >> 5) & 1, imm = (h2 & 0xff) * 4;
        uint32_t base = rn == 15 ? (e->pc + 4) & ~3u : c->r[rn];
        uint32_t off = u ? base + imm : base - imm, addr = p ? off : base;
        if (!p && !w) return udf( e, (h1 << 16) | h2 );
        if (load) { c->r[rt] = rd32( addr ); c->r[rt2] = rd32( addr + 4 ); }
        else { wr32( addr, c->r[rt] ); wr32( addr + 4, c->r[rt2] ); }
        if (w) c->r[rn] = off;
        return 1;
    }
}

/* ------------------------------------------------------------------ VFPv3/VFPv4 (VFP registers d0-d31) */

static inline float get_s( struct arm_cpu *c, unsigned n ) { float f; memcpy( &f, &c->vfp.s[n], 4 ); return f; }
static inline double get_d( struct arm_cpu *c, unsigned n ) { double f; memcpy( &f, &c->vfp.d[n], 8 ); return f; }
static inline void set_s( struct arm_cpu *c, unsigned n, float f ) { memcpy( &c->vfp.s[n], &f, 4 ); }
static inline void set_d( struct arm_cpu *c, unsigned n, double f ) { memcpy( &c->vfp.d[n], &f, 8 ); }


static inline int is_snan_s( uint32_t x ) { return (x & 0x7f800000) == 0x7f800000 && (x & 0x7fffff) && !(x & 0x400000); }
static inline int is_nan_s( uint32_t x ) { return (x & 0x7f800000) == 0x7f800000 && (x & 0x7fffff); }
static inline int is_snan_d( uint64_t x ) { return (x & 0x7ff0000000000000ull) == 0x7ff0000000000000ull && (x & 0xfffffffffffffull) && !(x & 0x8000000000000ull); }
static inline int is_nan_d( uint64_t x ) { return (x & 0x7ff0000000000000ull) == 0x7ff0000000000000ull && (x & 0xfffffffffffffull); }

/* FPProcessNaNs: ARM returns the first signalling NaN (quietened), else the first quiet NaN, in operand order */
static int nan_s( struct arm_cpu *c, unsigned count, const uint32_t *ops, float *res )
{
    unsigned i;
    uint32_t r;
    for (i = 0; i < count; i++) if (is_snan_s( ops[i] )) goto found;
    for (i = 0; i < count; i++) if (is_nan_s( ops[i] )) goto found;
    return 0;
found:
    r = (c->fpscr & (1u << 25)) ? 0x7fc00000 : ops[i] | 0x400000;
    memcpy( res, &r, 4 );
    return 1;
}

static int nan_d( struct arm_cpu *c, unsigned count, const uint64_t *ops, double *res )
{
    unsigned i;
    uint64_t r;
    for (i = 0; i < count; i++) if (is_snan_d( ops[i] )) goto found;
    for (i = 0; i < count; i++) if (is_nan_d( ops[i] )) goto found;
    return 0;
found:
    r = (c->fpscr & (1u << 25)) ? 0x7ff8000000000000ull : ops[i] | 0x8000000000000ull;
    memcpy( res, &r, 8 );
    return 1;
}

static float default_nan_s( float x )
{
    uint32_t b;
    memcpy( &b, &x, 4 );
    if (is_nan_s( b )) { b = 0x7fc00000; memcpy( &x, &b, 4 ); }
    return x;
}

static double default_nan_d( double x )
{
    uint64_t b;
    memcpy( &b, &x, 8 );
    if (is_nan_d( b )) { b = 0x7ff8000000000000ull; memcpy( &x, &b, 8 ); }
    return x;
}

/* arithmetic on register bit patterns, with ARM's NaN rules (operand NaNs propagate quietened, new NaNs are the
 * default NaN) */
#define FP_OPS(SUF, T, U, NAN_FN, DEFNAN, FMA) \
static inline T f2##SUF( U x ) { T f; memcpy( &f, &x, sizeof(f) ); return f; } \
static inline U b2##SUF( T f ) { U x; memcpy( &x, &f, sizeof(x) ); return x; } \
static U fixnan_##SUF( T r ) { return r != r ? DEFNAN : b2##SUF( r ); } \
static U __attribute__((noinline)) fadd_##SUF( struct arm_cpu *c, U a, U b ) \
{ U ops[2] = { a, b }; T r; if (NAN_FN( c, 2, ops, &r )) return b2##SUF( r ); { volatile T v = f2##SUF( a ) + f2##SUF( b ); return fixnan_##SUF( v ); } } \
static U __attribute__((noinline)) fsub_##SUF( struct arm_cpu *c, U a, U b ) \
{ U ops[2] = { a, b }; T r; if (NAN_FN( c, 2, ops, &r )) return b2##SUF( r ); { volatile T v = f2##SUF( a ) - f2##SUF( b ); return fixnan_##SUF( v ); } } \
static U __attribute__((noinline)) fmul_##SUF( struct arm_cpu *c, U a, U b ) \
{ U ops[2] = { a, b }; T r; if (NAN_FN( c, 2, ops, &r )) return b2##SUF( r ); { volatile T v = f2##SUF( a ) * f2##SUF( b ); return fixnan_##SUF( v ); } } \
static U __attribute__((noinline)) fdiv_##SUF( struct arm_cpu *c, U a, U b ) \
{ U ops[2] = { a, b }; T r; if (NAN_FN( c, 2, ops, &r )) return b2##SUF( r ); { volatile T v = f2##SUF( a ) / f2##SUF( b ); return fixnan_##SUF( v ); } } \
static U __attribute__((noinline)) ffma_##SUF( struct arm_cpu *c, U acc, U a, U b ) \
{ U ops[3] = { acc, a, b }; T r, x = f2##SUF( a ), y = f2##SUF( b ); \
  if (f2##SUF( acc ) != f2##SUF( acc ) && !is_snan_##SUF( acc ) && x == x && y == y && \
      ((__builtin_isinf( x ) && y == 0) || (x == 0 && __builtin_isinf( y )))) \
      return DEFNAN; \
  if (NAN_FN( c, 3, ops, &r )) return b2##SUF( r ); \
  { volatile T v = FMA( f2##SUF( a ), f2##SUF( b ), f2##SUF( acc ) ); return fixnan_##SUF( v ); } }

FP_OPS( s, float, uint32_t, nan_s, 0x7fc00000u, __builtin_fmaf )
FP_OPS( d, double, uint64_t, nan_d, 0x7ff8000000000000ull, __builtin_fma )

static void vfp_compare( struct arm_cpu *c, double a, double b )
{
    uint32_t f;
    if (a != a || b != b) f = 0x3;
    else if (a == b) f = 0x6;
    else if (a < b) f = 0x8;
    else f = 0x2;
    c->fpscr = (c->fpscr & 0x0fffffff) | (f << 28);
}

static uint32_t fp_to_int( struct arm_cpu *c, double v, int is_signed, int round_zero )
{
    if (v != v) return 0;
    if (!round_zero)
    {
        switch ((c->fpscr >> 22) & 3)
        {
        case 0: v = __builtin_nearbyint( v ); break;  /* the host rounds to nearest even by default */
        case 1: v = __builtin_ceil( v ); break;
        case 2: v = __builtin_floor( v ); break;
        default: v = __builtin_trunc( v ); break;
        }
    }
    else v = __builtin_trunc( v );
    if (is_signed)
    {
        if (v >= 2147483648.0) return 0x7fffffff;
        if (v <= -2147483648.0) return 0x80000000;
        return (uint32_t)(int32_t)v;
    }
    if (v >= 4294967296.0) return 0xffffffff;
    if (v <= 0) return 0;
    return (uint32_t)v;
}

static uint32_t half_to_single( uint32_t h );
static uint32_t single_to_half( uint32_t x, unsigned rmode );

static int vfp_dp( struct exec *e, unsigned h1, unsigned h2 )
{
    struct arm_cpu *c = e->cpu;
    unsigned dbl = (h2 >> 8) & 1, D = (h1 >> 6) & 1, N = (h2 >> 7) & 1, M = (h2 >> 5) & 1;
    unsigned vd = (h2 >> 12) & 15, vn = h1 & 15, vm = h2 & 15, op = (h2 >> 6) & 1;
    unsigned opc1 = ((h1 >> 5) & 4) | ((h1 >> 4) & 3);
    unsigned d = dbl ? (D << 4) | vd : (vd << 1) | D;
    unsigned n = dbl ? (N << 4) | vn : (vn << 1) | N;
    unsigned m = dbl ? (M << 4) | vm : (vm << 1) | M;
    if (opc1 != 7)
    {
        if (dbl)
        {
            uint64_t a = c->vfp.d[n], b = c->vfp.d[m], acc = c->vfp.d[d], r;
            const uint64_t S = 1ull << 63;
            switch (opc1 << 1 | op)
            {
            case 0: r = fadd_d( c, acc, fmul_d( c, a, b ) ); break;            /* VMLA */
            case 1: r = fadd_d( c, acc, fmul_d( c, a, b ) ^ S ); break;        /* VMLS */
            case 2: r = fadd_d( c, acc ^ S, fmul_d( c, a, b ) ); break;        /* VNMLS */
            case 3: r = fadd_d( c, acc ^ S, fmul_d( c, a, b ) ^ S ); break;    /* VNMLA */
            case 4: r = fmul_d( c, a, b ); break;                              /* VMUL */
            case 5: r = fmul_d( c, a, b ) ^ S; break;                          /* VNMUL */
            case 6: r = fadd_d( c, a, b ); break;                              /* VADD */
            case 7: r = fsub_d( c, a, b ); break;                              /* VSUB */
            case 8: r = fdiv_d( c, a, b ); break;                              /* VDIV */
            case 10: r = ffma_d( c, acc ^ S, a, b ); break;                    /* VFNMS */
            case 11: r = ffma_d( c, acc ^ S, a ^ S, b ); break;                /* VFNMA */
            case 12: r = ffma_d( c, acc, a, b ); break;                        /* VFMA */
            case 13: r = ffma_d( c, acc, a ^ S, b ); break;                    /* VFMS */
            default: return udf( e, (h1 << 16) | h2 );
            }
            c->vfp.d[d] = r;
        }
        else
        {
            uint32_t a = c->vfp.s[n], b = c->vfp.s[m], acc = c->vfp.s[d], r;
            const uint32_t S = 1u << 31;
            switch (opc1 << 1 | op)
            {
            case 0: r = fadd_s( c, acc, fmul_s( c, a, b ) ); break;
            case 1: r = fadd_s( c, acc, fmul_s( c, a, b ) ^ S ); break;
            case 2: r = fadd_s( c, acc ^ S, fmul_s( c, a, b ) ); break;
            case 3: r = fadd_s( c, acc ^ S, fmul_s( c, a, b ) ^ S ); break;
            case 4: r = fmul_s( c, a, b ); break;
            case 5: r = fmul_s( c, a, b ) ^ S; break;
            case 6: r = fadd_s( c, a, b ); break;
            case 7: r = fsub_s( c, a, b ); break;
            case 8: r = fdiv_s( c, a, b ); break;
            case 10: r = ffma_s( c, acc ^ S, a, b ); break;
            case 11: r = ffma_s( c, acc ^ S, a ^ S, b ); break;
            case 12: r = ffma_s( c, acc, a, b ); break;
            case 13: r = ffma_s( c, acc, a ^ S, b ); break;
            default: return udf( e, (h1 << 16) | h2 );
            }
            c->vfp.s[d] = r;
        }
        return 1;
    }

    /* other VFP data processing: opc2 = Vn field, opc3 = bits 7:6 */
    if (!op)  /* VMOV immediate */
    {
        unsigned imm8 = ((h1 & 15) << 4) | (h2 & 15), b6 = (imm8 >> 6) & 1;
        if (dbl)
            c->vfp.d[d] = (uint64_t)(imm8 >> 7) << 63 | (uint64_t)!b6 << 62 | (uint64_t)(b6 ? 0xff : 0) << 54
                        | (uint64_t)((imm8 >> 4) & 3) << 52 | (uint64_t)(imm8 & 15) << 48;
        else
            c->vfp.s[d] = (imm8 >> 7) << 31 | !b6 << 30 | (b6 ? 0x1f : 0) << 25 | ((imm8 >> 4) & 3) << 23 | (imm8 & 15) << 19;
        return 1;
    }
    switch (vn)
    {
    case 0: case 1:  /* VMOV, VABS, VNEG, VSQRT */
        switch ((vn << 1) | N)
        {
        case 0: if (dbl) c->vfp.d[d] = c->vfp.d[m]; else c->vfp.s[d] = c->vfp.s[m]; return 1;
        case 1: if (dbl) c->vfp.d[d] = c->vfp.d[m] & ~(1ull << 63); else c->vfp.s[d] = c->vfp.s[m] & ~(1u << 31); return 1;
        case 2: if (dbl) c->vfp.d[d] = c->vfp.d[m] ^ (1ull << 63); else c->vfp.s[d] = c->vfp.s[m] ^ (1u << 31); return 1;
        default:
            if (dbl)
            {
                double r;
                if (!nan_d( c, 1, &c->vfp.d[m], &r )) r = default_nan_d( __builtin_sqrt( get_d( c, m ) ) );
                set_d( c, d, r );
            }
            else
            {
                float r;
                if (!nan_s( c, 1, &c->vfp.s[m], &r )) r = default_nan_s( __builtin_sqrtf( get_s( c, m ) ) );
                set_s( c, d, r );
            }
            return 1;
        }
    case 2: case 3:  /* VCVTB, VCVTT between half and single precision: N picks the top half of Sd/Sm */
    {
        unsigned top = N ? 16 : 0;
        if (dbl) break;
        if (vn == 2)
        {
            uint32_t h = (c->vfp.s[m] >> top) & 0xffff, x = half_to_single( h );
            if ((h & 0x7c00) == 0x7c00 && (h & 0x3ff)) x = (c->fpscr & (1u << 25)) ? 0x7fc00000 : x | 0x400000;
            c->vfp.s[d] = x;
        }
        else
        {
            uint32_t x = c->vfp.s[m], h;
            if (is_nan_s( x )) h = (c->fpscr & (1u << 25)) ? 0x7e00 : ((x >> 16) & 0x8000) | 0x7e00 | ((x >> 13) & 0x3ff);
            else h = single_to_half( x, (c->fpscr >> 22) & 3 );
            c->vfp.s[d] = (c->vfp.s[d] & ~(0xffffu << top)) | (h << top);
        }
        return 1;
    }
    case 4: case 5:  /* VCMP, VCMPE */
        if (dbl) vfp_compare( c, get_d( c, d ), vn == 5 ? 0.0 : get_d( c, m ) );
        else vfp_compare( c, get_s( c, d ), vn == 5 ? 0.0f : get_s( c, m ) );
        return 1;
    case 7:  /* VCVT between double and single */
        if (!N) break;
        if (dbl)
        {
            float r;
            unsigned sd = (vd << 1) | D;
            if (is_nan_d( c->vfp.d[m] ))
            {
                uint64_t x = c->vfp.d[m];
                uint32_t b = (c->fpscr & (1u << 25)) ? 0x7fc00000 : (uint32_t)(x >> 32 & 0x80000000) | 0x7fc00000 | (uint32_t)((x >> 29) & 0x3fffff);
                c->vfp.s[sd] = b;
                return 1;
            }
            r = (float)get_d( c, m );
            set_s( c, sd, r );
        }
        else
        {
            unsigned dd = (D << 4) | vd;
            if (is_nan_s( c->vfp.s[m] ))
            {
                uint32_t x = c->vfp.s[m];
                c->vfp.d[dd] = (c->fpscr & (1u << 25)) ? 0x7ff8000000000000ull :
                               (uint64_t)(x & 0x80000000) << 32 | 0x7ff8000000000000ull | (uint64_t)(x & 0x3fffff) << 29;
                return 1;
            }
            set_d( c, dd, (double)get_s( c, m ) );
        }
        return 1;
    case 8:  /* VCVT integer to floating point; the source is always a single register */
    {
        unsigned sm = (vm << 1) | M;
        double v = N ? (double)(int32_t)c->vfp.s[sm] : (double)c->vfp.s[sm];
        if (dbl) set_d( c, d, v );
        else set_s( c, d, N ? (float)(int32_t)c->vfp.s[sm] : (float)c->vfp.s[sm] );
        return 1;
    }
    case 12: case 13:  /* VCVT, VCVTR floating point to integer; the result is always a single register */
    {
        unsigned sd = (vd << 1) | D;
        double v = dbl ? get_d( c, m ) : (double)get_s( c, m );
        c->vfp.s[sd] = fp_to_int( c, v, vn & 1, N );
        return 1;
    }
    }
    return udf( e, (h1 << 16) | h2 );
}

static int vfp( struct exec *e, unsigned h1, unsigned h2 )  /* 1110 11xx, coprocessors 10 and 11 */
{
    struct arm_cpu *c = e->cpu;
    unsigned op1 = (h1 >> 4) & 0x3f, rn = h1 & 15, rt = h2 >> 12, dbl = (h2 >> 8) & 1;

    if ((h2 & 0x0e00) != 0x0a00)
    {
        /* MRC/MCR p15, 0, Rt, c13, c0, 2 or 3: the user thread ID registers */
        if ((h1 & 0xffef) == 0xee0d && (h2 & 0x0fdf) == 0x0f50 && rt != 15)
        {
            int ro = (h2 >> 5) & 1, read = (h1 >> 4) & 1;
            uint32_t *reg = ro ? &c->tpidruro : &c->tpidrurw;
            if (read) c->r[rt] = *reg;
            else if (!ro) *reg = c->r[rt];
            else return udf( e, (h1 << 16) | h2 );
            return 1;
        }
        return udf( e, (h1 << 16) | h2 );
    }
    if ((op1 & 0x3e) == 0x04)  /* VMOV two core registers <-> two singles or a double */
    {
        unsigned rt2 = rn, vm = h2 & 15, M = (h2 >> 5) & 1;
        if ((h2 & 0xd0) != 0x10) return udf( e, (h1 << 16) | h2 );
        if (dbl)
        {
            unsigned dm = (M << 4) | vm;
            if (op1 & 1) { c->r[rt] = (uint32_t)c->vfp.d[dm]; c->r[rt2] = (uint32_t)(c->vfp.d[dm] >> 32); }
            else c->vfp.d[dm] = ((uint64_t)c->r[rt2] << 32) | c->r[rt];
        }
        else
        {
            unsigned sm = (vm << 1) | M;
            if (sm == 31) return udf( e, (h1 << 16) | h2 );
            if (op1 & 1) { c->r[rt] = c->vfp.s[sm]; c->r[rt2] = c->vfp.s[sm + 1]; }
            else { c->vfp.s[sm] = c->r[rt]; c->vfp.s[sm + 1] = c->r[rt2]; }
        }
        return 1;
    }
    if (!(op1 & 0x20))  /* extension register load/store */
    {
        unsigned p = (h1 >> 8) & 1, u = (h1 >> 7) & 1, D = (h1 >> 6) & 1, w = (h1 >> 5) & 1, l = (h1 >> 4) & 1;
        unsigned imm8 = h2 & 0xff, vd = (h2 >> 12) & 15, i, first;
        uint32_t base = rn == 15 ? (e->pc + 4) & ~3u : c->r[rn], addr;

        if ((op1 & 0x3a) == 0) return udf( e, (h1 << 16) | h2 );
        first = dbl ? (D << 4) | vd : (vd << 1) | D;
        if (p && !w)  /* VLDR, VSTR */
        {
            addr = u ? base + imm8 * 4 : base - imm8 * 4;
            if (dbl)
            {
                if (l) c->vfp.d[first] = (uint64_t)rd32( addr + 4 ) << 32 | rd32( addr );
                else { wr32( addr, (uint32_t)c->vfp.d[first] ); wr32( addr + 4, (uint32_t)(c->vfp.d[first] >> 32) ); }
            }
            else
            {
                if (l) c->vfp.s[first] = rd32( addr );
                else wr32( addr, c->vfp.s[first] );
            }
            return 1;
        }
        /* VLDM, VSTM, VPUSH, VPOP */
        if (p == u || rn == 15 || !imm8) return udf( e, (h1 << 16) | h2 );
        addr = u ? base : base - imm8 * 4;
        if (w) c->r[rn] = u ? base + imm8 * 4 : base - imm8 * 4;
        if (dbl)
        {
            unsigned count = imm8 / 2;
            if (!count || first + count > 32) return udf( e, (h1 << 16) | h2 );
            for (i = 0; i < count; i++, addr += 8)
            {
                if (l) c->vfp.d[first + i] = (uint64_t)rd32( addr + 4 ) << 32 | rd32( addr );
                else { wr32( addr, (uint32_t)c->vfp.d[first + i] ); wr32( addr + 4, (uint32_t)(c->vfp.d[first + i] >> 32) ); }
            }
        }
        else
        {
            if (first + imm8 > 32) return udf( e, (h1 << 16) | h2 );
            for (i = 0; i < imm8; i++, addr += 4)
            {
                if (l) c->vfp.s[first + i] = rd32( addr );
                else wr32( addr, c->vfp.s[first + i] );
            }
        }
        return 1;
    }
    if ((op1 & 0x30) != 0x20) return udf( e, (h1 << 16) | h2 );
    if (!(h2 & 0x10))
    {
        unsigned rmode = (c->fpscr >> 22) & 3;
        int ret;
        if (!rmode) return vfp_dp( e, h1, h2 );
        host_round( rmode );
        ret = vfp_dp( e, h1, h2 );
        host_round( 0 );
        return ret;
    }

    /* 8, 16 and 32-bit transfers between core and extension registers */
    if (!dbl)
    {
        unsigned a = (h1 >> 5) & 7, l = (h1 >> 4) & 1;
        if (a == 0)  /* VMOV core <-> single */
        {
            unsigned sn = (rn << 1) | ((h2 >> 7) & 1);
            if (l) W( e, rt, c->vfp.s[sn] );
            else c->vfp.s[sn] = c->r[rt];
            return 1;
        }
        if (a == 7)
        {
            if (l)  /* VMRS */
            {
                uint32_t v;
                switch (rn)
                {
                case 0: v = 0x410330c0; break;  /* FPSID: VFPv3, Cortex-A9 class */
                case 1: v = c->fpscr; break;
                case 6: v = 0x11111111; break;  /* MVFR1 */
                case 7: v = 0x10110222; break;  /* MVFR0: VFPv3-D32, double precision, divide, sqrt */
                case 8: v = 0x40000000; break;  /* FPEXC.EN */
                default: return udf( e, (h1 << 16) | h2 );
                }
                if (rt == 15)
                {
                    c->n = v >> 31; c->z = (v >> 30) & 1; c->c = (v >> 29) & 1; c->v = (v >> 28) & 1;
                }
                else c->r[rt] = v;
            }
            else  /* VMSR */
            {
                if (rn == 1) c->fpscr = c->r[rt] & 0xffc09f9f;
                else if (rn != 8) return udf( e, (h1 << 16) | h2 );
            }
            return 1;
        }
        return udf( e, (h1 << 16) | h2 );
    }
    else  /* VMOV core <-> scalar */
    {
        unsigned l = (h1 >> 4) & 1, opc1 = (h1 >> 5) & 3, opc2 = (h2 >> 5) & 3, u = (h1 >> 7) & 1;
        unsigned dn = ((h2 >> 7) & 1) << 4 | rn;
        uint8_t *bytes = (uint8_t *)&c->vfp.d[dn];
        if (!l && u)  /* VDUP (core register): B = opc1<1>, Q = opc1<0>, E = opc2<0> */
        {
            unsigned be = (opc1 & 2) | (opc2 & 1), q = opc1 & 1, es = be == 0 ? 4 : be == 1 ? 2 : 1, i;
            if (be == 3 || (q && (dn & 1)) || rt == 15) return udf( e, (h1 << 16) | h2 );
            for (i = 0; i < 8 * (q + 1) / es; i++) memcpy( bytes + i * es, &c->r[rt], es );
            return 1;
        }
        if (opc1 & 2)
        {
            unsigned idx = ((opc1 & 1) << 2) | opc2;
            if (l) c->r[rt] = u ? bytes[idx] : (uint32_t)(int8_t)bytes[idx];
            else bytes[idx] = c->r[rt];
        }
        else if (opc2 & 1)
        {
            unsigned idx = ((opc1 & 1) << 1) | (opc2 >> 1);
            uint16_t hv;
            memcpy( &hv, bytes + idx * 2, 2 );
            if (l) c->r[rt] = u ? hv : (uint32_t)(int16_t)hv;
            else { hv = c->r[rt]; memcpy( bytes + idx * 2, &hv, 2 ); }
        }
        else
        {
            unsigned idx = opc1 & 1;
            if (opc2 & 2 || u) return udf( e, (h1 << 16) | h2 );
            if (l) c->r[rt] = c->vfp.s[dn * 2 + idx];
            else c->vfp.s[dn * 2 + idx] = c->r[rt];
        }
        return 1;
    }
}

/* Advanced SIMD element or structure loads and stores: VLD1-4/VST1-4 of whole registers (n-element structures
 * spread over n registers), of one lane, and VLD1-4 to all lanes */
static int neon_ldst( struct exec *e, unsigned h1, unsigned h2 )
{
    struct arm_cpu *c = e->cpu;
    unsigned a = (h1 >> 7) & 1, l = (h1 >> 5) & 1, rn = h1 & 15, rm = h2 & 15;
    unsigned d = ((h1 >> 6) & 1) << 4 | (h2 >> 12), type = (h2 >> 8) & 15, n, regs = 1, inc = 1, es, align = 0;
    unsigned i, j, r, k = 0;
    uint32_t addr = c->r[rn], total;
    uint8_t *reg;

    if (rn == 15) goto undefined;
    if (!a)   /* multiple structures */
    {
        unsigned size = (h2 >> 6) & 3, al = (h2 >> 4) & 3;
        es = 1u << size;
        switch (type)
        {
        case 7: n = 1; regs = 1; if (al & 2) goto undefined; break;
        case 10: n = 1; regs = 2; if (al == 3) goto undefined; break;
        case 6: n = 1; regs = 3; if (al & 2) goto undefined; break;
        case 2: n = 1; regs = 4; break;
        case 8: case 9: n = 2; inc = type - 7; if (al == 3 || size == 3) goto undefined; break;
        case 3: n = 2; regs = 2; inc = 2; if (size == 3) goto undefined; break;
        case 4: case 5: n = 3; inc = type - 3; if (size == 3 || (al & 2)) goto undefined; break;
        case 0: case 1: n = 4; inc = type + 1; if (size == 3) goto undefined; break;
        default: goto undefined;
        }
        if (d + (n - 1) * inc + regs > 32) goto undefined;
        if (al && (addr & ((4u << al) - 1))) goto undefined;   /* alignment fault */
        for (r = 0; r < regs; r++)
            for (i = 0; i < 8 / es; i++)
                for (j = 0; j < n; j++, k += es)
                {
                    reg = (uint8_t *)&c->vfp.d[d + r + j * inc] + i * es;
                    if (l) memcpy( reg, (void *)(uintptr_t)(addr + k), es );
                    else memcpy( (void *)(uintptr_t)(addr + k), reg, es );
                }
        total = k;
    }
    else if (((h2 >> 10) & 3) == 3)   /* one structure to all lanes */
    {
        unsigned sz = (h2 >> 6) & 3, t = (h2 >> 5) & 1, aa = (h2 >> 4) & 1;
        n = ((h2 >> 8) & 3) + 1;
        if (!l) goto undefined;
        if (sz == 3) { if (n != 4 || !aa) goto undefined; es = 4; }
        else es = 1u << sz;
        if (n == 1) { regs = t + 1; if (aa && !sz) goto undefined; }
        else inc = t + 1;
        if (aa)
        {
            if (n == 3) goto undefined;
            align = n == 1 ? es : n == 2 ? 2 * es : sz == 3 ? 16 : sz == 2 ? 8 : 4 * es;
        }
        if (d + (n - 1) * inc + regs > 32) goto undefined;
        if (align && (addr & (align - 1))) goto undefined;
        for (j = 0; j < n; j++)
        {
            uint8_t v[4];
            memcpy( v, (void *)(uintptr_t)(addr + j * es), es );
            for (r = 0; r < regs; r++)
                for (i = 0; i < 8 / es; i++) memcpy( (uint8_t *)&c->vfp.d[d + r + j * inc] + i * es, v, es );
        }
        total = n * es;
    }
    else   /* one lane */
    {
        unsigned size = (h2 >> 10) & 3, ia = (h2 >> 4) & 15, index;
        n = ((h2 >> 8) & 3) + 1;
        es = 1u << size;
        index = ia >> (size + 1);
        switch (size)
        {
        case 0:
            if ((n == 1 || n == 3) && (ia & 1)) goto undefined;
            if (ia & 1) align = n == 2 ? 2 : 4;
            break;
        case 1:
            if (n == 1 && (ia & 2)) goto undefined;
            if (n == 3 && (ia & 1)) goto undefined;
            if (n > 1 && (ia & 2)) inc = 2;
            if (ia & 1) align = n == 1 ? 2 : n == 2 ? 4 : 8;
            break;
        default:
            if (n == 1 && ((ia & 4) || ((ia & 3) && (ia & 3) != 3))) goto undefined;
            if (n == 2 && (ia & 2)) goto undefined;
            if (n == 3 && (ia & 3)) goto undefined;
            if (n == 4 && (ia & 3) == 3) goto undefined;
            if (n > 1 && (ia & 4)) inc = 2;
            if (ia & 3) align = n == 1 ? 4 : n == 2 ? 8 : 4u << (ia & 3);
            break;
        }
        if (d + (n - 1) * inc >= 32) goto undefined;
        if (align && (addr & (align - 1))) goto undefined;
        for (j = 0; j < n; j++)
        {
            reg = (uint8_t *)&c->vfp.d[d + j * inc] + index * es;
            if (l) memcpy( reg, (void *)(uintptr_t)(addr + j * es), es );
            else memcpy( (void *)(uintptr_t)(addr + j * es), reg, es );
        }
        total = n * es;
    }
    if (rm == 13) c->r[rn] = addr + total;
    else if (rm != 15) c->r[rn] = addr + c->r[rm];
    return 1;

undefined:
    return udf( e, (h1 << 16) | h2 );
}

/* ------------------------------------------------------------------ Advanced SIMD (NEON) data processing */

/* Instructions are decoded in their A32 form: Thumb's 111U 1111 xxxx xxxx | h2 is A32's 1111 001U xxxx xxxx | h2.
 * Registers are read into vectors first, so a destination may be any source. Floating point uses the "standard
 * FPSCR value", whatever FPSCR says: round to nearest, denormals flushed to zero, NaN results the default NaN. */

typedef union { uint8_t b[32]; uint64_t q[4]; } vec;

static inline uint64_t eget( const vec *v, unsigned i, unsigned es ) { uint64_t x = 0; memcpy( &x, v->b + i * es, es ); return x; }
static inline void eset( vec *v, unsigned i, unsigned es, uint64_t x ) { memcpy( v->b + i * es, &x, es ); }
static inline uint64_t emask( unsigned es ) { return es == 8 ? ~0ull : (1ull << (8 * es)) - 1; }
static inline int64_t sxt( uint64_t x, unsigned es ) { return es == 8 ? (int64_t)x : (int64_t)(x << (64 - 8 * es)) >> (64 - 8 * es); }
static inline __int128 ext( uint64_t x, unsigned es, int is_unsigned ) { return is_unsigned ? (__int128)(x & emask( es )) : (__int128)sxt( x, es ); }
static void vload( struct arm_cpu *c, vec *v, unsigned reg, unsigned regs ) { memset( v, 0, sizeof(*v) ); memcpy( v->b, &c->vfp.d[reg], 8 * regs ); }
static void vstore( struct arm_cpu *c, const vec *v, unsigned reg, unsigned regs ) { memcpy( &c->vfp.d[reg], v->b, 8 * regs ); }

static uint64_t sat_signed( struct arm_cpu *c, __int128 v, unsigned es )
{
    __int128 hi = es == 8 ? (__int128)INT64_MAX : ((__int128)1 << (8 * es - 1)) - 1, lo = -hi - 1;
    if (v > hi) { c->fpscr |= 1u << 27; v = hi; }
    else if (v < lo) { c->fpscr |= 1u << 27; v = lo; }
    return (uint64_t)v & emask( es );
}

static uint64_t sat_unsigned( struct arm_cpu *c, __int128 v, unsigned es )
{
    __int128 hi = es == 8 ? (__int128)UINT64_MAX : ((__int128)1 << (8 * es)) - 1;
    if (v > hi) { c->fpscr |= 1u << 27; v = hi; }
    else if (v < 0) { c->fpscr |= 1u << 27; v = 0; }
    return (uint64_t)v;
}

static inline uint64_t lsl64( uint64_t x, unsigned s ) { return s >= 64 ? 0 : x << s; }
static inline uint64_t lsr64( uint64_t x, unsigned s ) { return s >= 64 ? 0 : x >> s; }

/* single precision with the standard FPSCR value */
static inline uint32_t nftz( uint32_t x ) { return (x & 0x7f800000) || !(x & 0x7fffff) ? x : x & 0x80000000; }
static inline float nf( uint32_t x ) { float f; x = nftz( x ); memcpy( &f, &x, 4 ); return f; }
static uint32_t nres( double r )  /* a result rounded to single: tiny before rounding is flushed, NaN is the default */
{
    uint32_t x;
    float f;
    if (r != r) return 0x7fc00000;
    if (r != 0 && __builtin_fabs( r ) < 0x1p-126) return __builtin_signbit( r ) ? 0x80000000 : 0;
    { volatile float v = (float)r; f = v; }
    memcpy( &x, &f, 4 );
    return x;
}
static uint32_t nadd( uint32_t a, uint32_t b ) { return nres( (double)nf( a ) + (double)nf( b ) ); }
static uint32_t nsub( uint32_t a, uint32_t b ) { return nres( (double)nf( a ) - (double)nf( b ) ); }
static uint32_t nmul( uint32_t a, uint32_t b ) { return nres( (double)nf( a ) * (double)nf( b ) ); }
static uint32_t nfma( uint32_t acc, uint32_t a, uint32_t b )
{
    float x = nf( a ), y = nf( b ), z = nf( acc ), f;
    double tiny = __builtin_fma( (double)x, (double)y, (double)z );
    uint32_t r;
    if (x != x || y != y || z != z) return 0x7fc00000;
    if (tiny == tiny && tiny != 0 && __builtin_fabs( tiny ) < 0x1p-126) return __builtin_signbit( tiny ) ? 0x80000000 : 0;
    { volatile float v = __builtin_fmaf( x, y, z ); f = v; }
    if (f != f) return 0x7fc00000;
    memcpy( &r, &f, 4 );
    return r;
}
static uint32_t nmaxmin( uint32_t a, uint32_t b, int is_max )
{
    float x = nf( a ), y = nf( b );
    if (x != x || y != y) return 0x7fc00000;
    if (x == y) return is_max ? nftz( a ) & nftz( b ) : nftz( a ) | nftz( b );   /* +0 and -0 */
    return nftz( (x > y) == is_max ? a : b );
}
static uint32_t nstep( uint32_t a, uint32_t b, int rsqrt )  /* VRECPS: 2 - a*b; VRSQRTS: (3 - a*b) / 2 */
{
    float x = nf( a ), y = nf( b );
    uint32_t p;
    if (x != x || y != y) return 0x7fc00000;
    if ((__builtin_isinf( x ) && y == 0) || (x == 0 && __builtin_isinf( y ))) return rsqrt ? 0x3fc00000 : 0x40000000;
    p = nmul( a, b );
    return rsqrt ? nres( (3.0 - (double)nf( p )) / 2 ) : nres( 2.0 - (double)nf( p ) );
}

/* VRECPE and VRSQRTE: the architecture's estimates, from 9 bits of the operand scaled into [0.5, 1) or [0.25, 1);
 * the 52-bit fraction of the estimate, which is in [1, 2) */
static uint64_t recip_estimate( double a )
{
    int q = (int)(a * 512.0), s = (int)(256.0 * (1.0 / ((q + 0.5) / 512.0)) + 0.5);
    double r = s / 256.0;
    uint64_t b;
    memcpy( &b, &r, 8 );
    return b & ((1ull << 52) - 1);
}

static uint64_t rsqrt_estimate( double a )
{
    int q, s;
    double r;
    uint64_t b;
    if (a < 0.5) { q = (int)(a * 512.0); r = 1.0 / __builtin_sqrt( (q + 0.5) / 512.0 ); }
    else { q = (int)(a * 256.0); r = 1.0 / __builtin_sqrt( (q + 0.5) / 256.0 ); }
    s = (int)(256.0 * r + 0.5);
    r = s / 256.0;
    memcpy( &b, &r, 8 );
    return b & ((1ull << 52) - 1);
}

static uint32_t neon_estimate( uint32_t x, int is_float, int rsqrt )
{
    uint32_t sign = x & 0x80000000, exp;
    if (!is_float)
    {
        if (rsqrt ? !(x >> 30) : !(x >> 31)) return 0xffffffff;
        if (rsqrt) return 0x80000000 | (uint32_t)(rsqrt_estimate( (x >> 31 ? 0.5 : 0.25) + (x & (x >> 31 ? 0x7fffffff : 0x3fffffff)) / 4294967296.0 ) >> 21);
        return 0x80000000 | (uint32_t)(recip_estimate( 0.5 + (x & 0x7fffffff) / 4294967296.0 ) >> 21);
    }
    x = nftz( x );
    exp = (x >> 23) & 0xff;
    if (exp == 0xff && (x & 0x7fffff)) return 0x7fc00000;
    if (!(x & 0x7fffffff)) return sign | 0x7f800000;
    if (rsqrt)
    {
        if (sign) return 0x7fc00000;
        if (exp == 0xff) return 0;
        return ((380 - exp) / 2) << 23 | (uint32_t)(rsqrt_estimate( (exp & 1 ? 0.25 : 0.5) + (x & 0x7fffff) / (exp & 1 ? 33554432.0 : 16777216.0) ) >> 29);
    }
    if (exp >= 253) return sign;
    return sign | (253 - exp) << 23 | (uint32_t)(recip_estimate( 0.5 + (x & 0x7fffff) / 16777216.0 ) >> 29);
}

#define VD(a) ((((a) >> 22) & 1) << 4 | (((a) >> 12) & 15))
#define VN(a) ((((a) >> 7) & 1) << 4 | (((a) >> 16) & 15))
#define VM(a) ((((a) >> 5) & 1) << 4 | ((a) & 15))

static int neon_3same_float( struct arm_cpu *c, uint32_t a )
{
    unsigned u = (a >> 24) & 1, op = (a >> 21) & 1, opc = (a >> 8) & 15, b4 = (a >> 4) & 1, q = (a >> 6) & 1;
    unsigned d = VD( a ), n = VN( a ), m = VM( a ), count = 2 << q, i;
    vec vn, vm, vd, r;

    if ((a >> 20) & 1) return 0;   /* sz: double precision isn't in NEON */
    vload( c, &vn, n, q + 1 );
    vload( c, &vm, m, q + 1 );
    vload( c, &vd, d, q + 1 );
    r = vd;
    if (opc == 13 && !b4 && u && !op) goto pairwise;   /* VPADD */
    if (opc == 15 && !b4 && u) goto pairwise;          /* VPMAX, VPMIN */
    for (i = 0; i < count; i++)
    {
        uint32_t x = eget( &vn, i, 4 ), y = eget( &vm, i, 4 ), z = eget( &vd, i, 4 ), v;
        float fx = nf( x ), fy = nf( y );
        switch (opc << 2 | b4 << 1 | u)
        {
        case 12 << 2 | 2: v = nfma( z, op ? x ^ 0x80000000 : x, y ); break;            /* VFMA, VFMS */
        case 13 << 2: v = op ? nsub( x, y ) : nadd( x, y ); break;                     /* VADD, VSUB */
        case 13 << 2 | 1:                                                              /* VABD */
            if (!op) return 0;
            v = nsub( x, y ); if (v != 0x7fc00000) v &= 0x7fffffff; break;
        case 13 << 2 | 2: v = nmul( x, y ); v = op ? nsub( z, v ) : nadd( z, v ); break;   /* VMLA, VMLS */
        case 13 << 2 | 3: if (op) return 0; v = nmul( x, y ); break;                  /* VMUL */
        case 14 << 2: if (op) return 0; v = fx == fy ? ~0u : 0; break;                /* VCEQ */
        case 14 << 2 | 1: v = (op ? fx > fy : fx >= fy) ? ~0u : 0; break;             /* VCGE, VCGT */
        case 14 << 2 | 3:                                                               /* VACGE, VACGT */
            fx = __builtin_fabsf( fx ); fy = __builtin_fabsf( fy );
            v = (op ? fx > fy : fx >= fy) ? ~0u : 0; break;
        case 15 << 2: v = nmaxmin( x, y, !op ); break;                                 /* VMAX, VMIN */
        case 15 << 2 | 2: v = nstep( x, y, op ); break;                                /* VRECPS, VRSQRTS */
        default: return 0;
        }
        eset( &r, i, 4, v );
    }
    vstore( c, &r, d, q + 1 );
    return 1;

pairwise:
    if (q) return 0;
    for (i = 0; i < 2; i++)
    {
        const vec *src = i ? &vm : &vn;
        uint32_t x = eget( src, 0, 4 ), y = eget( src, 1, 4 );
        eset( &r, i, 4, opc == 13 ? nadd( x, y ) : nmaxmin( x, y, !op ) );
    }
    vstore( c, &r, d, 1 );
    return 1;
}

static uint64_t shift_reg( struct arm_cpu *c, uint64_t x, int8_t shift, unsigned es, int is_unsigned, int round )
{
    __int128 v = ext( x, es, is_unsigned );
    int s = shift;   /* -128 must negate to 128 */
    if (s >= 0) return s >= 8 * (int)es ? 0 : (uint64_t)(v << s) & emask( es );
    s = -s;
    if (s > 100) s = 100;
    if (round) v += (__int128)1 << (s - 1);
    return (uint64_t)(v >> s) & emask( es );
}

/* saturating shift by a signed amount (VQSHL, VQRSHL, VQSHLU): v is the extended operand, the result saturates
 * to the destination's signedness */
static uint64_t qshift( struct arm_cpu *c, __int128 v, int s, unsigned es, int dst_unsigned, int round )
{
    if (s >= 64) v = v > 0 ? (__int128)1 << 100 : v < 0 ? -((__int128)1 << 100) : 0;   /* saturates unless 0 */
    else if (s >= 0) v = v << s;
    else
    {
        s = -s > 100 ? 100 : -s;
        if (round) v += (__int128)1 << (s - 1);
        v >>= s;
    }
    return dst_unsigned ? sat_unsigned( c, v, es ) : sat_signed( c, v, es );
}

/* VQDMULH, VQRDMULH: the high half of twice the product, saturated */
static uint64_t qdmulh( struct arm_cpu *c, uint64_t x, uint64_t y, unsigned es, int round )
{
    __int128 p = 2 * (__int128)sxt( x, es ) * sxt( y, es );
    if (round) p += (__int128)1 << (8 * es - 1);
    return sat_signed( c, p >> (8 * es), es );
}

/* VQDMULL, VQDMLAL, VQDMLSL: twice the product, saturated to the double width, then accumulated with saturation */
static uint64_t qdmlal( struct arm_cpu *c, uint64_t acc, uint64_t x, uint64_t y, unsigned es, int op )
{
    int64_t p = sxt( sat_signed( c, 2 * (__int128)sxt( x, es ) * sxt( y, es ), 2 * es ), 2 * es );
    __int128 z = sxt( acc, 2 * es );
    if (op == 0) return (uint64_t)p & emask( 2 * es );
    return sat_signed( c, op > 0 ? z + p : z - p, 2 * es );
}

static uint8_t pmul8( uint8_t x, uint8_t y )
{
    uint8_t r = 0;
    unsigned i;
    for (i = 0; i < 8; i++) if (y & (1u << i)) r ^= x << i;
    return r;
}

static int neon_3same( struct arm_cpu *c, uint32_t a )
{
    unsigned u = (a >> 24) & 1, size = (a >> 20) & 3, opc = (a >> 8) & 15, b4 = (a >> 4) & 1, q = (a >> 6) & 1;
    unsigned d = VD( a ), n = VN( a ), m = VM( a ), es = 1u << size, count, i;
    vec vn, vm, vd, r;

    if (q && ((d | n | m) & 1)) return 0;
    if (opc >= 13 || (opc == 12 && b4 && !u)) return neon_3same_float( c, a );
    vload( c, &vn, n, q + 1 );
    vload( c, &vm, m, q + 1 );
    vload( c, &vd, d, q + 1 );
    if (opc == 1 && b4)  /* logic: size is the operation */
    {
        for (i = 0; i <= q; i++)
        {
            uint64_t x = vn.q[i], y = vm.q[i], z = vd.q[i];
            switch (u << 2 | size)
            {
            case 0: z = x & y; break;                       /* VAND */
            case 1: z = x & ~y; break;                      /* VBIC */
            case 2: z = x | y; break;                       /* VORR, VMOV */
            case 3: z = x | ~y; break;                      /* VORN */
            case 4: z = x ^ y; break;                       /* VEOR */
            case 5: z = (z & x) | (~z & y); break;          /* VBSL */
            case 6: z = (x & y) | (z & ~y); break;          /* VBIT */
            case 7: z = (z & y) | (x & ~y); break;          /* VBIF */
            }
            vd.q[i] = z;
        }
        vstore( c, &vd, d, q + 1 );
        return 1;
    }
    if (size == 3 && !(opc == 0 && b4) && !(opc == 2 && b4) && opc != 4 && opc != 5 && !(opc == 8 && !b4)) return 0;
    if ((opc == 10 || (opc == 11 && b4)) && q) return 0;   /* pairwise: doubleword only */
    count = 8 * (q + 1) / es;
    r = vd;
    if (opc == 10 || (opc == 11 && b4))
    {
        if (opc == 11 && u) return 0;
        for (i = 0; i < count; i++)
        {
            const vec *src = i < count / 2 ? &vn : &vm;
            unsigned j = (i % (count / 2)) * 2;
            __int128 x = ext( eget( src, j, es ), es, u ), y = ext( eget( src, j + 1, es ), es, u ), v;
            if (opc == 11) v = x + y;
            else v = (x > y) == !b4 ? x : y;
            eset( &r, i, es, (uint64_t)v & emask( es ) );
        }
        vstore( c, &r, d, 1 );
        return 1;
    }
    for (i = 0; i < count; i++)
    {
        uint64_t xr = eget( &vn, i, es ), yr = eget( &vm, i, es ), zr = eget( &vd, i, es ), v;
        __int128 x = ext( xr, es, u ), y = ext( yr, es, u ), t;
        switch (opc << 1 | b4)
        {
        case 0: v = (uint64_t)((x + y) >> 1); break;                       /* VHADD */
        case 1: v = u ? sat_unsigned( c, x + y, es ) : sat_signed( c, x + y, es ); break;   /* VQADD */
        case 2: v = (uint64_t)((x + y + 1) >> 1); break;                   /* VRHADD */
        case 4: v = (uint64_t)((x - y) >> 1); break;                       /* VHSUB */
        case 5: v = u ? sat_unsigned( c, x - y, es ) : sat_signed( c, x - y, es ); break;   /* VQSUB */
        case 6: v = x > y ? ~0ull : 0; break;                              /* VCGT */
        case 7: v = x >= y ? ~0ull : 0; break;                             /* VCGE */
        case 8: v = shift_reg( c, yr, (int8_t)xr, es, u, 0 ); break;       /* VSHL (register): Vm shifted by Vn */
        case 10: v = shift_reg( c, yr, (int8_t)xr, es, u, 1 ); break;      /* VRSHL */
        case 12: v = (uint64_t)(x > y ? x : y); break;                     /* VMAX */
        case 13: v = (uint64_t)(x < y ? x : y); break;                     /* VMIN */
        case 14: t = x - y; v = (uint64_t)(t < 0 ? -t : t); break;         /* VABD */
        case 15: t = x - y; v = zr + (uint64_t)(t < 0 ? -t : t); break;    /* VABA */
        case 16: v = u ? xr - yr : xr + yr; break;                         /* VADD, VSUB */
        case 17: v = u ? ((xr ^ yr) & emask( es ) ? 0 : ~0ull) : (xr & yr & emask( es ) ? ~0ull : 0); break;  /* VCEQ, VTST */
        case 18: v = u ? zr - xr * yr : zr + xr * yr; break;               /* VMLA, VMLS */
        case 19:                                                           /* VMUL, VMUL.P8 */
            if (u && size) return 0;
            v = u ? pmul8( xr, yr ) : xr * yr; break;
        case 9: v = qshift( c, y, (int8_t)xr, es, u, 0 ); break;          /* VQSHL (register) */
        case 11: v = qshift( c, y, (int8_t)xr, es, u, 1 ); break;         /* VQRSHL */
        case 22:                                                           /* VQDMULH, VQRDMULH */
            if (size == 0) return 0;
            v = qdmulh( c, xr, yr, es, u ); break;
        default: return 0;
        }
        eset( &r, i, es, v & emask( es ) );
    }
    vstore( c, &r, d, q + 1 );
    return 1;
}

static int neon_modimm( struct arm_cpu *c, uint32_t a )
{
    unsigned cmode = (a >> 8) & 15, op = (a >> 5) & 1, q = (a >> 6) & 1, d = VD( a ), i;
    uint32_t imm8 = ((a >> 24) & 1) << 7 | ((a >> 16) & 7) << 4 | (a & 15), imm32 = 0;
    uint64_t imm64;
    vec v;

    if (q && (d & 1)) return 0;
    switch (cmode >> 1)
    {
    case 0: case 1: case 2: case 3: imm32 = imm8 << (8 * (cmode >> 1)); break;
    case 4: case 5: imm32 = (imm8 << (8 * ((cmode >> 1) & 1))) * 0x00010001u; break;
    case 6: imm32 = (cmode & 1) ? (imm8 << 16) | 0xffff : (imm8 << 8) | 0xff; break;
    }
    if (cmode == 14)
    {
        if (op) for (imm64 = 0, i = 0; i < 8; i++) { if (imm8 & (1u << i)) imm64 |= 0xffull << (8 * i); }
        else imm64 = imm8 * 0x0101010101010101ull;
    }
    else if (cmode == 15)
    {
        if (op) return 0;
        imm32 = (imm8 & 0x80) << 24 | ((imm8 & 0x40) ? 0x3e000000 : 0x40000000) | (imm8 & 0x3f) << 19;
        imm64 = imm32 * 0x100000001ull;
    }
    else imm64 = imm32 * 0x100000001ull;
    vload( c, &v, d, q + 1 );
    for (i = 0; i <= q; i++)
    {
        if (cmode == 14 || cmode == 15 || (cmode & 1) == 0 || cmode >= 12)
            v.q[i] = (op && cmode != 14) ? ~imm64 : imm64;              /* VMOV, VMVN */
        else v.q[i] = op ? v.q[i] & ~imm64 : v.q[i] | imm64;            /* VBIC, VORR */
    }
    vstore( c, &v, d, q + 1 );
    return 1;
}

static int neon_shift( struct arm_cpu *c, uint32_t a )
{
    unsigned u = (a >> 24) & 1, l = (a >> 7) & 1, imm6 = (a >> 16) & 63, opc = (a >> 8) & 15, q = (a >> 6) & 1;
    unsigned d = VD( a ), m = VM( a ), es, right, left, count, i;
    vec vm, vd, r;

    if (l) { es = 8; right = 64 - imm6; left = imm6; }
    else if (imm6 & 32) { es = 4; right = 64 - imm6; left = imm6 - 32; }
    else if (imm6 & 16) { es = 2; right = 32 - imm6; left = imm6 - 16; }
    else { es = 1; right = 16 - imm6; left = imm6 - 8; }
    if (opc == 9)   /* VQSHRN, VQRSHRN */
    {
        if (l || (m & 1)) return 0;
        vload( c, &vm, m, 2 );
        for (i = 0; i < 8 / es; i++)
        {
            __int128 x = ext( eget( &vm, i, 2 * es ), 2 * es, u );
            if (q) x += (__int128)1 << (right - 1);
            x >>= right;
            eset( &r, i, es, u ? sat_unsigned( c, x, es ) : sat_signed( c, x, es ) );
        }
        vstore( c, &r, d, 1 );
        return 1;
    }
    if (opc >= 14)   /* VCVT between single precision and 32-bit fixed point: 64 - imm6 fraction bits */
    {
        double scale;
        if (l || !(imm6 & 32) || (q && ((d | m) & 1))) return 0;
        scale = __builtin_ldexp( 1.0, 64 - imm6 );
        vload( c, &vm, m, q + 1 );
        for (i = 0; i < 2 * (q + 1); i++)
        {
            uint32_t x = eget( &vm, i, 4 );
            eset( &r, i, 4, opc == 14 ? nres( (u ? (double)x : (double)(int32_t)x) / scale )
                                       : fp_to_int( c, (double)nf( x ) * scale, !u, 1 ) );
        }
        vstore( c, &r, d, q + 1 );
        return 1;
    }
    if (opc == 8 || opc == 10)   /* narrowing and lengthening: no Q bit */
    {
        if (l) return 0;
        if (opc == 8)   /* VSHRN, VRSHRN, VQSHRUN, VQRSHRUN: Vd = Vm (twice as wide) shifted right */
        {
            if (m & 1) return 0;
            vload( c, &vm, m, 2 );
            for (i = 0; i < 8 / es; i++)
            {
                __int128 x = ext( eget( &vm, i, 2 * es ), 2 * es, !u );
                if (q) x += (__int128)1 << (right - 1);
                x >>= right;
                eset( &r, i, es, u ? sat_unsigned( c, x, es ) : (uint64_t)x & emask( es ) );
            }
            vstore( c, &r, d, 1 );
            return 1;
        }
        if (q || (d & 1)) return 0;
        /* VSHLL, VMOVL: Vd (twice as wide) = Vm extended and shifted left; imm6 gives the source size */
        vload( c, &vm, m, 1 );
        for (i = 0; i < 8 / es; i++)
            eset( &r, i, 2 * es, (uint64_t)(ext( eget( &vm, i, es ), es, u ) << left) & emask( 2 * es ) );
        vstore( c, &r, d, 2 );
        return 1;
    }
    if (q && ((d | m) & 1)) return 0;
    vload( c, &vm, m, q + 1 );
    vload( c, &vd, d, q + 1 );
    r = vd;
    count = 8 * (q + 1) / es;
    for (i = 0; i < count; i++)
    {
        uint64_t xr = eget( &vm, i, es ), zr = eget( &vd, i, es ), v, mask = emask( es );
        __int128 x = ext( xr, es, u );
        switch (opc)
        {
        case 0: case 1: case 2: case 3:   /* VSHR, VSRA, VRSHR, VRSRA */
            if (opc & 2) x += (__int128)1 << (right - 1);
            v = (uint64_t)(x >> right);
            if (opc & 1) v += zr;
            break;
        case 4:   /* VSRI */
            if (!u) return 0;
            v = (zr & ~lsr64( mask, right )) | lsr64( xr & mask, right );
            break;
        case 5:   /* VSHL, VSLI */
            v = u ? (zr & ~lsl64( mask, left )) | lsl64( xr, left ) : lsl64( xr, left );
            break;
        case 6:   /* VQSHLU: signed to unsigned */
            if (!u) return 0;
            v = qshift( c, sxt( xr, es ), left, es, 1, 0 ); break;
        case 7:   /* VQSHL (immediate) */
            v = qshift( c, x, left, es, u, 0 ); break;
        default: return 0;
        }
        eset( &r, i, es, v & mask );
    }
    vstore( c, &r, d, q + 1 );
    return 1;
}

static int neon_3diff( struct arm_cpu *c, uint32_t a )
{
    unsigned u = (a >> 24) & 1, size = (a >> 20) & 3, opc = (a >> 8) & 15;
    unsigned d = VD( a ), n = VN( a ), m = VM( a ), es = 1u << size, count = 8 / es, i;
    vec vn, vm, vd, r;

    memset( &r, 0, sizeof(r) );
    if (opc == 4 || opc == 6)   /* VADDHN, VRADDHN, VSUBHN, VRSUBHN: Vd = high halves of wide Vn +- Vm */
    {
        if ((n | m) & 1) return 0;
        vload( c, &vn, n, 2 );
        vload( c, &vm, m, 2 );
        for (i = 0; i < count; i++)
        {
            uint64_t x = eget( &vn, i, 2 * es ), y = eget( &vm, i, 2 * es ), v = opc == 4 ? x + y : x - y;
            if (u) v += 1ull << (8 * es - 1);
            eset( &r, i, es, (v >> (8 * es)) & emask( es ) );
        }
        vstore( c, &r, d, 1 );
        return 1;
    }
    if (d & 1) return 0;
    if ((opc == 1 || opc == 3) && (n & 1)) return 0;
    vload( c, &vn, n, (opc == 1 || opc == 3) ? 2 : 1 );
    vload( c, &vm, m, 1 );
    vload( c, &vd, d, 2 );
    for (i = 0; i < count; i++)
    {
        __int128 x = (opc == 1 || opc == 3) ? ext( eget( &vn, i, 2 * es ), 2 * es, u ) : ext( eget( &vn, i, es ), es, u );
        __int128 y = ext( eget( &vm, i, es ), es, u ), z = (__int128)eget( &vd, i, 2 * es ), t;
        uint64_t v;
        switch (opc)
        {
        case 0: case 1: v = (uint64_t)(x + y); break;                   /* VADDL, VADDW */
        case 2: case 3: v = (uint64_t)(x - y); break;                   /* VSUBL, VSUBW */
        case 5: t = x - y; v = (uint64_t)(z + (t < 0 ? -t : t)); break; /* VABAL */
        case 7: t = x - y; v = (uint64_t)(t < 0 ? -t : t); break;       /* VABDL */
        case 8: v = (uint64_t)(z + x * y); break;                       /* VMLAL */
        case 10: v = (uint64_t)(z - x * y); break;                      /* VMLSL */
        case 12: v = (uint64_t)(x * y); break;                          /* VMULL */
        case 14:                                                        /* VMULL.P8 */
        {
            uint16_t p = 0;
            unsigned k;
            if (u || size) return 0;
            for (k = 0; k < 8; k++) if (y & (1u << k)) p ^= (uint16_t)((x & 0xff) << k);
            v = p;
            break;
        }
        case 9: case 11: case 13:                                       /* VQDMLAL, VQDMLSL, VQDMULL */
            if (u || !size) return 0;
            v = qdmlal( c, (uint64_t)z, (uint64_t)x, (uint64_t)y, es, opc == 9 ? 1 : opc == 11 ? -1 : 0 ); break;
        default: return 0;
        }
        eset( &r, i, 2 * es, v & emask( 2 * es ) );
    }
    vstore( c, &r, d, 2 );
    return 1;
}

static int neon_scalar( struct arm_cpu *c, uint32_t a )
{
    unsigned qu = (a >> 24) & 1, size = (a >> 20) & 3, opc = (a >> 8) & 15, d = VD( a ), n = VN( a );
    unsigned es = 1u << size, vm, index, i, count;
    int is_float = opc == 1 || opc == 5 || opc == 9, is_long = opc == 2 || opc == 3 || opc == 6 || opc == 7 || opc == 10 || opc == 11;
    uint64_t s;
    vec vn, vd, tmp, r;

    if (size == 0 || (is_float && size != 2)) return 0;
    if (!is_float && !is_long && opc != 0 && opc != 4 && opc != 8 && opc != 12 && opc != 13) return 0;
    if (is_long && (opc & 1) && qu) return 0;   /* VQDMLAL, VQDMLSL, VQDMULL are signed only */
    if (size == 1) { vm = a & 7; index = ((a >> 5) & 1) << 1 | ((a >> 3) & 1); }
    else { vm = a & 15; index = (a >> 5) & 1; }
    vload( c, &tmp, vm, 1 );
    s = eget( &tmp, index, es );
    if (is_long)
    {
        if (d & 1) return 0;
        vload( c, &vn, n, 1 );
        vload( c, &vd, d, 2 );
        for (i = 0; i < 8 / es; i++)
        {
            __int128 p = ext( eget( &vn, i, es ), es, qu ) * ext( s, es, qu ), z = eget( &vd, i, 2 * es );
            uint64_t v = (uint64_t)(opc == 10 ? p : opc == 2 ? z + p : z - p);
            if (opc & 1) v = qdmlal( c, (uint64_t)z, eget( &vn, i, es ), s, es, opc == 3 ? 1 : opc == 7 ? -1 : 0 );
            eset( &r, i, 2 * es, v & emask( 2 * es ) );
        }
        vstore( c, &r, d, 2 );
        return 1;
    }
    if (qu && ((d | n) & 1)) return 0;
    vload( c, &vn, n, qu + 1 );
    vload( c, &vd, d, qu + 1 );
    count = 8 * (qu + 1) / es;
    r = vd;
    for (i = 0; i < count; i++)
    {
        uint64_t x = eget( &vn, i, es ), z = eget( &vd, i, es ), v;
        if (is_float)
        {
            v = nmul( x, s );
            if (opc == 1) v = nadd( z, v );
            else if (opc == 5) v = nsub( z, v );
        }
        else if (opc >= 12) v = qdmulh( c, x, s, es, opc == 13 );
        else v = opc == 8 ? x * s : opc == 0 ? z + x * s : z - x * s;
        eset( &r, i, es, v & emask( es ) );
    }
    vstore( c, &r, d, qu + 1 );
    return 1;
}

/* IEEE half <-> single (no _Float16 on every compiler): exact one way, rounded to nearest even the other */
static uint32_t half_to_single( uint32_t h )
{
    uint32_t sign = (h & 0x8000) << 16, e = (h >> 10) & 0x1f, m = h & 0x3ff;

    if (e == 0x1f) return sign | 0x7f800000 | (m << 13);
    if (e) return sign | ((e + 112) << 23) | (m << 13);
    if (!m) return sign;
    e = 113;
    while (!(m & 0x400)) { m <<= 1; e--; }
    return sign | (e << 23) | ((m & 0x3ff) << 13);
}

static uint32_t single_to_half( uint32_t x, unsigned rmode )   /* rmode: FPSCR.RMode (0 nearest, 1 +inf, 2 -inf, 3 zero) */
{
    uint32_t sign = (x >> 16) & 0x8000, m = x & 0x7fffff, shift, rest, half;
    int e = (x >> 23) & 0xff, up;

    if (e == 0xff) return sign | 0x7c00 | (m ? 0x200 | (m >> 13) : 0);
    e -= 112;
    if (e >= 0x1f)   /* overflow: infinity, or the largest finite half when rounding toward zero */
        return sign | ((rmode == 3 || rmode == (sign ? 1 : 2)) ? 0x7bff : 0x7c00);
    if (e <= 0)   /* a subnormal half, or zero */
    {
        if (e < -10)
        {
            if (!m && e == -112) return sign;   /* zero */
            return sign | (rmode == (sign ? 2 : 1));   /* below half the smallest subnormal */
        }
        m |= 0x800000;
        shift = 14 - e;
    }
    else shift = 13;
    rest = m & ((1u << shift) - 1);
    half = 1u << (shift - 1);
    m >>= shift;
    switch (rmode)
    {
    case 0: up = rest > half || (rest == half && (m & 1)); break;
    case 1: up = rest && !sign; break;
    case 2: up = rest && sign; break;
    default: up = 0; break;
    }
    m += up;
    if (e <= 0) return sign | m;   /* rounding up into the smallest normal carries into the exponent bits */
    return sign + (((uint32_t)e << 10) + m);   /* a carry out of the mantissa raises the exponent (to infinity at most) */
}

static int neon_misc( struct arm_cpu *c, uint32_t a )
{
    unsigned size = (a >> 18) & 3, opa = (a >> 16) & 3, opb = (a >> 6) & 31, q = (a >> 6) & 1;
    unsigned d = VD( a ), m = VM( a ), es = 1u << size, count, i, j;
    vec vm, vd, r;

    if (opa == 2 && (opb >> 1) >= 4)   /* VMOVN, VQMOVN, VQMOVUN, VSHLL (maximum shift): fixed register widths */
    {
        if (size == 3) return 0;
        if ((opb >> 2) == 2)
        {
            if (m & 1) return 0;
            vload( c, &vm, m, 2 );
            memset( &r, 0, sizeof(r) );
            for (i = 0; i < 8 / es; i++)
            {
                uint64_t x = eget( &vm, i, 2 * es ), v;
                switch (opb & 3)
                {
                case 0: v = x & emask( es ); break;                                         /* VMOVN */
                case 1: v = sat_unsigned( c, sxt( x, 2 * es ), es ); break;                 /* VQMOVUN */
                case 2: v = sat_signed( c, sxt( x, 2 * es ), es ); break;                   /* VQMOVN.S */
                default: v = sat_unsigned( c, x & emask( 2 * es ), es ); break;             /* VQMOVN.U */
                }
                eset( &r, i, es, v );
            }
            vstore( c, &r, d, 1 );
            return 1;
        }
        if (opb == 12)   /* VSHLL by the element size */
        {
            if (d & 1) return 0;
            vload( c, &vm, m, 1 );
            for (i = 0; i < 8 / es; i++)
                eset( &r, i, 2 * es, (eget( &vm, i, es ) << (8 * es)) & emask( 2 * es ) );
            vstore( c, &r, d, 2 );
            return 1;
        }
        if ((opb & 0x1b) == 0x18 && size == 1)   /* VCVT between half and single precision (IEEE half) */
        {
            if (opb & 4)   /* F32 <- F16: Vd is a quadword */
            {
                if (d & 1) return 0;
                vload( c, &vm, m, 1 );
                for (i = 0; i < 4; i++)
                {
                    uint32_t x = half_to_single( eget( &vm, i, 2 ) );
                    eset( &r, i, 4, (x & 0x7fffffff) > 0x7f800000 ? 0x7fc00000 : x );
                }
                vstore( c, &r, d, 2 );
            }
            else   /* F16 <- F32 */
            {
                if (m & 1) return 0;
                vload( c, &vm, m, 2 );
                for (i = 0; i < 4; i++)
                {
                    float f = nf( eget( &vm, i, 4 ) );
                    uint32_t x;
                    memcpy( &x, &f, 4 );
                    eset( &r, i, 2, f != f ? 0x7e00 : single_to_half( x, 0 ) );
                }
                vstore( c, &r, d, 1 );
            }
            return 1;
        }
        return 0;
    }
    if (q && ((d | m) & 1)) return 0;
    vload( c, &vm, m, q + 1 );
    vload( c, &vd, d, q + 1 );
    count = 8 * (q + 1) / es;
    r = vd;
    if (opa == 2)   /* VSWP, VTRN, VUZP, VZIP: both registers change */
    {
        vec rd = vd, rm = vm;
        unsigned op = opb >> 1;
        if (size == 3 || (op == 0 && size)) return 0;
        if (op == 0) { rd = vm; rm = vd; }
        else if (op == 1)
        {
            for (i = 0; i + 1 < count; i += 2)
            {
                eset( &rd, i + 1, es, eget( &vm, i, es ) );
                eset( &rm, i, es, eget( &vd, i + 1, es ) );
            }
        }
        else
        {
            vec all;   /* Vd's elements then Vm's */
            if (!q && size == 2) return 0;
            memcpy( all.b, vd.b, 8 * (q + 1) );
            memcpy( all.b + 8 * (q + 1), vm.b, 8 * (q + 1) );
            for (i = 0; i < count; i++)
            {
                if (op == 2)   /* VUZP: Vd gets the even elements, Vm the odd ones */
                {
                    eset( &rd, i, es, eget( &all, 2 * i, es ) );
                    eset( &rm, i, es, eget( &all, 2 * i + 1, es ) );
                }
                else   /* VZIP: Vd's and Vm's elements alternately, the first half into Vd */
                {
                    j = i / 2;
                    eset( &rd, i, es, eget( i & 1 ? &vm : &vd, j, es ) );
                    eset( &rm, i, es, eget( i & 1 ? &vm : &vd, j + count / 2, es ) );
                }
            }
        }
        vstore( c, &rd, d, q + 1 );
        vstore( c, &rm, m, q + 1 );
        return 1;
    }
    if (opa == 3)   /* VCVT between single precision and 32-bit integers */
    {
        unsigned op = (a >> 7) & 3;
        if (size != 2) return 0;
        if ((opb >> 3) == 2)   /* VRECPE, VRSQRTE */
        {
            for (i = 0; i < count; i++) eset( &r, i, 4, neon_estimate( eget( &vm, i, 4 ), (opb >> 2) & 1, (opb >> 1) & 1 ) );
            vstore( c, &r, d, q + 1 );
            return 1;
        }
        if ((opb >> 3) != 3) return 0;
        for (i = 0; i < count; i++)
        {
            uint32_t x = eget( &vm, i, 4 ), v;
            switch (op)
            {
            case 0: v = nres( (double)(int32_t)x ); break;
            case 1: v = nres( (double)x ); break;
            default: v = fp_to_int( c, nf( x ), op == 2, 1 ); break;
            }
            eset( &r, i, 4, v );
        }
        vstore( c, &r, d, q + 1 );
        return 1;
    }
    if (opa == 1)   /* comparisons with zero, VABS, VNEG */
    {
        unsigned f = (opb >> 4) & 1, op = (opb >> 1) & 7;
        if (size == 3 || (f && size != 2) || op == 5) return 0;
        for (i = 0; i < count; i++)
        {
            uint64_t xr = eget( &vm, i, es ), v;
            if (f)
            {
                float x = nf( xr );
                switch (op)
                {
                case 0: v = x > 0; break;
                case 1: v = x >= 0; break;
                case 2: v = x == 0; break;
                case 3: v = x <= 0; break;
                case 4: v = x < 0; break;
                case 6: v = xr & 0x7fffffff; break;
                default: v = xr ^ 0x80000000; break;
                }
                if (op < 5) v = v ? ~0ull : 0;
            }
            else
            {
                int64_t x = sxt( xr, es );
                switch (op)
                {
                case 0: v = x > 0 ? ~0ull : 0; break;
                case 1: v = x >= 0 ? ~0ull : 0; break;
                case 2: v = x == 0 ? ~0ull : 0; break;
                case 3: v = x <= 0 ? ~0ull : 0; break;
                case 4: v = x < 0 ? ~0ull : 0; break;
                case 6: v = (uint64_t)(x < 0 ? -x : x); break;
                default: v = (uint64_t)-x; break;
                }
            }
            eset( &r, i, es, v & emask( es ) );
        }
        vstore( c, &r, d, q + 1 );
        return 1;
    }
    switch (opb >> 1)   /* opa 0 */
    {
    case 0: case 1: case 2:   /* VREV64, VREV32, VREV16: reverse the elements in each 64/32/16-bit group */
    {
        unsigned group = 8 >> (opb >> 1), per = group / es;
        if (es >= group) return 0;
        for (i = 0; i < count; i++) eset( &r, i, es, eget( &vm, (i / per) * per + (per - 1 - i % per), es ) );
        break;
    }
    case 4: case 5: case 12: case 13:   /* VPADDL, VPADAL: pairs added into elements twice as wide */
    {
        unsigned uns = (opb >> 1) & 1, acc = (opb >> 1) >= 12;
        if (size == 3) return 0;
        for (i = 0; i < count / 2; i++)
        {
            __int128 v = ext( eget( &vm, 2 * i, es ), es, uns ) + ext( eget( &vm, 2 * i + 1, es ), es, uns );
            if (acc) v += eget( &vd, i, 2 * es );
            eset( &r, i, 2 * es, (uint64_t)v & emask( 2 * es ) );
        }
        break;
    }
    case 8: case 9:   /* VCLS, VCLZ */
        if (size == 3) return 0;
        for (i = 0; i < count; i++)
        {
            uint64_t x = eget( &vm, i, es ), v = 0;
            if ((opb >> 1) == 8 && (x >> (8 * es - 1)) & 1) x = ~x & emask( es );
            for (j = 8 * es; j-- > 0 && !((x >> j) & 1);) v++;
            if ((opb >> 1) == 8) v--;
            eset( &r, i, es, v );
        }
        break;
    case 10:   /* VCNT */
        if (size) return 0;
        for (i = 0; i < count; i++) eset( &r, i, 1, __builtin_popcount( eget( &vm, i, 1 ) ) );
        break;
    case 11:   /* VMVN */
        if (size) return 0;
        for (i = 0; i <= q; i++) r.q[i] = ~vm.q[i];
        break;
    case 14: case 15:   /* VQABS, VQNEG */
        if (size == 3) return 0;
        for (i = 0; i < count; i++)
        {
            __int128 x = sxt( eget( &vm, i, es ), es );
            eset( &r, i, es, sat_signed( c, (opb >> 1) == 14 ? (x < 0 ? -x : x) : -x, es ) );
        }
        break;
    default: return 0;
    }
    vstore( c, &r, d, q + 1 );
    return 1;
}

static int neon_dp( struct exec *e, unsigned h1, unsigned h2 )
{
    struct arm_cpu *c = e->cpu;
    uint32_t a = ((h1 >> 12) & 1) << 24 | (h1 & 0xff) << 16 | h2;
    unsigned big = (a >> 23) & 1, size = (a >> 20) & 3, opb = (a >> 8) & 15, opc = (a >> 4) & 15, u = (a >> 24) & 1;
    int ok;

    if (!big) ok = neon_3same( c, a );
    else if (opc & 1) ok = (!(opc & 8) && !((a >> 19) & 7)) ? neon_modimm( c, a ) : neon_shift( c, a );
    else if (size != 3) ok = (opc & 4) ? neon_scalar( c, a ) : neon_3diff( c, a );
    else if (!u)   /* VEXT */
    {
        unsigned q = (a >> 6) & 1, d = VD( a ), n = VN( a ), m = VM( a ), imm = (a >> 8) & 15, bytes = 8 * (q + 1), i;
        vec vn, vm, r;
        ok = !(q && ((d | n | m) & 1)) && !(!q && imm > 7);
        if (ok)
        {
            vload( c, &vn, n, q + 1 );
            vload( c, &vm, m, q + 1 );
            for (i = 0; i < bytes; i++) r.b[i] = i + imm < bytes ? vn.b[i + imm] : vm.b[i + imm - bytes];
            vstore( c, &r, d, q + 1 );
        }
    }
    else if (!(opb & 8)) ok = neon_misc( c, a );
    else if ((opb & 12) == 8)   /* VTBL, VTBX */
    {
        unsigned len = ((a >> 8) & 3) + 1, d = VD( a ), n = VN( a ), m = VM( a ), tbx = (a >> 6) & 1, i;
        vec table, vm, vd;
        ok = n + len <= 32;
        if (ok)
        {
            memcpy( table.b, &c->vfp.d[n], 8 * len );
            vload( c, &vm, m, 1 );
            vload( c, &vd, d, 1 );
            for (i = 0; i < 8; i++)
                if (vm.b[i] < 8 * len) vd.b[i] = table.b[vm.b[i]];
                else if (!tbx) vd.b[i] = 0;
            vstore( c, &vd, d, 1 );
        }
    }
    else if (opb == 12 && !(opc & 8))   /* VDUP (scalar) */
    {
        unsigned imm4 = (a >> 16) & 15, q = (a >> 6) & 1, d = VD( a ), m = VM( a ), es, index, i;
        vec vm, r;
        if (imm4 & 1) { es = 1; index = imm4 >> 1; }
        else if (imm4 & 2) { es = 2; index = imm4 >> 2; }
        else if (imm4 & 4) { es = 4; index = imm4 >> 3; }
        else es = 0;
        ok = es && !(q && (d & 1));
        if (ok)
        {
            vload( c, &vm, m, 1 );
            for (i = 0; i < 8 * (q + 1) / es; i++) eset( &r, i, es, eget( &vm, index, es ) );
            vstore( c, &r, d, q + 1 );
        }
    }
    else ok = 0;
    return ok ? 1 : udf( e, (h1 << 16) | h2 );
}

static int exec32( struct exec *e, unsigned h1, unsigned h2 )
{
    struct arm_cpu *c = e->cpu;
    uint32_t carry, b;

    switch ((h1 >> 11) & 3)
    {
    case 1:
        if ((h1 & 0x0600) == 0x0000)
        {
            if (!(h1 & 0x40))  /* load/store multiple */
            {
                unsigned op = (h1 >> 7) & 3, rn = h1 & 15, list = h2, wb = (h1 >> 5) & 1, n = popcount( h2 );
                uint32_t addr, end;
                if (op == 0 || op == 3 || (list & 0x2000)) return udf( e, (h1 << 16) | h2 );
                if (op == 1) { addr = c->r[rn]; end = addr + 4 * n; }
                else { addr = c->r[rn] - 4 * n; end = addr; }
                if (h1 & 0x10)
                {
                    if (wb && !(list & (1u << rn))) c->r[rn] = end;
                    if ((list & 0x8000) && e->in_it && !e->last_in_it) return udf( e, (h1 << 16) | h2 );
                    load_multiple( e, addr, list );
                }
                else
                {
                    if (list & 0x8000) return udf( e, (h1 << 16) | h2 );
                    store_multiple( e, addr, list );
                    if (wb) c->r[rn] = end;
                }
                return 1;
            }
            return ldst_dual_excl( e, h1, h2 );
        }
        if ((h1 & 0x0600) == 0x0200)  /* data processing (shifted register) */
        {
            unsigned op = (h1 >> 5) & 15, s = (h1 >> 4) & 1, rn = h1 & 15, rd = (h2 >> 8) & 15, t, amt;
            int write = 1;
            decode_imm_shift( (h2 >> 4) & 3, ((h2 >> 10) & 0x1c) | ((h2 >> 6) & 3), &t, &amt );
            b = shift_c( c->r[h2 & 15], t, amt, c->c, &carry );
            if (op == 6)  /* PKHBT, PKHTB */
            {
                if (s) return udf( e, (h1 << 16) | h2 );
                c->r[rd] = (h2 & 0x20) ? (c->r[rn] & 0xffff0000) | (b & 0xffff) : (c->r[rn] & 0xffff) | (b & 0xffff0000);
                return 1;
            }
            if (rd == 15 && s && (op == DP_AND || op == DP_EOR || op == DP_ADD || op == DP_SUB)) write = 0;
            if (rn == 15 && op == DP_ORR) op = DP_MOV;
            else if (rn == 15 && op == DP_ORN) op = DP_MVN;
            if (!dp( e, op, s, write, rd, c->r[rn], b, carry )) return udf( e, (h1 << 16) | h2 );
            return 1;
        }
        if ((h1 & 0xff00) == 0xef00) return neon_dp( e, h1, h2 );
        if ((h1 & 0x0c00) == 0x0c00) return vfp( e, h1, h2 );
        return udf( e, (h1 << 16) | h2 );
    case 2:
        if (h2 & 0x8000) return branch_misc( e, h1, h2 );
        if (!(h1 & 0x200))  /* data processing (modified immediate) */
        {
            unsigned op = (h1 >> 5) & 15, s = (h1 >> 4) & 1, rn = h1 & 15, rd = (h2 >> 8) & 15;
            unsigned imm12 = ((h1 >> 10) & 1) << 11 | ((h2 >> 12) & 7) << 8 | (h2 & 0xff);
            int write = 1;
            b = thumb_expand_imm_c( imm12, c->c, &carry );
            if (rd == 15 && s && (op == DP_AND || op == DP_EOR || op == DP_ADD || op == DP_SUB)) write = 0;
            if (rn == 15 && op == DP_ORR) op = DP_MOV;
            else if (rn == 15 && op == DP_ORN) op = DP_MVN;
            if (!dp( e, op, s, write, rd, c->r[rn], b, carry )) return udf( e, (h1 << 16) | h2 );
            return 1;
        }
        return plain_imm( e, h1, h2 );
    case 3:
        if ((h1 & 0xff10) == 0xf900) return neon_ldst( e, h1, h2 );
        if ((h1 & 0xff00) == 0xff00) return neon_dp( e, h1, h2 );
        if ((h1 & 0x0e00) == 0x0800) return ldst_single( e, h1, h2 );
        if ((h1 & 0x0f00) == 0x0a00) return dp_reg( e, h1, h2 );
        if ((h1 & 0x0f80) == 0x0b00) return multiply( e, h1, h2 );
        if ((h1 & 0x0f80) == 0x0b80) return long_multiply( e, h1, h2 );
        return udf( e, (h1 << 16) | h2 );  /* other coprocessor instructions */
    }
    return udf( e, (h1 << 16) | h2 );
}

enum arm_stop arm_run( struct arm_cpu *c, uint64_t max_steps )
{
    struct exec e;
    uint64_t end = c->steps + max_steps;

    e.cpu = c;
    c->stop = ARM_RUNNING;
    while (c->stop == ARM_RUNNING)
    {
        unsigned h1, h2 = 0, len;
        int ret;

        if (c->steps >= end) { c->stop = ARM_STOP_LIMIT; break; }
        if (!c->thumb) { c->stop = ARM_STOP_ARMMODE; break; }
        c->steps++;
        e.pc = c->r[15];
        h1 = rd16( e.pc );
        len = (h1 >> 11) >= 0x1d ? 4 : 2;
        if (len == 4) h2 = rd16( e.pc + 2 );
        e.next = e.pc + len;
        e.in_it = (c->it & 15) != 0;
        e.last_in_it = !e.in_it || (c->it & 15) == 8;

        if (e.in_it && !cond_pass( c, c->it >> 4 )) ret = 1;
        else if (len == 2) ret = exec16( &e, h1 );
        else ret = exec32( &e, h1, h2 );

        if (ret == 1 && e.in_it)  /* ITAdvance */
        {
            if ((c->it & 7) == 0) c->it = 0;
            else c->it = (c->it & 0xe0) | ((c->it << 1) & 0x1f);
        }
        if (c->stop != ARM_RUNNING && c->stop != ARM_STOP_SVC && c->stop != ARM_STOP_ARMMODE) break;
        c->r[15] = e.next;
        if (c->stop == ARM_STOP_ARMMODE) c->thumb = 0;
    }
    return c->stop;
}
