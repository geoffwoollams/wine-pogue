/*
 * Included before every source of the ARM JIT's static library (scripts/build-dynarmic.sh): what the MinGW g++ of the
 * build image lacks for it, with the win32 thread model (no winpthreads) and only ntdll to call, since wowarmhw.dll
 * loads before kernel32 and the C runtime.
 *
 * Copyright 2026 wine-pogue contributors
 *
 * This library is free software; you can redistribute it and/or modify it under the terms of the GNU Lesser
 * General Public License as published by the Free Software Foundation; either version 2.1 of the License, or (at
 * your option) any later version.
 */
#ifndef WOWARMJIT_COMPAT_H
#define WOWARMJIT_COMPAT_H

#define XBYAK_CPU_CACHE 0   /* no cache and core topology queries (kernel32's GetLogicalProcessorInformationEx) */
#define FMT_USE_LOCALE 0    /* no std::locale (it pulls in most of the C runtime) */

#ifdef __cplusplus
#if defined(__x86_64__) && !defined(__cpuid_count)   /* xbyak uses it with GCC (cpuid.h's would clash with intrin.h's __cpuid) */
#define __cpuid_count( level, count, a, b, c, d ) \
    __asm__ __volatile__( "cpuid" : "=a" (a), "=b" (b), "=c" (c), "=d" (d) : "0" (level), "2" (count) )
#endif
#include <cstdlib>   /* fmt calls malloc without including it (libc++ does not bring it in) */
#include <mutex>
#include <atomic>
#include <functional>

#if defined(__GLIBCXX__) && !defined(_GLIBCXX_HAS_GTHREADS)   /* libc++ (llvm-mingw, aarch64) has its own, over kernel32's SRW locks, which crt.c gives */
extern "C" {
__declspec(dllimport) long __stdcall NtYieldExecution( void );
}

namespace std {

/* std::mutex as a spin lock that yields: never a wait on the thread's alert (SRW locks, critical sections and
 * RtlWaitOnAddress wait for it), which the ARM program's own waits share: a JIT lock taken while the program was
 * being woken would take its wake-up, and it would sleep on */
class mutex
{
public:
    constexpr mutex() noexcept = default;
    mutex( const mutex & ) = delete;
    mutex &operator=( const mutex & ) = delete;
    void lock()
    {
        for (unsigned int spins = 0; locked.exchange( true, std::memory_order_acquire ); spins++)
        {
            while (locked.load( std::memory_order_relaxed ))
                if (++spins > 64) NtYieldExecution(); else __builtin_ia32_pause();   /* (libstdc++ only: x86-64) */
        }
    }
    bool try_lock() { return !locked.exchange( true, std::memory_order_acquire ); }
    void unlock() { locked.store( false, std::memory_order_release ); }
private:
    std::atomic<bool> locked{false};
};

struct once_flag
{
    constexpr once_flag() noexcept = default;
    once_flag( const once_flag & ) = delete;
    once_flag &operator=( const once_flag & ) = delete;
    std::atomic<int> state{0};   /* 0 not run, 1 running, 2 done */
};

template<class F, class... Args> void call_once( once_flag &flag, F &&f, Args &&... args )
{
    int expected = 0;
    if (flag.state.load( std::memory_order_acquire ) == 2) return;
    if (flag.state.compare_exchange_strong( expected, 1 ))
    {
#if __cplusplus >= 201703L
        std::invoke( std::forward<F>( f ), std::forward<Args>( args )... );
#else   /* CMake's compiler check builds as C++14 */
        f( std::forward<Args>( args )... );
#endif
        flag.state.store( 2, std::memory_order_release );
        return;
    }
    while (flag.state.load( std::memory_order_acquire ) != 2) NtYieldExecution();
}

}
#endif
#endif
#endif
