/*
 * The C runtime functions the ARM JIT's C++ code (and libstdc++) needs, over ntdll: wowarmhw.dll loads before the
 * C runtime and may import only ntdll and wow64.
 *
 * Copyright 2026 wine-pogue contributors
 *
 * This library is free software; you can redistribute it and/or modify it under the terms of the GNU Lesser
 * General Public License as published by the Free Software Foundation; either version 2.1 of the License, or (at
 * your option) any later version.
 */
#include <stddef.h>
#include <stdint.h>
#include <string.h>

__declspec(dllimport) void * __stdcall RtlAllocateHeap( void *heap, unsigned long flags, size_t size );
__declspec(dllimport) void * __stdcall RtlReAllocateHeap( void *heap, unsigned long flags, void *ptr, size_t size );
__declspec(dllimport) unsigned char __stdcall RtlFreeHeap( void *heap, unsigned long flags, void *ptr );
__declspec(dllimport) long __stdcall NtTerminateProcess( void *process, long status );

__declspec(dllimport) void * __stdcall RtlCreateHeap( unsigned long flags, void *base, size_t reserve, size_t commit,
                                                       void *lock, void *params );
__declspec(dllimport) long __stdcall NtYieldExecution( void );

/* the JIT's heap: its own, unserialized, behind a spin lock that yields. The process heap's lock (a critical section)
 * waits on the thread's alert, which the ARM program's waits share: taken while the program is being woken (the JIT
 * compiles code between the program's queueing for a wake-up and its wait), it would swallow the wake-up. */
static volatile long heap_lock;

#ifdef __aarch64__
#define cpu_pause() __asm__ __volatile__( "yield" )
#else
#define cpu_pause() __builtin_ia32_pause()
#endif

static void lock_heap( void )
{
    unsigned int spins = 0;
    while (__atomic_exchange_n( &heap_lock, 1, __ATOMIC_ACQUIRE ))
        while (__atomic_load_n( &heap_lock, __ATOMIC_RELAXED ))
            if (++spins > 64) NtYieldExecution(); else cpu_pause();
}
static void unlock_heap( void ) { __atomic_store_n( &heap_lock, 0, __ATOMIC_RELEASE ); }

static void *process_heap( void )
{
    static void *heap;
    void *h = __atomic_load_n( &heap, __ATOMIC_ACQUIRE );
    if (!h)
    {
        h = RtlCreateHeap( 0x2 /* HEAP_GROWABLE */ | 0x1 /* HEAP_NO_SERIALIZE */, NULL, 0, 0, NULL, NULL );
        __atomic_store_n( &heap, h, __ATOMIC_RELEASE );   /* called under heap_lock */
    }
    return h;
}

/* Small blocks come from size classes (16 bytes apart, up to 2 KB) with a free list each, carved from 64 KB chunks
 * of the heap and kept for reuse; the heap itself serves only big blocks. The JIT allocates and frees huge numbers
 * of small objects while it compiles, and an unserialized Wine heap has no low-fragmentation front end: every
 * allocation searched long free lists (a tenth of an ARM game's time, half of its loading thread's). There are 16
 * arenas, each behind a spin lock of its own and picked by the thread's id, as every thread compiles code (a game
 * has dozens) and one lock for all of them took a tenth of the time again. A block goes back to its own arena. Each
 * block has a 16-byte header: its size class (0: a heap block) and its arena. */
#define SMALL_STEP 16
#define SMALL_MAX 2048
#define SMALL_CLASSES (SMALL_MAX / SMALL_STEP)
#define CHUNK_SIZE 65536
#define HEADER 16
#define ARENAS 16
struct arena
{
    volatile long lock;
    char *chunk_pos, *chunk_end;
    void *free_lists[SMALL_CLASSES + 1];
} __attribute__((aligned(64)));
static struct arena arenas[ARENAS];

static void lock_arena( struct arena *a )
{
    unsigned int spins = 0;
    while (__atomic_exchange_n( &a->lock, 1, __ATOMIC_ACQUIRE ))
        while (__atomic_load_n( &a->lock, __ATOMIC_RELAXED ))
            if (++spins > 64) NtYieldExecution(); else cpu_pause();
}
static void unlock_arena( struct arena *a ) { __atomic_store_n( &a->lock, 0, __ATOMIC_RELEASE ); }

