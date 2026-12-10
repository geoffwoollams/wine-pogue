/*
 * armpe: runs a 32-bit ARM Windows program (PE, machine ARMNT) and the ARM DLLs it needs with the armcpu interpreter
 * on an x86-64 Linux host. A test bench for the CPU core: the images are mapped and relocated, their imports bound
 * to each other's exports, and the Windows functions they import from system DLLs are small host functions (shims)
 * reached through UDF thunks. DLL entry points run first, then the program's.
 *
 * Usage: armpe [-v] [-t] PROGRAM.EXE [DLL...]
 *   The program's imports are looked for in the DLL list (and all of them are loaded and started); the rest are
 *   shims. -v traces shim calls, -t prints timings.
 *
 * Copyright 2026 wine-pogue contributors
 *
 * This library is free software; you can redistribute it and/or modify it under the terms of the GNU Lesser
 * General Public License as published by the Free Software Foundation; either version 2.1 of the License, or (at
 * your option) any later version.
 */

#define _GNU_SOURCE
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdint.h>
#include <strings.h>
#include <time.h>
#include <unistd.h>
#include <wctype.h>
#include <sys/mman.h>
#include <sys/time.h>
#include <signal.h>
#include "armcpu.h"

static inline uint32_t rd32( uint32_t a ) { uint32_t v; memcpy( &v, (void *)(uintptr_t)a, 4 ); return v; }
static inline uint16_t rd16( uint32_t a ) { uint16_t v; memcpy( &v, (void *)(uintptr_t)a, 2 ); return v; }
static inline void wr32( uint32_t a, uint32_t v ) { memcpy( (void *)(uintptr_t)a, &v, 4 ); }
static inline void wr16( uint32_t a, uint16_t v ) { memcpy( (void *)(uintptr_t)a, &v, 2 ); }
static inline void wr64( uint32_t a, uint64_t v ) { memcpy( (void *)(uintptr_t)a, &v, 8 ); }
static inline void *ptr( uint32_t a ) { return (void *)(uintptr_t)a; }

static int verbose, timings;
static double start_time;
static double now(void);

static void *map_fixed( uint32_t addr, uint32_t size )
{
    void *p = mmap( ptr( addr ), size, PROT_READ | PROT_WRITE | PROT_EXEC,
                    MAP_PRIVATE | MAP_ANONYMOUS | MAP_FIXED_NOREPLACE | MAP_NORESERVE, -1, 0 );
    if (p == MAP_FAILED || p != ptr( addr )) { fprintf( stderr, "armpe: can't map %#x+%#x\n", addr, size ); exit( 1 ); }
    return p;
}

static void *map_try( uint32_t addr, uint32_t size )
{
    void *p = mmap( ptr( addr ), size, PROT_READ | PROT_WRITE | PROT_EXEC,
                    MAP_PRIVATE | MAP_ANONYMOUS | MAP_FIXED_NOREPLACE | MAP_NORESERVE, -1, 0 );
    if (p == MAP_FAILED) return NULL;
    if (p != ptr( addr )) { munmap( p, size ); return NULL; }
    return p;
}

/* a Thumb MOVW/MOVT pair's 32-bit value */
static uint32_t mov32_get( uint32_t a )
{
    uint32_t v[2], i;
    for (i = 0; i < 2; i++)
    {
        uint32_t h1 = rd16( a + 4 * i ), h2 = rd16( a + 4 * i + 2 );
        v[i] = (h1 & 15) << 12 | ((h1 >> 10) & 1) << 11 | ((h2 >> 12) & 7) << 8 | (h2 & 0xff);
    }
    return v[0] | v[1] << 16;
}

static void mov32_set( uint32_t a, uint32_t value )
{
    uint32_t i;
    for (i = 0; i < 2; i++)
    {
        uint32_t imm = (value >> (16 * i)) & 0xffff, h1 = rd16( a + 4 * i ), h2 = rd16( a + 4 * i + 2 );
        h1 = (h1 & 0xfbf0) | ((imm >> 11) & 1) << 10 | (imm >> 12);
        h2 = (h2 & 0x8f00) | ((imm >> 8) & 7) << 12 | (imm & 0xff);
        wr16( a + 4 * i, h1 ); wr16( a + 4 * i + 2, h2 );
    }
}

/* ---- guest memory: stack, TEB/PEB, a heap (never reused: a test bench), the shim thunks ---- */

