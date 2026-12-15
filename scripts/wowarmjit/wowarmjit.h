/*
 * wowarmhw.dll's ARM JIT (scripts/wowarmjit/jit.cpp on dynarmic): the C interface cpu.c calls.
 *
 * Copyright 2026 wine-pogue contributors
 *
 * This library is free software; you can redistribute it and/or modify it under the terms of the GNU Lesser
 * General Public License as published by the Free Software Foundation; either version 2.1 of the License, or (at
 * your option) any later version.
 */
#ifndef WOWARMJIT_H
#define WOWARMJIT_H

#include "armcpu.h"

#ifdef __cplusplus
extern "C" {
#endif

struct wowarmjit;

/* set before the first JIT is made: nonzero keeps to dynarmic's safe optimisations (WINEARMCPU=jit-safe) */
extern int wowarmjit_safe;

/* the calling thread's side of the JIT, made on first use: each run borrows one of the process's JIT engines (their
 * code caches are shared by the threads that take turns in them) */
struct wowarmjit *wowarmjit_create( void );
void wowarmjit_destroy( struct wowarmjit *jit );
/* runs the guest from cpu until a stop: ARM_STOP_UDF, ARM_STOP_BKPT, ARM_STOP_SVC as the CPU reports them,
 * ARM_STOP_FAULT for an access to memory the guest may not touch (pc at the instruction), or ARM_RUNNING when it
 * stopped to drop code another thread invalidated */
enum arm_stop wowarmjit_run( struct wowarmjit *jit, struct arm_cpu *cpu );
/* where the thread's SIGUSR1 handler finds the word an atomic OR of WOWARMJIT_HALT_SUSPEND into makes the engine the
 * thread runs in stop at its next block, with ARM_RUNNING (EmulatorData[0]: wowarmjit_run puts its engine's word there
 * while it runs, NULL otherwise), and the doorbell the handler rings first; wowarmjit_run clears the halt */
void wowarmjit_set_suspend( struct wowarmjit *jit, void *volatile *halt_slot, volatile uint32_t *doorbell );
#define WOWARMJIT_HALT_SUSPEND 0x80000000u   /* dynarmic's HaltReason::UserDefined8 */
/* guest code changed or went away: every thread's JIT drops what it translated from that range */
void wowarmjit_invalidate( uint32_t addr, uint32_t size );
/* memory was freed or its protection changed: the JITs check guest accesses against the new state */
void wowarmjit_memory_changed( void );
/* debugging: the guest addresses where the registers are logged (once each), replacing the list */
void wowarmjit_set_breaks( const uint32_t *addrs, int count );

#ifdef __cplusplus
}
#endif

#endif