static unsigned int thread_arena( void )
{
    unsigned long long tid;   /* the TEB's ClientId.UniqueThread */
#ifdef __aarch64__
    void *teb;
    __asm__( "mov %0, x18" : "=r"(teb) );
    tid = *(unsigned long long *)((char *)teb + 0x48);
#else
    __asm__( "movq %%gs:0x48, %0" : "=r"(tid) );
#endif
    return (unsigned int)(tid >> 2) % ARENAS;
}

static void *heap_alloc( size_t size )
{
    void *p;
    lock_heap();
    p = RtlAllocateHeap( process_heap(), 0, size );
    unlock_heap();
    return p;
}

void *malloc( size_t size )
{
    size_t cls = size ? (size + SMALL_STEP - 1) / SMALL_STEP : 1;
    unsigned int n;
    struct arena *a;
    char *block;

    if (cls > SMALL_CLASSES)
    {
        if (!(block = heap_alloc( size + HEADER ))) return NULL;
        ((size_t *)block)[0] = 0;
        return block + HEADER;
    }
    n = thread_arena();
    a = &arenas[n];
    lock_arena( a );
    if ((block = a->free_lists[cls]))
        a->free_lists[cls] = *(void **)(block + HEADER);
    else
    {
        if (a->chunk_end - a->chunk_pos < (ptrdiff_t)(cls * SMALL_STEP + HEADER))
        {
            if (!(a->chunk_pos = heap_alloc( CHUNK_SIZE ))) { a->chunk_end = NULL; unlock_arena( a ); return NULL; }
            a->chunk_end = a->chunk_pos + CHUNK_SIZE;
        }
        block = a->chunk_pos;
        a->chunk_pos += cls * SMALL_STEP + HEADER;
        ((size_t *)block)[0] = cls;
        ((size_t *)block)[1] = n;
    }
    unlock_arena( a );
    return block + HEADER;
}
void *calloc( size_t n, size_t size )
{
    void *p;
    if (size && n > (size_t)-1 / size) return NULL;
    p = malloc( n * size );
    __asm__( "" : "+r" (p) );   /* else GCC makes malloc + memset a call to calloc: this one, forever */
    if (p) memset( p, 0, n * size );
    return p;
}
void free( void *ptr )
{
    char *block;
    size_t cls;
    struct arena *a;

    if (!ptr) return;
    block = (char *)ptr - HEADER;
    if (!(cls = ((size_t *)block)[0]))
    {
        lock_heap();
        RtlFreeHeap( process_heap(), 0, block );
        unlock_heap();
        return;
    }
    a = &arenas[((size_t *)block)[1]];
    lock_arena( a );
    *(void **)ptr = a->free_lists[cls];
    a->free_lists[cls] = block;
    unlock_arena( a );
}
void *realloc( void *ptr, size_t size )
{
    char *block;
    void *p;
    size_t cls;
    if (!ptr) return malloc( size );
    if (!size) { free( ptr ); return NULL; }
    block = (char *)ptr - HEADER;
    cls = ((size_t *)block)[0];
    if (cls && size <= cls * SMALL_STEP) return ptr;
    if (!cls && size > SMALL_MAX)
    {
        lock_heap();
        p = RtlReAllocateHeap( process_heap(), 0, block, size + HEADER );
        unlock_heap();
        return p ? (char *)p + HEADER : NULL;
    }
    if (!(p = malloc( size ))) return NULL;
    /* a heap block shrinking into a small one copies what fits */
    memcpy( p, ptr, cls && cls * SMALL_STEP < size ? cls * SMALL_STEP : size );
    free( ptr );
    return p;
}

/* aligned blocks keep the start of the underlying block just before them */
void *_aligned_malloc( size_t size, size_t align )
{
    char *base, *p;
    if (align < sizeof(void *)) align = sizeof(void *);
    if (!(base = malloc( size + align + sizeof(void *) ))) return NULL;
    p = (char *)(((uintptr_t)base + sizeof(void *) + align - 1) & ~(uintptr_t)(align - 1));
    ((void **)p)[-1] = base;
    return p;
}
void _aligned_free( void *ptr ) { if (ptr) free( ((void **)ptr)[-1] ); }

__declspec(dllimport) int __cdecl __wine_dbg_output( const char * );

void abort( void )
{
    __wine_dbg_output( "wowarmhw: the ARM JIT stopped the process (abort)\n" );
    NtTerminateProcess( (void *)-1, 3 );
    for (;;);
}

void *__mingw_aligned_malloc( size_t size, size_t align ) { return _aligned_malloc( size, align ); }
void __mingw_aligned_free( void *ptr ) { _aligned_free( ptr ); }