#define STACK_TOP   0x30000000u
#define STACK_SIZE  0x00400000u
#define TEB_ADDR    0x7ffd0000u
#define PEB_ADDR    0x7ffd1000u
#define HEAP_BASE   0x60000000u
#define HEAP_SIZE   0x10000000u
#define THUNK_BASE  0x00f00000u
#define MAX_THUNKS  1024
#define PROCESS_HEAP 0x00ee0000u

static uint32_t heap_next = HEAP_BASE;

static uint32_t guest_alloc( uint32_t size )
{
    uint32_t p = (heap_next + 8 + 15) & ~15u;
    if (p + size > HEAP_BASE + HEAP_SIZE) { fprintf( stderr, "armpe: guest heap full\n" ); exit( 1 ); }
    wr32( p - 4, size );
    heap_next = p + size;
    memset( ptr( p ), 0, size );
    return p;
}

static uint32_t guest_wstr( const char *s )
{
    uint32_t i, n = strlen( s ), p = guest_alloc( 2 * (n + 1) );
    for (i = 0; i <= n; i++) wr16( p + 2 * i, (unsigned char)s[i] );
    return p;
}

static void guest_wstr_to( uint32_t w, char *out, size_t size )
{
    size_t i = 0;
    if (w) for (; i + 1 < size && rd16( w + 2 * i ); i++) { uint16_t c = rd16( w + 2 * i ); out[i] = c < 128 ? c : '?'; }
    out[i] = 0;
}

/* ---- images ---- */

struct image
{
    char name[64];
    uint32_t base, size, entry, export_dir;
    int is_dll;
};

static struct image images[16];
static int image_count;
static struct image *init_order[16];   /* each image after the ones it imports from */
static int init_count;

static int name_eq( const char *a, const char *b ) { return !strcasecmp( a, b ); }

static uint32_t find_export( struct image *im, const char *name )
{
    uint32_t ed = im->export_dir, i, count, names, funcs, ords;
    if (!ed) return 0;
    count = rd32( ed + 24 ); funcs = im->base + rd32( ed + 28 ); names = im->base + rd32( ed + 32 ); ords = im->base + rd32( ed + 36 );
    for (i = 0; i < count; i++)
        if (!strcmp( ptr( im->base + rd32( names + 4 * i ) ), name ))
            return im->base + rd32( funcs + 4 * rd16( ords + 2 * i ) );
    return 0;
}

/* ---- shims: Windows functions on the host ---- */

typedef uint64_t (*shim_fn)( struct arm_cpu *c );
struct shim { const char *name; shim_fn fn; unsigned long calls; };
static struct shim thunks[MAX_THUNKS];
static unsigned thunk_count = 1;   /* thunk 0: return to the host */

static uint32_t arg( struct arm_cpu *c, int i ) { return i < 4 ? c->r[i] : rd32( c->r[13] + 4 * (i - 4) ); }
#define A(i) arg( c, i )

static void set_last_error( uint32_t e ) { wr32( TEB_ADDR + 0x34, e ); }

static uint32_t guest_call( struct arm_cpu *c, uint32_t fn, int n, const uint32_t *args );

#define SHIM(name) static uint64_t shim_##name( struct arm_cpu *c )
static uint64_t ret_true( struct arm_cpu *c ) { return 1; }
static uint64_t ret_zero( struct arm_cpu *c ) { return 0; }
static uint64_t ret_arg0( struct arm_cpu *c ) { return A(0); }
static uint64_t ret_notimpl( struct arm_cpu *c ) { return 0x80004001; }
static uint64_t ret_fail_notfound( struct arm_cpu *c ) { set_last_error( 2 ); return 0; }
static uint64_t ret_invalid_handle( struct arm_cpu *c ) { set_last_error( 2 ); return 0xffffffff; }

