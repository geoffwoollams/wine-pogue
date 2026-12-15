/*
 * wowarmhw.dll's ARM JIT: dynarmic (third_party/dynarmic) behind wowarmjit.h, for the WoW64 CPU back end in cpu.c.
 *
 * Guest addresses are host addresses (the low 4 GB under WoW64), so generated code reads and writes guest memory
 * directly (fastmem from address 0). An access that faults there makes dynarmic move that code to the memory
 * callbacks below, which check the address against the memory's state: an access the guest may not make stops the
 * JIT at the instruction (ARM_STOP_FAULT), with its registers in place, for cpu.c to raise the access violation in
 * the guest. Guard pages of the guest's stack and write-watched pages are handled by Wine before that.
 *
 * Copyright 2026 wine-pogue contributors
 *
 * This library is free software; you can redistribute it and/or modify it under the terms of the GNU Lesser
 * General Public License as published by the Free Software Foundation; either version 2.1 of the License, or (at
 * your option) any later version.
 */
#include <cstdint>
#include <cstring>
#include <memory>
#include <vector>
#include <algorithm>
#include <cstdio>
#include <mutex>
#include <atomic>
#include <dynarmic/interface/A32/a32.h>
#include <dynarmic/interface/A32/config.h>
#include <dynarmic/interface/A32/coprocessor.h>
#include <dynarmic/interface/exclusive_monitor.h>

extern "C" {
#include "armcpu.h"
}
#include "wowarmjit.h"

extern "C" {
struct wowarmjit_mbi { void *base, *alloc_base; uint32_t alloc_protect; uint16_t partition; size_t size;
                       uint32_t state, protect, type; };
__declspec(dllimport) long __stdcall NtQueryVirtualMemory( void *process, const void *addr, int cls, void *info,
                                                            size_t len, size_t *ret );
}

using namespace Dynarmic;

static std::atomic<uint32_t> memory_generation{1};
extern "C" { int wowarmjit_safe; }

/* debugging (WOWARMJIT_BREAK, see cpu.c): addresses where the guest's registers are logged the first time it gets there */
static std::vector<uint32_t> breaks;
static std::mutex breaks_lock;

static inline void *host( uint32_t a ) { return reinterpret_cast<void *>( static_cast<uintptr_t>( a ) ); }

struct engine final : A32::UserCallbacks
{
    struct arm_cpu *cpu = nullptr;
    std::unique_ptr<A32::Jit> jit;
    uint32_t tpidrurw = 0, tpidruro = 0;   /* CP15 c13, which translated code reads from here */
    size_t slot = 0;   /* the exclusive monitor's processor */
    bool shared = false;   /* runs the code cache all engines share */
    /* the last region checked: [start, end) and what the guest may do there */
    uint64_t region_start = 0, region_end = 0;
    bool region_read = false, region_write = false;
    uint32_t region_generation = 0;

    bool allowed( uint32_t addr, uint32_t size, bool write )
    {
        uint64_t a = addr, e = static_cast<uint64_t>( addr ) + size;
        if (region_generation != memory_generation.load( std::memory_order_relaxed ) || a < region_start || e > region_end)
        {
            wowarmjit_mbi info;
            region_generation = memory_generation.load( std::memory_order_relaxed );
            region_start = region_end = 0;
            if (NtQueryVirtualMemory( reinterpret_cast<void *>( -1 ), host( addr ), 0, &info, sizeof(info), nullptr ))
                return false;
            region_start = reinterpret_cast<uintptr_t>( info.base );
            region_end = region_start + info.size;
            /* MEM_COMMIT, readable (a guard page too: Wine grows the stack or raises the guard page violation) */
            region_read = info.state == 0x1000 && !(info.protect & 0x01 /* PAGE_NOACCESS */) && info.protect;
            region_write = region_read && (info.protect & (0x04 | 0x08 | 0x40 | 0x80));
            if (e > region_end)   /* across regions: each must allow it */
            {
                bool ok = (write ? region_write : region_read);
                uint32_t first = static_cast<uint32_t>( region_end - a );
                region_end = 0;
                return ok && allowed( static_cast<uint32_t>( a + first ), size - first, write );
            }
        }
        return write ? region_write : region_read;
    }