/* the rest of what libstdc++, libgcc and xbyak call: kernel32's functions over ntdll (their __imp_ pointers, as
 * the code calls them through an import), and a C runtime without files or locales */

typedef long NTSTATUS;
typedef struct { unsigned short Length, MaximumLength; void *Buffer; } UNICODE_STRING_;
typedef struct { unsigned long code, flags; void *record, *address; unsigned long count; uintptr_t info[15]; } EXCEPTION_RECORD_;

__declspec(dllimport) NTSTATUS __stdcall NtAllocateVirtualMemory( void *, void **, uintptr_t, size_t *, unsigned long, unsigned long );
__declspec(dllimport) NTSTATUS __stdcall NtAllocateVirtualMemoryEx( void *, void **, size_t *, unsigned long, unsigned long, void *, unsigned long );
__declspec(dllimport) NTSTATUS __stdcall NtFreeVirtualMemory( void *, void **, size_t *, unsigned long );
__declspec(dllimport) NTSTATUS __stdcall NtProtectVirtualMemory( void *, void **, size_t *, unsigned long, unsigned long * );
__declspec(dllimport) NTSTATUS __stdcall NtCreateSemaphore( void **, unsigned long, void *, long, long );
__declspec(dllimport) NTSTATUS __stdcall NtReleaseSemaphore( void *, unsigned long, unsigned long * );
__declspec(dllimport) NTSTATUS __stdcall NtWaitForSingleObject( void *, unsigned char, const int64_t * );
__declspec(dllimport) NTSTATUS __stdcall NtClose( void * );
__declspec(dllimport) NTSTATUS __stdcall NtDelayExecution( unsigned char, const int64_t * );
__declspec(dllimport) unsigned long __stdcall RtlNtStatusToDosError( NTSTATUS );
__declspec(dllimport) void __stdcall RtlRaiseException( EXCEPTION_RECORD_ * );
__declspec(dllimport) void __stdcall RtlAcquirePebLock( void );
__declspec(dllimport) void __stdcall RtlReleasePebLock( void );
__declspec(dllimport) unsigned long __stdcall RtlFindClearBitsAndSet( void *, unsigned long, unsigned long );
__declspec(dllimport) void __stdcall RtlClearBits( void *, unsigned long, unsigned long );
__declspec(dllimport) unsigned long __stdcall RtlRandomEx( unsigned long * );
__declspec(dllimport) int __cdecl _vsnprintf( char *, size_t, const char *, __builtin_va_list );

#ifdef __aarch64__
static inline char *teb( void ) { char *t; __asm__( "mov %0, x18" : "=r" (t) ); return t; }
#else
static inline char *teb( void ) { char *t; __asm__( "movq %%gs:0x30,%0" : "=r" (t) ); return t; }
#endif
#define LAST_ERROR (*(unsigned long *)(teb() + 0x68))
#define TLS_SLOTS ((void **)(teb() + 0x1480))
#define TLS_BITMAP (*(void **)(*(char **)(teb() + 0x60) + 0x78))

static int set_status( NTSTATUS status ) { if (status) LAST_ERROR = RtlNtStatusToDosError( status ); return !status; }

static unsigned long __stdcall k32_GetLastError( void ) { return LAST_ERROR; }
static void __stdcall k32_SetLastError( unsigned long e ) { LAST_ERROR = e; }
static unsigned long __stdcall k32_GetCurrentThreadId( void ) { return (unsigned long)*(uintptr_t *)(teb() + 0x48); }

static void __stdcall k32_GetSystemInfo( void *p )
{
    struct { unsigned short arch, reserved; unsigned long page; void *min, *max; uintptr_t mask; unsigned long count,
             type, granularity; unsigned short level, revision; } *info = p;
    memset( info, 0, sizeof(*info) );
#ifdef __aarch64__
    info->arch = 12;   /* ARM64 */
#else
    info->arch = 9;   /* x64 */
#endif
    info->page = 0x1000;
    info->min = (void *)0x10000;
    info->max = (void *)0x7ffffffeffff;
    info->mask = 1;
    info->count = 1;
#ifdef __aarch64__
    info->type = 0;
#else
    info->type = 8664;
#endif
    info->granularity = 0x10000;
}

/* new reservations (the code caches) go above 4 GB: below is the ARM program's address space, which a JIT per
 * thread would use up */