SHIM(GetLastError) { return rd32( TEB_ADDR + 0x34 ); }
SHIM(SetLastError) { set_last_error( A(0) ); return 0; }
SHIM(GetCurrentProcessId) { return getpid(); }
SHIM(GetCurrentThreadId) { return getpid() + 1; }
SHIM(GetCurrentProcess) { return 0xffffffff; }
SHIM(GetCurrentThread) { return 0xfffffffe; }
SHIM(IsProcessorFeaturePresent)
{
    /* 18 PF_ARM_VFP_32_REGISTERS_AVAILABLE; NEON (19) and the divide instructions (24) not here yet */
    return A(0) == 18;
}
SHIM(GetProcessHeap) { return PROCESS_HEAP; }
SHIM(HeapAlloc) { return guest_alloc( A(2) ); }
SHIM(HeapSize) { return rd32( A(2) - 4 ); }
SHIM(HeapReAlloc)
{
    uint32_t old = A(2), size = A(3), p = guest_alloc( size ), n = rd32( old - 4 );
    memcpy( ptr( p ), ptr( old ), n < size ? n : size );
    return p;
}
SHIM(GetStdHandle) { return A(0); }
SHIM(WriteFile)
{
    uint32_t h = A(0), buf = A(1), len = A(2), written = A(3);
    int fd = h == 0xfffffff5 ? 1 : h == 0xfffffff4 ? 2 : -1;
    if (fd < 0) { set_last_error( 6 ); return 0; }
    fwrite( ptr( buf ), 1, len, fd == 1 ? stdout : stderr );
    fflush( fd == 1 ? stdout : stderr );
    if (written) wr32( written, len );
    return 1;
}
SHIM(ExitProcess)
{
    fflush( stdout );
    if (timings)
    {
        double t = now() - start_time;
        fprintf( stderr, "armpe: ExitProcess(%u): %llu instructions in %.3f s, %.1f million instructions/s\n", A(0),
                 (unsigned long long)c->steps, t, c->steps / t / 1e6 );
    }
    exit( A(0) );
}
SHIM(GetCommandLineW) { static uint32_t cmd; if (!cmd) cmd = guest_wstr( "armtest.exe" ); return cmd; }
SHIM(GetSystemTimeAsFileTime)
{
    struct timeval tv; gettimeofday( &tv, NULL );
    wr64( A(0), ((uint64_t)tv.tv_sec + 11644473600ull) * 10000000 + tv.tv_usec * 10 );
    return 0;
}
SHIM(GetTickCount64) { struct timespec t; clock_gettime( CLOCK_MONOTONIC, &t ); return (uint64_t)t.tv_sec * 1000 + t.tv_nsec / 1000000; }
SHIM(QueryPerformanceCounter)
{
    struct timespec t; clock_gettime( CLOCK_MONOTONIC, &t );
    wr64( A(0), (uint64_t)t.tv_sec * 10000000 + t.tv_nsec / 100 );
    return 1;
}
SHIM(QueryPerformanceFrequency) { wr64( A(0), 10000000 ); return 1; }
SHIM(GetNativeSystemInfo)
{
    uint32_t si = A(0);
    memset( ptr( si ), 0, 36 );
    wr16( si, 5 );                  /* PROCESSOR_ARCHITECTURE_ARM */
    wr32( si + 4, 4096 );
    wr32( si + 8, 0x10000 ); wr32( si + 12, 0x7ffeffff );
    wr32( si + 16, 1 ); wr32( si + 20, 1 );
    wr32( si + 28, 65536 );
    wr16( si + 32, 7 );
    return 0;
}
SHIM(GetLocalTime)
{
    time_t t = time( NULL ); struct tm tm; uint32_t st = A(0);
    localtime_r( &t, &tm );
    wr16( st, tm.tm_year + 1900 ); wr16( st + 2, tm.tm_mon + 1 ); wr16( st + 4, tm.tm_wday ); wr16( st + 6, tm.tm_mday );
    wr16( st + 8, tm.tm_hour ); wr16( st + 10, tm.tm_min ); wr16( st + 12, tm.tm_sec ); wr16( st + 14, 0 );
    return 0;
}
SHIM(GetTimeZoneInformation) { memset( ptr( A(0) ), 0, 172 ); return 0; }
SHIM(OutputDebugStringW) { char s[512]; guest_wstr_to( A(0), s, sizeof(s) ); fprintf( stderr, "debug: %s\n", s ); return 0; }

/* fiber local storage: one thread here */
static uint32_t fls[128]; static int fls_used[128];
SHIM(FlsAlloc) { int i; for (i = 0; i < 128; i++) if (!fls_used[i]) { fls_used[i] = 1; return i; } return 0xffffffff; }
SHIM(FlsFree) { if (A(0) < 128) fls_used[A(0)] = 0; return 1; }
SHIM(FlsGetValue) { return A(0) < 128 ? fls[A(0)] : 0; }
SHIM(FlsSetValue) { if (A(0) >= 128) return 0; fls[A(0)] = A(1); return 1; }

SHIM(InitOnceExecuteOnce)
{
    uint32_t once = A(0), fn = A(1), args[3] = { A(0), A(2), A(3) };
    if (rd32( once ) & 2) return 1;
    if (!guest_call( c, fn, 3, args )) return 0;
    wr32( once, 2 );
    return 1;
}