    void fault( uint32_t addr, bool write )
    {
        if (cpu->stop != ARM_RUNNING) return;
        cpu->stop = ARM_STOP_FAULT;
        cpu->stop_info = addr;
        cpu->fault_write = write;
        jit->HaltExecution( HaltReason::MemoryAbort );
    }

    template<class T> T read( uint32_t a )
    {
        T v{};
        if (!allowed( a, sizeof(T), false )) fault( a, false );
        else memcpy( &v, host( a ), sizeof(T) );
        return v;
    }
    template<class T> void write( uint32_t a, T v )
    {
        if (!allowed( a, sizeof(T), true )) fault( a, true );
        else memcpy( host( a ), &v, sizeof(T) );
    }
    template<class T> bool write_exclusive( uint32_t a, T v, T expected )
    {
        if (!allowed( a, sizeof(T), true )) { fault( a, true ); return false; }
        return __atomic_compare_exchange_n( static_cast<T *>( host( a ) ), &expected, v, false, __ATOMIC_SEQ_CST,
                                            __ATOMIC_SEQ_CST );
    }

    std::optional<uint32_t> MemoryReadCode( uint32_t a ) override
    {
        if (!allowed( a, 4, false ))
        {
            if (!allowed( a, 2, false )) return std::nullopt;   /* the JIT raises a prefetch abort there */
            return read<uint16_t>( a );
        }
        uint32_t word = read<uint32_t>( a );
        if (!breaks.empty())
        {
            std::lock_guard<std::mutex> guard( breaks_lock );
            for (uint32_t b : breaks)   /* an undefined instruction (udf #0xfd) in its place */
                if (b == a) word = (word & 0xffff0000) | 0xdefd;
                else if (b == a + 2) word = (word & 0xffff) | 0xdefd0000;
        }
        return word;
    }
    bool hit_break( uint32_t pc )
    {
        std::lock_guard<std::mutex> guard( breaks_lock );
        auto it = std::find( breaks.begin(), breaks.end(), pc );
        if (it == breaks.end()) return false;
        breaks.erase( it );
        auto &r = jit->Regs();
        fprintf( stderr, "wowarmjit: break at %08x: r0 %08x r1 %08x r2 %08x r3 %08x r4 %08x r5 %08x r6 %08x r7 %08x\n",
                 pc, r[0], r[1], r[2], r[3], r[4], r[5], r[6], r[7] );
        fprintf( stderr, "wowarmjit:   r8 %08x r9 %08x r10 %08x r11 %08x r12 %08x sp %08x lr %08x\n",
                 r[8], r[9], r[10], r[11], r[12], r[13], r[14] );
        if (allowed( r[13], 64, false ))
        {
            const uint32_t *st = static_cast<const uint32_t *>( host( r[13] ) );
            fprintf( stderr, "wowarmjit:   stack %08x %08x %08x %08x %08x %08x %08x %08x %08x %08x %08x %08x %08x %08x %08x %08x\n",
                     st[0], st[1], st[2], st[3], st[4], st[5], st[6], st[7], st[8], st[9], st[10], st[11], st[12],
                     st[13], st[14], st[15] );
        }
        return true;
    }
    uint8_t MemoryRead8( uint32_t a ) override { return read<uint8_t>( a ); }
    uint16_t MemoryRead16( uint32_t a ) override { return read<uint16_t>( a ); }
    uint32_t MemoryRead32( uint32_t a ) override { return read<uint32_t>( a ); }
    uint64_t MemoryRead64( uint32_t a ) override { return read<uint64_t>( a ); }
    void MemoryWrite8( uint32_t a, uint8_t v ) override { write( a, v ); }
    void MemoryWrite16( uint32_t a, uint16_t v ) override { write( a, v ); }
    void MemoryWrite32( uint32_t a, uint32_t v ) override { write( a, v ); }
    void MemoryWrite64( uint32_t a, uint64_t v ) override { write( a, v ); }
    bool MemoryWriteExclusive8( uint32_t a, uint8_t v, uint8_t e ) override { return write_exclusive( a, v, e ); }
    bool MemoryWriteExclusive16( uint32_t a, uint16_t v, uint16_t e ) override { return write_exclusive( a, v, e ); }
    bool MemoryWriteExclusive32( uint32_t a, uint32_t v, uint32_t e ) override { return write_exclusive( a, v, e ); }
    bool MemoryWriteExclusive64( uint32_t a, uint64_t v, uint64_t e ) override { return write_exclusive( a, v, e ); }