static void * __stdcall k32_VirtualAlloc( void *addr, size_t size, unsigned long type, unsigned long protect )
{
    if (!addr && (type & (0x2000 /* MEM_RESERVE */ | 0x1000 /* MEM_COMMIT, which reserves too without an address */)))
    {
        struct { void *lowest, *highest; size_t alignment; } req = { (void *)0x100000000ull, NULL, 0 };
        struct { uint64_t type; void *ptr; } param = { 1 /* MemExtendedParameterAddressRequirements */, &req };
        return set_status( NtAllocateVirtualMemoryEx( (void *)-1, &addr, &size, type, protect, &param, 1 )) ? addr : NULL;
    }
    return set_status( NtAllocateVirtualMemory( (void *)-1, &addr, 0, &size, type, protect )) ? addr : NULL;
}
static int __stdcall k32_VirtualFree( void *addr, size_t size, unsigned long type )
{
    return set_status( NtFreeVirtualMemory( (void *)-1, &addr, &size, type ));
}
static int __stdcall k32_VirtualProtect( void *addr, size_t size, unsigned long protect, unsigned long *old )
{
    unsigned long dummy;
    return set_status( NtProtectVirtualMemory( (void *)-1, &addr, &size, protect, old ? old : &dummy ));
}

static void __stdcall k32_RaiseException( unsigned long code, unsigned long flags, unsigned long count, const uintptr_t *args )
{
    EXCEPTION_RECORD_ rec = { code, flags & 1, NULL, __builtin_return_address( 0 ), 0 };
    if (args) { rec.count = count > 15 ? 15 : count; memcpy( rec.info, args, rec.count * sizeof(*args) ); }
    RtlRaiseException( &rec );
}

static void * __stdcall k32_CreateSemaphoreW( void *sa, long initial, long max, const void *name )
{
    void *h = NULL;
    return set_status( NtCreateSemaphore( &h, 0x1f0003, NULL, initial, max )) ? h : NULL;
}
static int __stdcall k32_ReleaseSemaphore( void *h, long count, long *prev )
{
    return set_status( NtReleaseSemaphore( h, count, (unsigned long *)prev ));
}
static unsigned long __stdcall k32_WaitForSingleObject( void *h, unsigned long ms )
{
    int64_t t = -(int64_t)ms * 10000;
    NTSTATUS status = NtWaitForSingleObject( h, 0, ms == ~0ul ? NULL : &t );
    if (status < 0) { set_status( status ); return ~0ul; }
    return status;
}
static int __stdcall k32_CloseHandle( void *h ) { return set_status( NtClose( h )); }
static void __stdcall k32_Sleep( unsigned long ms ) { int64_t t = -(int64_t)ms * 10000; NtDelayExecution( 0, &t ); }

static unsigned long __stdcall k32_TlsAlloc( void )
{
    unsigned long i;
    RtlAcquirePebLock();
    i = RtlFindClearBitsAndSet( TLS_BITMAP, 1, 1 );
    RtlReleasePebLock();
    if (i != ~0ul) TLS_SLOTS[i] = NULL;
    return i;
}
static int __stdcall k32_TlsFree( unsigned long i )
{
    RtlAcquirePebLock();
    RtlClearBits( TLS_BITMAP, i, 1 );
    RtlReleasePebLock();
    return 1;
}
static void * __stdcall k32_TlsGetValue( unsigned long i ) { LAST_ERROR = 0; return i < 64 ? TLS_SLOTS[i] : NULL; }
static int __stdcall k32_TlsSetValue( unsigned long i, void *v ) { if (i >= 64) return 0; TLS_SLOTS[i] = v; return 1; }
static int __stdcall k32_WriteConsoleW( void *h, const void *s, unsigned long n, unsigned long *written, void *r )
{
    if (written) *written = n;
    return 1;
}

#define IMP( name ) void *__imp_##name = (void *)k32_##name
IMP( GetLastError ); IMP( SetLastError ); IMP( GetCurrentThreadId ); IMP( GetSystemInfo ); IMP( VirtualAlloc );
IMP( VirtualFree ); IMP( VirtualProtect ); IMP( RaiseException ); IMP( CreateSemaphoreW ); IMP( ReleaseSemaphore );
IMP( WaitForSingleObject ); IMP( CloseHandle ); IMP( Sleep ); IMP( TlsAlloc ); IMP( TlsFree ); IMP( TlsGetValue );
IMP( TlsSetValue ); IMP( WriteConsoleW );

#ifdef __aarch64__
/* libc++'s thread support (llvm-mingw, aarch64): kernel32's locks, condition variables and one-time initialization
 * as spin locks that yield, never a wait on the thread's alert (see lock_heap) */