/* interlocked singly linked lists (SLIST_HEADER: Next, Depth, Sequence), one thread here */
SHIM(InitializeSListHead) { wr64( A(0), 0 ); return 0; }
SHIM(InterlockedPushEntrySList)
{
    uint32_t h = A(0), e = A(1), first = rd32( h );
    wr32( e, first ); wr32( h, e ); wr16( h + 4, rd16( h + 4 ) + 1 ); wr16( h + 6, rd16( h + 6 ) + 1 );
    return first;
}
SHIM(InterlockedPopEntrySList)
{
    uint32_t h = A(0), first = rd32( h );
    if (first) { wr32( h, rd32( first ) ); wr16( h + 4, rd16( h + 4 ) - 1 ); wr16( h + 6, rd16( h + 6 ) + 1 ); }
    return first;
}
SHIM(InterlockedFlushSList) { uint32_t h = A(0), first = rd32( h ); wr32( h, 0 ); wr16( h + 4, 0 ); return first; }
SHIM(QueryDepthSList) { return rd16( A(0) + 4 ); }

/* strings and locales: ASCII and Latin-1 */
SHIM(MultiByteToWideChar)
{
    uint32_t src = A(2), dst = A(4), out = A(5); int len = A(3), i, n;
    n = len == -1 ? (int)strlen( ptr( src ) ) + 1 : len;
    if (!out) return n;
    if (n > (int)out) { set_last_error( 122 ); return 0; }
    for (i = 0; i < n; i++) wr16( dst + 2 * i, *(unsigned char *)ptr( src + i ) );
    return n;
}
SHIM(WideCharToMultiByte)
{
    uint32_t src = A(2), dst = A(4), out = A(5); int len = A(3), i, n = 0;
    if (len == -1) { while (rd16( src + 2 * n )) n++; n++; } else n = len;
    if (!out) return n;
    if (n > (int)out) { set_last_error( 122 ); return 0; }
    for (i = 0; i < n; i++) { uint16_t ch = rd16( src + 2 * i ); *(char *)ptr( dst + i ) = ch < 256 ? ch : '?'; }
    return n;
}
SHIM(GetStringTypeW)
{
    uint32_t type = A(0), src = A(1), out = A(3); int len = A(2), i;
    if (len == -1) { len = 0; while (rd16( src + 2 * len )) len++; len++; }
    for (i = 0; i < len; i++)
    {
        wint_t ch = rd16( src + 2 * i ); uint16_t t = 0;
        if (type == 1)
        {
            if (iswupper( ch )) t |= 0x001;
            if (iswlower( ch )) t |= 0x002;
            if (iswdigit( ch )) t |= 0x004;
            if (iswspace( ch )) t |= 0x008;
            if (iswpunct( ch )) t |= 0x010;
            if (iswcntrl( ch )) t |= 0x020;
            if (ch == ' ' || ch == '\t') t |= 0x040;
            if (iswxdigit( ch )) t |= 0x080;
            if (iswalpha( ch )) t |= 0x100;
            if (iswprint( ch ) || iswspace( ch ) ) t |= ch ? 0x200 : 0;   /* C1_DEFINED */
        }
        wr16( out + 2 * i, t );
    }
    return 1;
}
SHIM(LCMapStringEx)
{
    uint32_t flags = A(1), src = A(2), dst = A(4); int len = A(3), out = A(5), i;
    if (len == -1) { len = 0; while (rd16( src + 2 * len )) len++; len++; }
    if (!out) return len;
    if (len > out) { set_last_error( 122 ); return 0; }
    for (i = 0; i < len; i++)
    {
        wint_t ch = rd16( src + 2 * i );
        if (flags & 0x100) ch = towlower( ch ); else if (flags & 0x200) ch = towupper( ch );
        wr16( dst + 2 * i, ch );
    }
    return len;
}
SHIM(CompareStringEx)
{
    uint32_t s1 = A(2), s2 = A(4); int n1 = A(3), n2 = A(5), i;
    if (n1 == -1) { n1 = 0; while (rd16( s1 + 2 * n1 )) n1++; }
    if (n2 == -1) { n2 = 0; while (rd16( s2 + 2 * n2 )) n2++; }
    for (i = 0; i < n1 && i < n2; i++)
    {
        uint16_t a = rd16( s1 + 2 * i ), b = rd16( s2 + 2 * i );
        if (a != b) return a < b ? 1 : 3;
    }
    return n1 < n2 ? 1 : n1 > n2 ? 3 : 2;
}
SHIM(GetCPInfo)
{
    uint32_t info = A(1);
    memset( ptr( info ), 0, 20 );
    wr32( info, 1 ); *(char *)ptr( info + 4 ) = '?';
    return 1;
}
SHIM(GetUserDefaultLocaleName)
{
    static const char name[] = "en-US"; uint32_t i, out = A(0);
    if (A(1) < sizeof(name)) return 0;
    for (i = 0; i < sizeof(name); i++) wr16( out + 2 * i, name[i] );
    return sizeof(name);
}

