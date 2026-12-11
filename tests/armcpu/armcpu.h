/*
 * ARMv7-A user-mode CPU interpreter (Thumb-2), the core of a future WoW64 CPU back end that runs 32-bit ARM
 * Windows apps on x86-64 hosts.
 *
 * Windows on ARM (32-bit) runs Thumb-2 code only, so this core decodes Thumb (16- and 32-bit encodings); the ARM
 * (A32) instruction set is reported as undefined. Guest addresses are host addresses: under WoW64 the guest's
 * address space is the low 4 GB of the host process.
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
    ARM_STOP_UDF,       /* udf / undefined or unsupported: cpu->stop_info = instruction, pc at it */
    ARM_STOP_BKPT,      /* bkpt #imm: pc at it */
    ARM_STOP_ARMMODE,   /* interworking branch to ARM (A32) code, not supported: pc = target */
    ARM_STOP_LIMIT,     /* instruction budget used up */
    ARM_STOP_FAULT,     /* the JIT: an access the guest may not make: cpu->stop_info = address, pc at the instruction */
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
    uint32_t excl_addr, excl_value, excl_hi, excl_valid;
    enum arm_stop stop;
    uint32_t stop_info;
    uint64_t steps;
    uint32_t tpidrurw;   /* CP15 c13 user thread ID registers: Windows keeps the TEB in TPIDRURW */
    uint32_t tpidruro;
    uint32_t fault_write;   /* ARM_STOP_FAULT: 1 for a write, 8 for an execution */
};

uint32_t arm_get_apsr( const struct arm_cpu *cpu );
void arm_set_apsr( struct arm_cpu *cpu, uint32_t value, uint32_t mask );
/* runs until a stop reason or max_steps instructions; returns the stop reason */
enum arm_stop arm_run( struct arm_cpu *cpu, uint64_t max_steps );

#endif