__declspec(dllimport) NTSTATUS __stdcall NtQuerySystemTime( int64_t * );
__declspec(dllimport) NTSTATUS __stdcall NtQueryPerformanceCounter( int64_t *, int64_t * );

static void spin_lock( volatile long *l )
{
    unsigned int spins = 0;
    while (__atomic_exchange_n( l, 1, __ATOMIC_ACQUIRE ))
        while (__atomic_load_n( l, __ATOMIC_RELAXED ))
            if (++spins > 64) NtYieldExecution(); else cpu_pause();
}
static void spin_unlock( volatile long *l ) { __atomic_store_n( l, 0, __ATOMIC_RELEASE ); }

static void __stdcall k32_InitializeSRWLock( void **lock ) { *lock = 0; }
static void __stdcall k32_AcquireSRWLockExclusive( void **lock ) { spin_lock( (volatile long *)lock ); }
static void __stdcall k32_ReleaseSRWLockExclusive( void **lock ) { spin_unlock( (volatile long *)lock ); }
static unsigned char __stdcall k32_TryAcquireSRWLockExclusive( void **lock )
{
    return !__atomic_exchange_n( (volatile long *)lock, 1, __ATOMIC_ACQUIRE );
}
/* a condition variable: a counter its waits wait to change */
static int __stdcall k32_SleepConditionVariableSRW( void **cv, void **lock, unsigned long ms, unsigned long flags )
{
    long gen = __atomic_load_n( (volatile long *)cv, __ATOMIC_ACQUIRE );
    unsigned int spins = 0;
    int64_t start, now;
    NtQuerySystemTime( &start );
    spin_unlock( (volatile long *)lock );
    while (__atomic_load_n( (volatile long *)cv, __ATOMIC_ACQUIRE ) == gen)
    {
        if (++spins > 64) NtYieldExecution(); else cpu_pause();
        if (ms != ~0ul && !(spins & 255))
        {
            NtQuerySystemTime( &now );
            if (now - start >= (int64_t)ms * 10000)
            {
                spin_lock( (volatile long *)lock );
                LAST_ERROR = 1460;   /* ERROR_TIMEOUT */
                return 0;
            }
        }
    }
    spin_lock( (volatile long *)lock );
    return 1;
}
static void __stdcall k32_WakeConditionVariable( void **cv ) { __atomic_fetch_add( (volatile long *)cv, 1, __ATOMIC_RELEASE ); }
static void __stdcall k32_WakeAllConditionVariable( void **cv ) { __atomic_fetch_add( (volatile long *)cv, 1, __ATOMIC_RELEASE ); }
static int __stdcall k32_InitOnceExecuteOnce( void **once, int (__stdcall *fn)( void **, void *, void ** ), void *param, void **ctx )
{
    volatile long *state = (volatile long *)once;   /* 0 not run, 1 running, 2 done */
    long expected = 0;
    if (__atomic_load_n( state, __ATOMIC_ACQUIRE ) == 2) return 1;
    if (__atomic_compare_exchange_n( state, &expected, 1, 0, __ATOMIC_ACQUIRE, __ATOMIC_RELAXED ))
    {
        int ret = fn( once, param, ctx );
        __atomic_store_n( state, ret ? 2 : 0, __ATOMIC_RELEASE );
        return ret;
    }
    while (__atomic_load_n( state, __ATOMIC_ACQUIRE ) != 2) NtYieldExecution();
    return 1;
}
/* critical sections: a recursive spin lock in the structure's fields */
struct cs { void *debug; long lock; long count; uintptr_t owner; void *sem; uintptr_t spin; };
static void __stdcall k32_InitializeCriticalSection( struct cs *cs ) { memset( cs, 0, sizeof(*cs) ); }
static void __stdcall k32_DeleteCriticalSection( struct cs *cs ) { }
static void __stdcall k32_EnterCriticalSection( struct cs *cs )
{
    uintptr_t self = *(uintptr_t *)(teb() + 0x48);
    if (cs->owner == self) { cs->count++; return; }
    spin_lock( &cs->lock );
    cs->owner = self;
    cs->count = 1;
}
static int __stdcall k32_TryEnterCriticalSection( struct cs *cs )
{
    uintptr_t self = *(uintptr_t *)(teb() + 0x48);
    if (cs->owner == self) { cs->count++; return 1; }
    if (__atomic_exchange_n( &cs->lock, 1, __ATOMIC_ACQUIRE )) return 0;
    cs->owner = self;
    cs->count = 1;
    return 1;
}
static void __stdcall k32_LeaveCriticalSection( struct cs *cs )
{
    if (--cs->count) return;
    cs->owner = 0;
    spin_unlock( &cs->lock );
}
static unsigned long __stdcall k32_FlsAlloc( void *callback ) { return k32_TlsAlloc(); }
static void * __stdcall k32_FlsGetValue( unsigned long i ) { return k32_TlsGetValue( i ); }
static int __stdcall k32_FlsSetValue( unsigned long i, void *v ) { return k32_TlsSetValue( i, v ); }
static unsigned long __stdcall k32_GetActiveProcessorCount( unsigned short group ) { return 1; }
static void * __stdcall k32_GetModuleHandleW( const void *name ) { return NULL; }
static void * __stdcall k32_GetProcAddress( void *module, const char *name ) { return NULL; }
static void __stdcall k32_GetSystemTimeAsFileTime( int64_t *t ) { NtQuerySystemTime( t ); }
static int __stdcall k32_QueryPerformanceCounter( int64_t *c ) { return !NtQueryPerformanceCounter( c, NULL ); }
static int __stdcall k32_QueryPerformanceFrequency( int64_t *f ) { int64_t c; return !NtQueryPerformanceCounter( &c, f ); }
static int __stdcall k32_SwitchToThread( void ) { return !NtYieldExecution(); }
static unsigned long __stdcall k32_GetThreadId( void *h ) { return 0; }
static unsigned long __stdcall k32_WaitForSingleObjectEx( void *h, unsigned long ms, int alertable ) { return k32_WaitForSingleObject( h, ms ); }
/* no threads of the JIT's own */
static uintptr_t __cdecl k32__beginthreadex( void *sec, unsigned stack, void *start, void *arg, unsigned flags, unsigned *id ) { return 0; }
IMP( InitializeSRWLock ); IMP( AcquireSRWLockExclusive ); IMP( ReleaseSRWLockExclusive ); IMP( TryAcquireSRWLockExclusive );
IMP( SleepConditionVariableSRW ); IMP( WakeConditionVariable ); IMP( WakeAllConditionVariable ); IMP( InitOnceExecuteOnce );
IMP( InitializeCriticalSection ); IMP( DeleteCriticalSection ); IMP( EnterCriticalSection ); IMP( TryEnterCriticalSection );
IMP( LeaveCriticalSection ); IMP( FlsAlloc ); IMP( FlsGetValue ); IMP( FlsSetValue ); IMP( GetActiveProcessorCount );
IMP( GetModuleHandleW ); IMP( GetProcAddress ); IMP( GetSystemTimeAsFileTime ); IMP( QueryPerformanceCounter );
IMP( QueryPerformanceFrequency ); IMP( SwitchToThread ); IMP( GetThreadId ); IMP( WaitForSingleObjectEx ); IMP( _beginthreadex );
void *__imp_aux_GetSystemTimeAsFileTime = (void *)k32_GetSystemTimeAsFileTime;
#endif