/* Windows Runtime strings, enough for HSTRING references */
SHIM(WindowsCreateStringReference)
{
    uint32_t header = A(2);
    memset( ptr( header ), 0, 20 );
    wr32( header, 1 ); wr32( header + 4, A(1) ); wr32( header + 8, A(1) ); wr32( header + 12, A(0) );
    wr32( A(3), A(1) ? header : 0 );
    return 0;
}
SHIM(WindowsGetStringRawBuffer)
{
    static uint32_t empty;
    uint32_t s = A(0);
    if (!empty) empty = guest_alloc( 2 );
    if (A(1)) wr32( A(1), s ? rd32( s + 4 ) : 0 );
    return s ? rd32( s + 12 ) : empty;
}

SHIM(RtlPcToFileHeader)
{
    uint32_t pc = A(0), i;
    for (i = 0; i < (uint32_t)image_count; i++)
        if (pc >= images[i].base && pc < images[i].base + images[i].size) { wr32( A(1), images[i].base ); return images[i].base; }
    wr32( A(1), 0 );
    return 0;
}

SHIM(RaiseException)
{
    fprintf( stderr, "armpe: RaiseException %#x flags %#x from %#x\n", A(0), A(1), c->r[14] );
    exit( 3 );
}

static const struct { const char *name; shim_fn fn; } shim_table[] =
{
#define S(n) { #n, shim_##n }
    S(GetLastError), S(SetLastError), S(GetCurrentProcessId), S(GetCurrentThreadId), S(GetCurrentProcess),
    S(GetCurrentThread), S(IsProcessorFeaturePresent), S(GetProcessHeap), S(HeapAlloc), S(HeapSize), S(HeapReAlloc),
    S(GetStdHandle), S(WriteFile), S(ExitProcess), S(GetCommandLineW), S(GetSystemTimeAsFileTime), S(GetTickCount64),
    S(QueryPerformanceCounter), S(QueryPerformanceFrequency), S(GetNativeSystemInfo), S(GetLocalTime),
    S(GetTimeZoneInformation), S(OutputDebugStringW), S(FlsAlloc), S(FlsFree), S(FlsGetValue), S(FlsSetValue),
    S(InitOnceExecuteOnce), S(InitializeSListHead), S(InterlockedPushEntrySList), S(InterlockedPopEntrySList),
    S(InterlockedFlushSList), S(QueryDepthSList), S(MultiByteToWideChar), S(WideCharToMultiByte), S(GetStringTypeW),
    S(LCMapStringEx), S(CompareStringEx), S(GetCPInfo), S(GetUserDefaultLocaleName), S(WindowsCreateStringReference),
    S(WindowsGetStringRawBuffer), S(RaiseException), S(RtlPcToFileHeader),
#undef S
    /* one thread: locks, events and semaphores always succeed at once */
    { "InitializeCriticalSectionEx", ret_true }, { "EnterCriticalSection", ret_zero }, { "LeaveCriticalSection", ret_zero },
    { "TryEnterCriticalSection", ret_true }, { "DeleteCriticalSection", ret_zero }, { "CreateEventExW", ret_true },
    { "CreateSemaphoreExW", ret_true }, { "SetEvent", ret_true }, { "ReleaseSemaphore", ret_true },
    { "WaitForSingleObjectEx", ret_zero }, { "WaitForMultipleObjectsEx", ret_zero }, { "CloseHandle", ret_true },
    { "DuplicateHandle", ret_true }, { "FlushProcessWriteBuffers", ret_zero },
    { "EncodePointer", ret_arg0 }, { "DecodePointer", ret_arg0 }, { "IsDebuggerPresent", ret_zero },
    { "HeapFree", ret_true }, { "IsValidCodePage", ret_true }, { "IsValidLocaleName", ret_true },
    { "RoInitialize", ret_zero }, { "RoUninitialize", ret_zero }, { "RoGetActivationFactory", ret_notimpl },
    { "CoCreateFreeThreadedMarshaler", ret_notimpl }, { "WindowsDeleteString", ret_zero },
    { "WindowsStringHasEmbeddedNull", ret_zero }, { "CreateFile2", ret_invalid_handle },
    { "FindFirstFileExW", ret_invalid_handle }, { "GetFileAttributesExW", ret_fail_notfound },
    { "GetLocaleInfoEx", ret_fail_notfound },
};