    uint32_t instruction( uint32_t pc )
    {
        uint16_t h1 = 0, h2 = 0;
        if (allowed( pc, 2, false )) memcpy( &h1, host( pc ), 2 );
        if (h1 >= 0xe800 && allowed( pc + 2, 2, false )) memcpy( &h2, host( pc + 2 ), 2 );
        return h1 >= 0xe800 ? (static_cast<uint32_t>( h1 ) << 16 | h2) : h1;
    }
    void stop( enum arm_stop why, uint32_t pc, uint32_t info )
    {
        cpu->stop = why;
        cpu->stop_info = info;
        jit->Regs()[15] = pc;
        jit->HaltExecution();
    }
    void InterpreterFallback( uint32_t pc, size_t ) override { stop( ARM_STOP_UDF, pc, instruction( pc ) ); }
    void CallSVC( uint32_t swi ) override
    {
        cpu->stop = ARM_STOP_SVC;
        cpu->stop_info = swi;
        jit->HaltExecution();
    }
    void ExceptionRaised( uint32_t pc, A32::Exception e ) override
    {
        if (e == A32::Exception::Breakpoint) stop( ARM_STOP_BKPT, pc, 0 );
        else if (e == A32::Exception::NoExecuteFault) { stop( ARM_STOP_FAULT, pc, pc ); cpu->fault_write = 8; }
        else if (!breaks.empty() && hit_break( pc ))
        {
            jit->InvalidateCacheRange( pc, 4 );   /* compiled again with the real instruction */
            stop( ARM_RUNNING, pc, 0 );
        }
        else stop( ARM_STOP_UDF, pc, instruction( pc ) );   /* undefined, or one the JIT doesn't have */
    }
    void AddTicks( uint64_t ) override {}
    uint64_t GetTicksRemaining() override { return ~0ull; }
};

/* the engine running on this thread, for the callbacks of code the engines share */
static thread_local engine *current_engine;

/* the callbacks of shared code: the running engine's */
struct router final : A32::UserCallbacks
{
    std::optional<uint32_t> MemoryReadCode( uint32_t a ) override { return current_engine->MemoryReadCode( a ); }
    uint8_t MemoryRead8( uint32_t a ) override { return current_engine->MemoryRead8( a ); }
    uint16_t MemoryRead16( uint32_t a ) override { return current_engine->MemoryRead16( a ); }
    uint32_t MemoryRead32( uint32_t a ) override { return current_engine->MemoryRead32( a ); }
    uint64_t MemoryRead64( uint32_t a ) override { return current_engine->MemoryRead64( a ); }
    void MemoryWrite8( uint32_t a, uint8_t v ) override { current_engine->MemoryWrite8( a, v ); }
    void MemoryWrite16( uint32_t a, uint16_t v ) override { current_engine->MemoryWrite16( a, v ); }
    void MemoryWrite32( uint32_t a, uint32_t v ) override { current_engine->MemoryWrite32( a, v ); }
    void MemoryWrite64( uint32_t a, uint64_t v ) override { current_engine->MemoryWrite64( a, v ); }
    bool MemoryWriteExclusive8( uint32_t a, uint8_t v, uint8_t e ) override { return current_engine->MemoryWriteExclusive8( a, v, e ); }
    bool MemoryWriteExclusive16( uint32_t a, uint16_t v, uint16_t e ) override { return current_engine->MemoryWriteExclusive16( a, v, e ); }
    bool MemoryWriteExclusive32( uint32_t a, uint32_t v, uint32_t e ) override { return current_engine->MemoryWriteExclusive32( a, v, e ); }
    bool MemoryWriteExclusive64( uint32_t a, uint64_t v, uint64_t e ) override { return current_engine->MemoryWriteExclusive64( a, v, e ); }
    void InterpreterFallback( uint32_t pc, size_t n ) override { current_engine->InterpreterFallback( pc, n ); }
    void CallSVC( uint32_t swi ) override { current_engine->CallSVC( swi ); }
    void ExceptionRaised( uint32_t pc, A32::Exception e ) override { current_engine->ExceptionRaised( pc, e ); }
    void AddTicks( uint64_t ) override {}
    uint64_t GetTicksRemaining() override { return ~0ull; }
};
static router shared_callbacks;