/* the C runtime: no files (nothing is printed), no exit handlers (the process ends with the JIT in it) */
static int crt_errno;
static char iob[3][64];
static int *crt__errno( void ) { return &crt_errno; }
static void *crt___acrt_iob_func( unsigned i ) { return iob[i < 3 ? i : 2]; }
static int crt__isatty( int fd ) { return 0; }
static int crt__fileno( void *f ) { return 2; }
static intptr_t crt__get_osfhandle( int fd ) { return -1; }
static int crt_rand_s( unsigned *r ) { static unsigned long seed = 0x5eed; *r = RtlRandomEx( &seed ); return 0; }
#define CRTIMP( name ) void *__imp_##name = (void *)crt_##name
CRTIMP( _errno ); CRTIMP( __acrt_iob_func ); CRTIMP( _isatty ); CRTIMP( _fileno ); CRTIMP( _get_osfhandle ); CRTIMP( rand_s );

int _CRT_MT = 2;
int __mingwthr_key_dtor( unsigned long key, void (*dtor)(void *) ) { return 0; }
int atexit( void (*func)(void) ) { return 0; }
/* what the JIT prints (its assertion messages) goes to Wine's debug output */
static void out( const char *p, size_t len )
{
    char buf[512];
    while (len)
    {
        size_t n = len < sizeof(buf) - 1 ? len : sizeof(buf) - 1;
        memcpy( buf, p, n );
        buf[n] = 0;
        __wine_dbg_output( buf );
        p += n;
        len -= n;
    }
}
size_t fwrite( const void *p, size_t size, size_t n, void *f ) { out( p, size * n ); return n; }
int fputs( const char *s, void *f ) { out( s, strlen( s )); return 0; }
int fputc( int c, void *f ) { char ch = c; out( &ch, 1 ); return c; }
int puts( const char *s ) { out( s, strlen( s )); out( "\n", 1 ); return 0; }
int fflush( void *f ) { return 0; }
int write( int fd, const void *p, unsigned n ) { return n; }
int read( int fd, void *p, unsigned n ) { return -1; }
int close( int fd ) { return 0; }
char *strerror( int e ) { return (char *)"error"; }
int __mingw_vsprintf( char *buf, const char *fmt, __builtin_va_list args ) { return _vsnprintf( buf, 0x7fffffff, fmt, args ); }
int __mingw_vfprintf( void *f, const char *fmt, __builtin_va_list args )
{
    char buf[1024];
    int n = _vsnprintf( buf, sizeof(buf) - 1, fmt, args );
    buf[sizeof(buf) - 1] = 0;
    out( buf, strlen( buf ));
    return n;
}