static uint64_t unimplemented( struct arm_cpu *c ) { return 0; }

static uint32_t make_thunk( const char *dll, const char *name )
{
    unsigned i, n = thunk_count++;
    if (n >= MAX_THUNKS) { fprintf( stderr, "armpe: too many thunks\n" ); exit( 1 ); }
    thunks[n].name = strdup( name );
    thunks[n].fn = unimplemented;
    for (i = 0; i < sizeof(shim_table) / sizeof(shim_table[0]); i++)
        if (!strcmp( shim_table[i].name, name )) thunks[n].fn = shim_table[i].fn;
    if (thunks[n].fn == unimplemented && verbose) fprintf( stderr, "armpe: %s!%s is not implemented (returns 0)\n", dll, name );
    return (THUNK_BASE + 4 * n) | 1;
}

/* ---- loading ---- */

static struct image *load_image( const char *path, const char *const *dll_paths, int dll_count );

static struct image *find_or_load( const char *dll, const char *const *dll_paths, int dll_count )
{
    int i;
    for (i = 0; i < image_count; i++) if (name_eq( images[i].name, dll )) return &images[i];
    for (i = 0; i < dll_count; i++)
    {
        const char *base = strrchr( dll_paths[i], '/' );
        if (name_eq( base ? base + 1 : dll_paths[i], dll )) return load_image( dll_paths[i], dll_paths, dll_count );
    }
    return NULL;
}

static struct image *load_image( const char *path, const char *const *dll_paths, int dll_count )
{
    FILE *f = fopen( path, "rb" );
    long len; unsigned char *d; uint32_t pe, opt, base, size, nsec, osz, i, delta;
    struct image *im;

    if (!f) { perror( path ); exit( 1 ); }
    fseek( f, 0, SEEK_END ); len = ftell( f ); fseek( f, 0, SEEK_SET );
    d = malloc( len ); if (fread( d, 1, len, f ) != (size_t)len) exit( 1 ); fclose( f );
    pe = *(uint32_t *)(d + 0x3c);
    if (memcmp( d + pe, "PE\0\0", 4 ) || *(uint16_t *)(d + pe + 4) != 0x1c4)
    { fprintf( stderr, "armpe: %s is not an ARM (ARMNT) PE image\n", path ); exit( 1 ); }
    nsec = *(uint16_t *)(d + pe + 6); osz = *(uint16_t *)(d + pe + 20); opt = pe + 24;
    base = *(uint32_t *)(d + opt + 28); size = *(uint32_t *)(d + opt + 56);

    im = &images[image_count++];
    snprintf( im->name, sizeof(im->name), "%s", strrchr( path, '/' ) ? strrchr( path, '/' ) + 1 : path );
    im->is_dll = (*(uint16_t *)(d + pe + 22) & 0x2000) != 0;
    {
        static uint32_t next_free = 0x20000000;
        uint32_t want = base;
        while (!map_try( base, (size + 0xfff) & ~0xfff ))   /* taken: somewhere else, relocated below */
        {
            base = next_free; next_free += (size + 0xffff) & ~0xffff;
            if (next_free >= STACK_TOP - STACK_SIZE) { fprintf( stderr, "armpe: no room for %s\n", path ); exit( 1 ); }
        }
        delta = base - want;
    }
    im->base = base; im->size = size;
    memcpy( ptr( base ), d, *(uint32_t *)(d + opt + 60) );
    for (i = 0; i < nsec; i++)
    {
        unsigned char *s = d + opt + osz + 40 * i;
        uint32_t va = *(uint32_t *)(s + 12), raw = *(uint32_t *)(s + 16), rawp = *(uint32_t *)(s + 20);
        if (raw) memcpy( ptr( base + va ), d + rawp, raw );
    }
    if (delta && *(uint32_t *)(d + opt + 96 + 5 * 8))   /* base relocations */
    {
        uint32_t r = base + *(uint32_t *)(d + opt + 96 + 5 * 8), end = r + *(uint32_t *)(d + opt + 96 + 5 * 8 + 4);
        while (r < end && rd32( r + 4 ))
        {
            uint32_t page = base + rd32( r ), count = (rd32( r + 4 ) - 8) / 2, k;
            for (k = 0; k < count; k++)
            {
                uint16_t e = rd16( r + 8 + 2 * k );
                uint32_t a = page + (e & 0xfff);
                switch (e >> 12)
                {
                case 0: break;
                case 3: wr32( a, rd32( a ) + delta ); break;                  /* HIGHLOW */
                case 7: mov32_set( a, mov32_get( a ) + delta ); break;        /* THUMB_MOV32 */
                default: fprintf( stderr, "armpe: %s: relocation type %u not supported\n", path, e >> 12 ); exit( 1 );
                }
            }
            r += rd32( r + 4 );
        }
        if (verbose) fprintf( stderr, "armpe: %s relocated by %#x\n", path, delta );
    }
    im->entry = *(uint32_t *)(d + opt + 16) ? base + *(uint32_t *)(d + opt + 16) : 0;
    im->export_dir = *(uint32_t *)(d + opt + 96) ? base + *(uint32_t *)(d + opt + 96) : 0;