/* the TPIDR words the code reads and writes in the running engine's state (dynarmic's UserConfig::jit_state_words) */
static uint32_t cp15_words[A32::UserConfig::jit_state_word_count];

/* CP15 c13: TPIDRURW (opc2 2) and TPIDRURO (opc2 3): Windows keeps the TEB in TPIDRURW */
struct cp15 final : A32::Coprocessor
{
    engine *owner;
    explicit cp15( engine *o ) : owner( o ) {}
    std::optional<Callback> CompileInternalOperation( bool, unsigned, A32::CoprocReg, A32::CoprocReg, A32::CoprocReg,
                                                      unsigned ) override { return std::nullopt; }
    CallbackOrAccessOneWord reg( bool two, unsigned opc1, A32::CoprocReg n, A32::CoprocReg m, unsigned opc2 )
    {
        if (two || opc1 || n != A32::CoprocReg::C13 || m != A32::CoprocReg::C0) return std::monostate{};
#ifdef __aarch64__
        /* the address of the JIT's own copy, which stays put (the CPU state is on BTCpuSimulate's stack) */
        if (opc2 == 2) return &owner->tpidrurw;
        if (opc2 == 3) return &owner->tpidruro;
#else
        /* the running engine's own copy, in its state (the engines share the code) */
        if (opc2 == 2) return &cp15_words[0];
        if (opc2 == 3) return &cp15_words[1];
#endif
        return std::monostate{};
    }
    CallbackOrAccessOneWord CompileSendOneWord( bool t, unsigned o1, A32::CoprocReg n, A32::CoprocReg m, unsigned o2 ) override
    { return reg( t, o1, n, m, o2 ); }
    CallbackOrAccessOneWord CompileGetOneWord( bool t, unsigned o1, A32::CoprocReg n, A32::CoprocReg m, unsigned o2 ) override
    { return reg( t, o1, n, m, o2 ); }
    CallbackOrAccessTwoWords CompileSendTwoWords( bool, unsigned, A32::CoprocReg ) override { return std::monostate{}; }
    CallbackOrAccessTwoWords CompileGetTwoWords( bool, unsigned, A32::CoprocReg ) override { return std::monostate{}; }
    std::optional<Callback> CompileLoadWords( bool, bool, A32::CoprocReg, std::optional<uint8_t> ) override { return std::nullopt; }
    std::optional<Callback> CompileStoreWords( bool, bool, A32::CoprocReg, std::optional<uint8_t> ) override { return std::nullopt; }
};

/* The JITs: a pool of engines, each a dynarmic JIT with its own state, which a thread borrows for each run
 * (wowarmjit_run, between two system calls) and gives back: only threads running guest code at the same moment need
 * engines of their own. On x86-64 the engines share one code cache (dynarmic patch 0015), so each piece of code is
 * compiled once per process; otherwise (ARM64 hosts, WINEARMCPU=jit-safe, whose exclusive monitor knows each
 * engine's processor in the code) each engine has its own, in which each thread runs mostly (its home engine). An
 * engine keeps no thread's state between runs: the registers, TPIDRURW/TPIDRURO and the CPU state are loaded into it
 * for each run. */
static const size_t max_engines = 256;
static engine *engines[max_engines];
static std::atomic<bool> engine_busy[max_engines];
static std::atomic<size_t> engine_count{0};
static std::mutex engines_lock;   /* making an engine */

/* LDREX/STREX: one monitor for the process, with a processor slot per engine */
static ExclusiveMonitor monitor( max_engines );

/* a thread: its home engine and the one it ran in last, and where ntdll's SIGUSR1 handler finds the halt word of the engine it runs
 * in now (EmulatorData[0] of its CPU area), with the doorbell it rings for a suspension */
