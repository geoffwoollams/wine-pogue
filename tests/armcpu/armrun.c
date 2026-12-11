/*
 * Test runner for the ARM CPU (the JIT, jitrun.cpp): loads a static 32-bit ARM Linux ELF program at its own (low) addresses and
 * runs it with armcpu, emulating the few Linux system calls the test programs use (write, exit). The same program
 * runs under a reference emulator, and run.sh compares the two outputs.
 *
 * Copyright 2026 wine-pogue contributors
 *
 * This library is free software; you can redistribute it and/or modify it under the terms of the GNU Lesser
 * General Public License as published by the Free Software Foundation; either version 2.1 of the License, or (at
 * your option) any later version.
 */

#define _GNU_SOURCE
#include <elf.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <unistd.h>
#include "armcpu.h"

#define STACK_TOP  0x40000000u
#define STACK_SIZE 0x100000u

static void *map_fixed( uint32_t addr, uint32_t size )
{
    uint32_t start = addr & ~0xfffu, end = (addr + size + 0xfff) & ~0xfffu;
    void *p = mmap( (void *)(uintptr_t)start, end - start, PROT_READ | PROT_WRITE | PROT_EXEC,
                    MAP_PRIVATE | MAP_ANONYMOUS | MAP_FIXED_NOREPLACE, -1, 0 );
    if (p != (void *)(uintptr_t)start) { perror( "mmap" ); exit( 2 ); }
    return p;
}

int main( int argc, char **argv )
{
    static struct arm_cpu cpu;
    Elf32_Ehdr eh;
    FILE *f;
    unsigned i;

    if (argc < 2) { fprintf( stderr, "usage: armrun program.elf\n" ); return 2; }
    if (!(f = fopen( argv[1], "rb" )) || fread( &eh, sizeof(eh), 1, f ) != 1) { perror( argv[1] ); return 2; }
    if (eh.e_machine != EM_ARM) { fprintf( stderr, "not an ARM program\n" ); return 2; }
    for (i = 0; i < eh.e_phnum; i++)
    {
        Elf32_Phdr ph;
        fseek( f, eh.e_phoff + i * eh.e_phentsize, SEEK_SET );
        if (fread( &ph, sizeof(ph), 1, f ) != 1) return 2;
        if (ph.p_type != PT_LOAD) continue;
        map_fixed( ph.p_vaddr, ph.p_memsz );
        fseek( f, ph.p_offset, SEEK_SET );
        if (ph.p_filesz && fread( (void *)(uintptr_t)ph.p_vaddr, ph.p_filesz, 1, f ) != 1) return 2;
    }
    fclose( f );
    map_fixed( STACK_TOP - STACK_SIZE, STACK_SIZE );

    cpu.r[13] = STACK_TOP - 64;
    cpu.r[15] = eh.e_entry & ~1u;
    cpu.thumb = eh.e_entry & 1;
    for (;;)
    {
        switch (arm_run( &cpu, 1ull << 32 ))
        {
        case ARM_STOP_SVC:
            switch (cpu.r[7])
            {
            case 1: case 248: fflush( stdout ); _exit( cpu.r[0] );
            case 4: cpu.r[0] = write( cpu.r[0], (void *)(uintptr_t)cpu.r[1], cpu.r[2] ); break;
            default: fprintf( stderr, "armrun: system call %u\n", cpu.r[7] ); return 3;
            }
            break;
        case ARM_STOP_UDF:
            fprintf( stderr, "armrun: undefined instruction %08x at %08x\n", cpu.stop_info, cpu.r[15] );
            return 4;
        default:
            fprintf( stderr, "armrun: stopped (%d) at %08x\n", cpu.stop, cpu.r[15] );
            return 5;
        }
    }
}