    /* imports: our images' exports, or shims */
    if (*(uint32_t *)(d + opt + 104))
    {
        uint32_t desc = base + *(uint32_t *)(d + opt + 104);
        for (; rd32( desc + 12 ); desc += 20)
        {
            const char *dll = ptr( base + rd32( desc + 12 ) );
            uint32_t ilt = base + (rd32( desc ) ? rd32( desc ) : rd32( desc + 16 )), iat = base + rd32( desc + 16 );
            struct image *dep = find_or_load( dll, dll_paths, dll_count );
            for (; rd32( ilt ); ilt += 4, iat += 4)
            {
                uint32_t e = rd32( ilt ), addr = 0;
                const char *name = (e & 0x80000000) ? "(ordinal)" : ptr( base + e + 2 );
                if (dep) addr = find_export( dep, name );
                if (dep && !addr) fprintf( stderr, "armpe: %s has no export %s\n", dll, name );
                if (!addr) addr = make_thunk( dll, name );
                wr32( iat, addr );
            }
        }
    }
    free( d );
    init_order[init_count++] = im;
    if (verbose) fprintf( stderr, "armpe: %s at %#x, entry %#x\n", im->name, im->base, im->entry );
    return im;
}

/* ---- running ---- */

static double now(void) { struct timespec t; clock_gettime( CLOCK_MONOTONIC, &t ); return t.tv_sec + t.tv_nsec / 1e9; }

static uint32_t guest_call( struct arm_cpu *c, uint32_t fn, int n, const uint32_t *args )
{
    struct arm_cpu saved = *c;
    uint32_t sp = (c->r[13] - 64) & ~7u, ret;
    int i;

    if (n > 4) { sp -= ((n - 4) * 4 + 7) & ~7u; for (i = 4; i < n; i++) wr32( sp + 4 * (i - 4), args[i] ); }
    for (i = 0; i < n && i < 4; i++) c->r[i] = args[i];
    c->r[13] = sp;
    c->r[14] = THUNK_BASE | 1;
    c->r[15] = fn & ~1u;
    c->thumb = 1;
    c->it = 0;
    for (;;)
    {
        enum arm_stop stop = arm_run( c, ~0ull >> 1 );
        uint32_t pc = c->r[15];
        if (stop == ARM_STOP_UDF && pc >= THUNK_BASE && pc < THUNK_BASE + 4 * MAX_THUNKS)
        {
            unsigned idx = (pc - THUNK_BASE) / 4;
            uint32_t lr = c->r[14];
            uint64_t r;
            if (!idx) break;
            thunks[idx].calls++;
            if (verbose) fprintf( stderr, "armpe: %s(%#x, %#x, %#x, %#x) from %#x\n", thunks[idx].name,
                                  c->r[0], c->r[1], c->r[2], c->r[3], lr );
            r = thunks[idx].fn( c );
            c->r[0] = (uint32_t)r; c->r[1] = r >> 32;
            c->r[15] = lr & ~1u; c->thumb = lr & 1;
            continue;
        }
        fprintf( stderr, "armpe: stopped (%d) at %#x, instruction %#x, after %llu instructions\n", stop, pc,
                 c->stop_info, (unsigned long long)c->steps );
        for (i = 0; i < 16; i++) fprintf( stderr, "  r%d=%08x%s", i, c->r[i], i % 4 == 3 ? "\n" : "" );
        exit( 4 );
    }
    ret = c->r[0];
    saved.steps = c->steps;
    *c = saved;
    return ret;
}