struct wowarmjit
{
    size_t last = ~size_t(0), home = ~size_t(0);
    void *volatile *halt_slot = nullptr;
    volatile uint32_t *doorbell = nullptr;
};

#ifdef __aarch64__
extern "C" void wowarmjit_run_ctors( void );
#endif

static engine *new_engine( size_t slot )
{
    auto *j = new engine;
    A32::UserConfig cfg;
#ifdef __aarch64__
    const bool share = false;
#else
    const bool share = !wowarmjit_safe;
    cfg.jit_state_words = cp15_words;
#endif
    cfg.callbacks = share ? static_cast<A32::UserCallbacks *>( &shared_callbacks ) : j;
    cfg.arch_version = A32::ArchVersion::v7;
    cfg.fastmem_pointer = 0;   /* guest addresses are host addresses */
    cfg.recompile_on_fastmem_failure = true;
    cfg.check_halt_on_memory_access = true;   /* a fault stops at its instruction */
    cfg.global_monitor = &monitor;
    cfg.processor_id = j->slot = slot;
    cfg.fastmem_exclusive_access = true;
#ifdef __aarch64__
    /* the arm64 backend has no fault handler on Windows (dynarmic's exception_handler_windows is x64's): every access
     * through the callbacks, which check it */
    cfg.fastmem_pointer = std::nullopt;
    cfg.fastmem_exclusive_access = false;
    cfg.recompile_on_fastmem_failure = false;
#endif
    cfg.enable_cycle_counting = false;
    /* reserved, committed as it fills: a Unity game compiles 70 MB of code by its menu (a full cache is emptied and
     * compiled again, which a 32 MB cache per thread did five times over) */
    cfg.code_cache_size = 512 * 1024 * 1024;
#ifdef __aarch64__
    cfg.code_cache_size = 128 * 1024 * 1024;   /* the most the arm64 backend's branches reach */
#endif
    cfg.unsafe_optimizations = !wowarmjit_safe;
    /* NEON's standard FPSCR value: honour FPSCR instead (switching MXCSR around every NEON operation is very slow
     * with zeros, which games are full of) */
    cfg.optimizations = all_safe_optimizations;
    /* STREX as a compare-and-swap with the value LDREX read, without the monitor's global lock (every thread's
     * exclusive operations waited for it, which made contended atomics ten times slower than in the interpreter) */
    if (!wowarmjit_safe)
        cfg.optimizations |= OptimizationFlag::Unsafe_IgnoreStandardFPCRValue | OptimizationFlag::Unsafe_IgnoreGlobalMonitor;
    cfg.coprocessors[15] = std::make_shared<cp15>( j );
    j->shared = share;
#ifndef __aarch64__
    if (share && slot) j->jit = std::make_unique<A32::Jit>( cfg, engines[0]->jit.get() );
    else
#endif
    j->jit = std::make_unique<A32::Jit>( cfg );
    return j;
}

static bool try_take( size_t i )
{
    bool free = false;
    return !engine_busy[i].load( std::memory_order_relaxed ) &&
           engine_busy[i].compare_exchange_strong( free, true, std::memory_order_acquire );
}

/* a free engine: the thread's home engine (the one it first ran in), else the first free one (the busiest), else a
 * new one */
static size_t take_engine( wowarmjit *t )
{
    for (;;)
    {
        size_t count = engine_count.load( std::memory_order_acquire );
        if (t->home < count && try_take( t->home )) return t->home;
        for (size_t i = 0; i < count; i++) if (try_take( i )) return i;

        std::lock_guard<std::mutex> lock( engines_lock );
        count = engine_count.load( std::memory_order_relaxed );
        if (count == max_engines) continue;   /* every one is running: one will be free soon */
        engines[count] = new_engine( count );
        engine_busy[count].store( true, std::memory_order_relaxed );
        engine_count.store( count + 1, std::memory_order_release );
        return count;
    }
}

extern "C" struct wowarmjit *wowarmjit_create( void )
{
#ifdef __aarch64__
    wowarmjit_run_ctors();   /* before anything of dynarmic's is used (its opcode table is one) */
#endif
    return new wowarmjit;
}

extern "C" void wowarmjit_destroy( struct wowarmjit *t )
{
    delete t;
}