#ifdef __aarch64__
/* the rest of what libc++, compiler-rt and dynarmic's arm64 backend call (llvm-mingw, aarch64) */
__declspec(dllimport) NTSTATUS __stdcall NtFlushInstructionCache( void *, const void *, size_t );

void (*dynarmic_perf_map_hook)( const void *start, size_t size, const char *name, size_t name_len );

void __stdcall AcquireSRWLockExclusive( void **lock ) { k32_AcquireSRWLockExclusive( lock ); }
void __stdcall ReleaseSRWLockExclusive( void **lock ) { k32_ReleaseSRWLockExclusive( lock ); }
void __stdcall GetSystemTimeAsFileTime( int64_t *t ) { NtQuerySystemTime( t ); }

static void * __stdcall k32_GetCurrentProcess( void ) { return (void *)-1; }
static int __stdcall k32_FlushInstructionCache( void *process, const void *addr, size_t size )
{
    return !NtFlushInstructionCache( process, addr, size );
}
static unsigned long __stdcall k32_FormatMessageA( unsigned long flags, const void *src, unsigned long id, unsigned long lang,
                                                   char *buf, unsigned long size, void *args ) { return 0; }
static void * __stdcall k32_LocalFree( void *mem ) { return NULL; }
IMP( GetCurrentProcess ); IMP( FlushInstructionCache ); IMP( FormatMessageA ); IMP( LocalFree );

static void crt__assert( const char *msg, const char *file, unsigned line )
{
    out( "wowarmhw: assertion failed: ", 28 );
    out( msg, strlen( msg ));
    out( " in ", 4 );
    out( file, strlen( file ));
    out( "\n", 1 );
    abort();
}
static int crt_strerror_s( char *buf, size_t size, int e ) { if (size) { strncpy( buf, "error", size - 1 ); buf[size - 1] = 0; } return 0; }
static int crt_sys_nerr = 0;
CRTIMP( _assert ); CRTIMP( strerror_s );
void *__imp___sys_nerr = &crt_sys_nerr;