static struct arm_cpu cpu;

static void on_fault( int sig, siginfo_t *info, void *context )
{
    int i;
    fprintf( stderr, "armpe: guest memory fault at %p, pc %#x, after %llu instructions\n", info->si_addr, cpu.r[15],
             (unsigned long long)cpu.steps );
    for (i = 0; i < 16; i++) fprintf( stderr, "  r%d=%08x%s", i, cpu.r[i], i % 4 == 3 ? "\n" : "" );
    _exit( 6 );
}

int main( int argc, char **argv )
{
    struct sigaction sa = { 0 };
    const char *dlls[16];
    int i, dll_count = 0, argi = 1;
    struct image *exe;
    double t0;

    while (argi < argc && argv[argi][0] == '-')
    {
        if (!strcmp( argv[argi], "-v" )) verbose = 1;
        else if (!strcmp( argv[argi], "-t" )) timings = 1;
        argi++;
    }
    if (argi >= argc) { fprintf( stderr, "usage: armpe [-v] [-t] PROGRAM.EXE [DLL...]\n" ); return 1; }
    for (i = argi + 1; i < argc && dll_count < 16; i++) dlls[dll_count++] = argv[i];

    sa.sa_sigaction = on_fault; sa.sa_flags = SA_SIGINFO;
    sigaction( SIGSEGV, &sa, NULL ); sigaction( SIGBUS, &sa, NULL );
    map_fixed( STACK_TOP - STACK_SIZE, STACK_SIZE );
    map_fixed( TEB_ADDR, 0x2000 );
    map_fixed( HEAP_BASE, HEAP_SIZE );
    map_fixed( THUNK_BASE, 4 * MAX_THUNKS );
    for (i = 0; i < MAX_THUNKS; i++) { wr16( THUNK_BASE + 4 * i, 0xdefe ); wr16( THUNK_BASE + 4 * i + 2, 0xbf00 ); }
    wr32( TEB_ADDR + 0x04, STACK_TOP ); wr32( TEB_ADDR + 0x08, STACK_TOP - STACK_SIZE );
    wr32( TEB_ADDR + 0x18, TEB_ADDR ); wr32( TEB_ADDR + 0x20, getpid() ); wr32( TEB_ADDR + 0x24, getpid() + 1 );
    wr32( TEB_ADDR + 0x30, PEB_ADDR ); wr32( PEB_ADDR + 0x18, PROCESS_HEAP );
    cpu.tpidrurw = TEB_ADDR;
    cpu.r[13] = STACK_TOP - 16;

    t0 = now();
    exe = load_image( argv[argi], dlls, dll_count );
    wr32( PEB_ADDR + 0x08, exe->base );
    for (i = 0; i < dll_count; i++)   /* DLLs named but not imported start too */
    {
        const char *base = strrchr( dlls[i], '/' );
        find_or_load( base ? base + 1 : dlls[i], dlls, dll_count );
    }
    if (timings) fprintf( stderr, "armpe: loaded in %.3f s\n", now() - t0 );

    for (i = 0; i < init_count; i++)
    {
        struct image *im = init_order[i];
        uint32_t args[3] = { im->base, 1 /* DLL_PROCESS_ATTACH */, 0 }, ok;
        uint64_t steps = cpu.steps;
        if (!im->is_dll || !im->entry) continue;
        t0 = now();
        ok = guest_call( &cpu, im->entry, 3, args );
        if (timings || verbose)
            fprintf( stderr, "armpe: %s DllMain -> %u: %llu instructions in %.3f ms\n", im->name, ok,
                     (unsigned long long)(cpu.steps - steps), (now() - t0) * 1000 );
        if (!ok) { fprintf( stderr, "armpe: %s failed to start\n", im->name ); return 5; }
    }
    t0 = start_time = now();
    {
        uint64_t steps = cpu.steps;
        uint32_t ret = guest_call( &cpu, exe->entry, 0, NULL );
        double t = now() - t0;
        if (timings) fprintf( stderr, "armpe: entry returned %u: %llu instructions in %.3f s (%.1f million/s)\n", ret,
                              (unsigned long long)(cpu.steps - steps), t, (cpu.steps - steps) / t / 1e6 );
        if (verbose) for (i = 1; i < (int)thunk_count; i++)
            if (thunks[i].calls) fprintf( stderr, "armpe: %6lu %s\n", thunks[i].calls, thunks[i].name );
        return ret;
    }
}