extern "C" void wowarmjit_set_suspend( struct wowarmjit *t, void *volatile *halt_slot, volatile uint32_t *doorbell )
{
    static_assert( WOWARMJIT_HALT_SUSPEND == static_cast<uint32_t>( HaltReason::UserDefined8 ) );
    t->halt_slot = halt_slot;
    t->doorbell = doorbell;
}

extern "C" enum arm_stop wowarmjit_run( struct wowarmjit *t, struct arm_cpu *c )
{
    size_t e = take_engine( t );
    engine *j = engines[e];
    A32::Jit &jit = *j->jit;
    auto &r = jit.Regs();
    uint32_t it = c->it & 0xff, cpsr;

    /* another thread's exclusive access is not this one's (a context switch clears the monitor on ARM too) */
    if (e != t->last) jit.ClearExclusiveState();
    t->last = e;
    if (t->home == ~size_t(0)) t->home = e;
    j->cpu = c;
    j->tpidrurw = c->tpidrurw;
    j->tpidruro = c->tpidruro;
#ifndef __aarch64__
    jit.UserWord( 0 ) = c->tpidrurw;
    jit.UserWord( 1 ) = c->tpidruro;
#endif
    current_engine = j;
    for (int i = 0; i < 16; i++) r[i] = c->r[i];
    memcpy( jit.ExtRegs().data(), c->vfp.s, sizeof(c->vfp.s) );
    jit.SetCpsr( arm_get_apsr( c ) | ((it & 3) << 25) | ((it >> 2) << 10) | (c->thumb ? 0x20 : 0) | 0x10 );
    jit.SetFpscr( c->fpscr );
    c->stop = ARM_RUNNING;
    /* a suspension now halts this engine; one that came before (the doorbell rang while the halt word was another's
     * or none) halts it at once. The signal handler runs on this thread, so it never sees an engine this thread has
     * given back. */
    if (t->halt_slot)
    {
        __atomic_store_n( t->halt_slot, (void *)jit.HaltReasonWord(), __ATOMIC_SEQ_CST );
        if (t->doorbell && *t->doorbell) jit.HaltExecution( HaltReason::UserDefined8 );
    }
    jit.Run();
    if (t->halt_slot) __atomic_store_n( t->halt_slot, nullptr, __ATOMIC_SEQ_CST );
    /* dynarmic keeps the reasons it stopped for (all but cache invalidation): the next run would stop at once */
    jit.ClearHalt( ~HaltReason::CacheInvalidation );
    for (int i = 0; i < 16; i++) c->r[i] = r[i];
    memcpy( c->vfp.s, jit.ExtRegs().data(), sizeof(c->vfp.s) );
    cpsr = jit.Cpsr();
    arm_set_apsr( c, cpsr, 0xffffffff );
    c->thumb = (cpsr >> 5) & 1;
    c->it = ((cpsr >> 25) & 3) | (((cpsr >> 10) & 0x3f) << 2);
    c->fpscr = jit.Fpscr();
#ifdef __aarch64__
    c->tpidrurw = j->tpidrurw;
#else
    c->tpidrurw = jit.UserWord( 0 );
#endif
    j->cpu = nullptr;
    current_engine = nullptr;
    engine_busy[e].store( false, std::memory_order_release );
    return c->stop;
}

extern "C" void wowarmjit_invalidate( uint32_t addr, uint32_t size )
{
    /* shared code drops the blocks at once, and the engines what pointed at them before they go on; an engine with code
     * of its own drops them at its next block if it runs, else at its next run */
    size_t count = engine_count.load( std::memory_order_acquire );
    for (size_t i = 0; i < count; i++)
    {
        engines[i]->jit->InvalidateCacheRange( addr, size );
        if (engines[i]->shared) break;   /* their code is engine 0's */
    }
}

extern "C" void wowarmjit_memory_changed( void )
{
    memory_generation.fetch_add( 1, std::memory_order_relaxed );
}

extern "C" void wowarmjit_set_breaks( const uint32_t *addrs, int count )
{
    std::lock_guard<std::mutex> guard( breaks_lock );
    breaks.assign( addrs, addrs + count );
}
