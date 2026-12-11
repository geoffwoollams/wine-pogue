/*
 * The state of a 32-bit ARM (ARMv7-A user mode) CPU, as wowarmhw.dll and its JIT (and tests/armcpu, the test bench)
 * exchange it. Guest addresses are host addresses: under WoW64 the guest's address space is the low 4 GB of the
 * host process.
 *
 * Copyright 2026 wine-pogue contributors
 *
 * This library is free software; you can redistribute it and/or modify it under the terms of the GNU Lesser
 * General Public License as published by the Free Software Foundation; either version 2.1 of the License, or (at
 * your option) any later version.
 */

#ifndef ARMCPU_H
#define ARMCPU_H

#include <stdint.h>

enum arm_stop
{
    ARM_RUNNING = 0,
    ARM_STOP_SVC,       /* svc #imm: cpu->stop_info = imm, pc is past the instruction */
    ARM_STOP_UDF,       /* udf / an undefined instruction: pc at it */
    ARM_STOP_BKPT,      /* bkpt #imm: pc at it */
    ARM_STOP_FAULT,     /* an access the guest may not make: cpu->stop_info = address, pc at the instruction */
};

struct arm_cpu
{
    uint32_t r[16];      /* r15 = address of the next instruction to run */
    uint32_t n, z, c, v, q;
    uint32_t ge;         /* APSR.GE, 4 bits */
    uint32_t it;         /* ITSTATE */
    uint32_t thumb;
    union { uint64_t d[32]; uint32_t s[64]; } vfp;
    uint32_t fpscr;
    enum arm_stop stop;
    uint32_t stop_info;
    uint64_t steps;      /* the test bench: instructions run (JIT_CYCLES=1) */
    uint32_t tpidrurw;   /* CP15 c13 user thread ID registers: Windows keeps the TEB in TPIDRURW */
    uint32_t tpidruro;
    uint32_t fault_write;   /* ARM_STOP_FAULT: 1 for a write, 8 for an execution */
};

static inline uint32_t arm_get_apsr( const struct arm_cpu *c )
{
    return (c->n << 31) | (c->z << 30) | (c->c << 29) | (c->v << 28) | (c->q << 27) | (c->ge << 16);
}

static inline void arm_set_apsr( struct arm_cpu *c, uint32_t v, uint32_t mask )
{
    if (mask & 0xf8000000)
    {
        c->n = v >> 31; c->z = (v >> 30) & 1; c->c = (v >> 29) & 1; c->v = (v >> 28) & 1; c->q = (v >> 27) & 1;
    }
    if (mask & 0x000f0000) c->ge = (v >> 16) & 0xf;
}

/* the test bench's CPU (tests/armcpu, on the JIT): runs until a stop reason; returns it */
enum arm_stop arm_run( struct arm_cpu *cpu, uint64_t max_steps );

#endif
