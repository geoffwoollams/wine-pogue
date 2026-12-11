/*
 * ARM atomics stress test for wowarmhw (the interpreter and the JIT): threads add to shared counters with
 * InterlockedIncrement (LDREX/STREX), a critical section and InterlockedCompareExchange, and the totals must come out
 * exact. Built for ARM with Wine's toolchain by tests/armcpu/build-atomics.sh; prints its result and exits with 0 when
 * every total is right.
 */
#include <windows.h>

#define THREADS 8
#define ITERATIONS 200000

static volatile LONG counter, cas_counter;
static LONG cs_counter;
static CRITICAL_SECTION cs;
static volatile LONG go, wrong_teb;
static int cs_only;   /* argument "cs": only the critical section, every iteration */

static inline void *teb_now( void )
{
    void *t;
    __asm__ __volatile__( "mrc p15, 0, %0, c13, c0, 2" : "=r" (t) );   /* read again every time */
    return t;
}

static DWORD WINAPI worker( void *arg )
{
    int i;
    void *teb = teb_now();
    while (!go) YieldProcessor();
    for (i = 0; i < ITERATIONS; i++)
    {
        LONG old;
        if (cs_only)
        {
            EnterCriticalSection( &cs );
            cs_counter++;
            LeaveCriticalSection( &cs );
            continue;
        }
        InterlockedIncrement( &counter );
        if (teb_now() != teb) InterlockedIncrement( &wrong_teb );   /* each thread sees its own TEB */
        do old = cas_counter; while (InterlockedCompareExchange( &cas_counter, old + 1, old ) != old);
        if (!(i & 15))
        {
            EnterCriticalSection( &cs );
            cs_counter++;
            LeaveCriticalSection( &cs );
        }
    }
    return 0;
}

static void print( const char *s )
{
    DWORD len = 0, written;
    while (s[len]) len++;
    WriteFile( GetStdHandle( STD_OUTPUT_HANDLE ), s, len, &written, NULL );
}

static char *fmt( char *p, unsigned long v )
{
    char buf[16]; int n = 0;
    do buf[n++] = '0' + v % 10; while (v /= 10);
    while (n) *p++ = buf[--n];
    return p;
}

void __cdecl start( void )
{
    HANDLE threads[THREADS];
    char line[160], *p = line;
    const char *s;
    int i, ok;
    DWORD t0 = GetTickCount();

    {
        const WCHAR *cmd = GetCommandLineW();
        int n = 0;
        while (cmd[n]) n++;
        cs_only = n >= 3 && cmd[n - 2] == 'c' && cmd[n - 1] == 's';
    }
    InitializeCriticalSection( &cs );
    for (i = 0; i < THREADS; i++) threads[i] = CreateThread( NULL, 0, worker, NULL, 0, NULL );
    go = 1;
    WaitForMultipleObjects( THREADS, threads, TRUE, INFINITE );
    if (cs_only) ok = cs_counter == THREADS * ITERATIONS;
    else ok = counter == THREADS * ITERATIONS && cas_counter == THREADS * ITERATIONS &&
              cs_counter == THREADS * ((ITERATIONS + 15) / 16) && !wrong_teb;
    for (s = "interlocked "; *s; ) *p++ = *s++; p = fmt( p, counter );
    for (s = ", cas "; *s; ) *p++ = *s++; p = fmt( p, cas_counter );
    for (s = ", critical section "; *s; ) *p++ = *s++; p = fmt( p, cs_counter );
    for (s = ", wrong TEB "; *s; ) *p++ = *s++; p = fmt( p, wrong_teb );
    for (s = ", ms "; *s; ) *p++ = *s++; p = fmt( p, GetTickCount() - t0 );
    for (s = ok ? ": ok\n" : ": WRONG\n"; *s; ) *p++ = *s++;
    *p = 0;
    print( line );
    ExitProcess( ok ? 0 : 1 );
}