int vfprintf( void *f, const char *fmt, __builtin_va_list args ) { return __mingw_vfprintf( f, fmt, args ); }
int fprintf( void *f, const char *fmt, ... )
{
    __builtin_va_list args;
    int n;
    __builtin_va_start( args, fmt );
    n = __mingw_vfprintf( f, fmt, args );
    __builtin_va_end( args );
    return n;
}
int printf( const char *fmt, ... )
{
    __builtin_va_list args;
    int n;
    __builtin_va_start( args, fmt );
    n = __mingw_vfprintf( NULL, fmt, args );
    __builtin_va_end( args );
    return n;
}
int snprintf( char *buf, size_t size, const char *fmt, ... )
{
    __builtin_va_list args;
    int n;
    __builtin_va_start( args, fmt );
    n = _vsnprintf( buf, size, fmt, args );
    __builtin_va_end( args );
    if (size && (n < 0 || (size_t)n >= size)) buf[size - 1] = 0;
    return n;
}
char *getenv( const char *name ) { return NULL; }
/* number parsing (libc++'s stoll and friends; nothing in the JIT parses numbers): integers only */
unsigned long long strtoull( const char *s, char **end, int base )
{
    unsigned long long v = 0;
    int neg = 0, d;
    while (*s == ' ' || *s == '\t') s++;
    if (*s == '-' || *s == '+') neg = *s++ == '-';
    if ((!base || base == 16) && s[0] == '0' && (s[1] == 'x' || s[1] == 'X')) { s += 2; base = 16; }
    else if (!base) base = *s == '0' ? 8 : 10;
    for (;; s++)
    {
        if (*s >= '0' && *s <= '9') d = *s - '0';
        else if (*s >= 'a' && *s <= 'z') d = *s - 'a' + 10;
        else if (*s >= 'A' && *s <= 'Z') d = *s - 'A' + 10;
        else break;
        if (d >= base) break;
        v = v * base + d;
    }
    if (end) *end = (char *)s;
    return neg ? -v : v;
}
long long strtoll( const char *s, char **end, int base ) { return (long long)strtoull( s, end, base ); }
double strtod( const char *s, char **end ) { return (double)strtoll( s, end, 10 ); }
float strtof( const char *s, char **end ) { return (float)strtoll( s, end, 10 ); }
long double strtold( const char *s, char **end ) { return (long double)strtoll( s, end, 10 ); }
static const unsigned short *wide_digits( const unsigned short *s, char *buf, size_t size )
{
    size_t i;
    for (i = 0; i < size - 1 && s[i] && s[i] < 0x80; i++) buf[i] = s[i];
    buf[i] = 0;
    return s;
}
#define WIDE_PARSE( type, name, parse ) \
type name( const unsigned short *s, unsigned short **end, int base ) \
{ \
    char buf[64], *e; \
    type v; \
    wide_digits( s, buf, sizeof(buf) ); \
    v = parse; \
    if (end) *end = (unsigned short *)s + (e - buf); \
    return v; \
}
WIDE_PARSE( long long, wcstoll, strtoll( buf, &e, base ) )
WIDE_PARSE( unsigned long long, wcstoull, strtoull( buf, &e, base ) )
double wcstod( const unsigned short *s, unsigned short **end ) { char buf[64], *e; double v; wide_digits( s, buf, sizeof(buf) ); v = strtod( buf, &e ); if (end) *end = (unsigned short *)s + (e - buf); return v; }
float wcstof( const unsigned short *s, unsigned short **end ) { return (float)wcstod( s, end ); }
long double wcstold( const unsigned short *s, unsigned short **end ) { return wcstod( s, end ); }
/* control flow guard's check (no guard here) */
static void crt_guard_check( void *target ) { }
void *__guard_check_icall_fptr = (void *)crt_guard_check;
#endif

#ifdef __aarch64__
/* static constructors: llvm-mingw's objects list them in .ctors sections, which Wine's aarch64 link (MSVC style)
 * leaves to the DLL; run them in GNU ld's order: .ctors.N by falling N, then .ctors, each list backwards */
extern char __ImageBase[];
void wowarmjit_run_ctors( void )
{
    static int done;
    const char *nt = __ImageBase + *(int *)(__ImageBase + 0x3c);
    unsigned short count = *(unsigned short *)(nt + 6), opt_size = *(unsigned short *)(nt + 20);
    const char *sec = nt + 24 + opt_size;
    int pass, best, prev = 0x7fffffff;

    if (done) return;
    done = 1;
    for (pass = 0; pass < count; pass++)
    {
        int i, j, prio;
        /* the next section by falling suffix (no suffix: -1, last) */
        best = -2;
        for (i = 0; i < count; i++)
        {
            const char *name = sec + i * 40;
            if (memcmp( name, ".ctors", 6 )) continue;
            prio = name[6] == '.' ? 0 : -1;
            if (name[6] == '.') for (j = 7; j < 8 && name[j] >= '0' && name[j] <= '9'; j++) prio = prio * 10 + name[j] - '0';
            if (prio < prev && prio > best) best = prio;
        }
        if (best == -2) break;
        prev = best;
        for (i = 0; i < count; i++)
        {
            const char *name = sec + i * 40;
            unsigned int size = *(unsigned int *)(name + 8), rva = *(unsigned int *)(name + 12);
            void (**list)(void) = (void (**)(void))(__ImageBase + rva);
            size_t n;
            if (memcmp( name, ".ctors", 6 )) continue;
            prio = name[6] == '.' ? 0 : -1;
            if (name[6] == '.') for (j = 7; j < 8 && name[j] >= '0' && name[j] <= '9'; j++) prio = prio * 10 + name[j] - '0';
            if (prio != best) continue;
            for (n = size / sizeof(*list); n--;)
                if (list[n] && list[n] != (void (*)(void))-1) list[n]();
        }
    }
}
#endif
