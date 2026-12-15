/*
 * Remote thread context test for wowarmhw (the JIT): another thread's registers, while it runs ARM code in the JIT or
 * waits in a system call, as SuspendThread + GetThreadContext see them (CoreCLR's garbage collector and debuggers
 * do this), and SetThreadContext changing them. Built for ARM with Wine's toolchain by
 * tests/armcpu/build-atomics.sh threadctx; prints its result and exits with 0 when every context was right.
 */
#include <windows.h>

#define ROUNDS 2000
#define MAGIC  0x12345678

static volatile LONG spins, sleeps;
extern char spin_start[], spin_end[];
LONG spin_loop( volatile LONG *counter );

/* counts in a loop with r4 = MAGIC and r0 = counter until r6 is made non-zero, which it returns */
__asm__( ".text\n"
         ".syntax unified\n"
         ".thumb\n"
         ".globl spin_loop\n"
         ".thumb_func\n"
         "spin_loop:\n"
         "    push {r4, r6, lr}\n"
         "    movw r4, #0x5678\n"
         "    movt r4, #0x1234\n"
         "    movs r6, #0\n"
         ".globl spin_start\n"
         "spin_start:\n"
         "    ldr r1, [r0]\n"
         "    adds r1, #1\n"
         "    str r1, [r0]\n"
         "    cmp r6, #0\n"
         "    beq spin_start\n"
         ".globl spin_end\n"
         "spin_end:\n"
         "    mov r0, r6\n"
         "    pop {r4, r6, pc}\n" );

static DWORD WINAPI spinner( void *arg )
{
    return spin_loop( &spins );
}

static DWORD WINAPI sleeper( void *arg )
{
    for (;;)
    {
        Sleep( 1 );
        InterlockedIncrement( &sleeps );
    }
    return 0;
}

static void print( const char *s )
{
    DWORD n;
    WriteFile( GetStdHandle( STD_OUTPUT_HANDLE ), s, lstrlenA( s ), &n, NULL );
}

void start(void)
{
    char buf[256];
    HANDLE spin, sleep;
    CONTEXT ctx;
    unsigned int n;
    int i, bad_spin = 0, bad_sleep = 0, failed = 0;
    LONG before;
    DWORD code = 0;

    spin = CreateThread( NULL, 0, spinner, NULL, 0, NULL );
    sleep = CreateThread( NULL, 0, sleeper, NULL, 0, NULL );
    while (spins < 1000 || !sleeps) Sleep( 1 );

    for (i = 0; i < ROUNDS; i++)
    {
        HANDLE thread = (i & 1) ? sleep : spin;

        if (SuspendThread( thread ) == (DWORD)-1) { failed++; continue; }
        for (n = 0; n < sizeof(ctx); n++) ((BYTE *)&ctx)[n] = 0xcc;
        ctx.ContextFlags = CONTEXT_FULL;
        if (!GetThreadContext( thread, &ctx )) failed++;
        else if (thread == spin)
        {
            /* suspended: it doesn't count on */
            before = spins;
            Sleep( 0 );
            if ((ctx.Pc & ~1) < ((DWORD)spin_start & ~1) || (ctx.Pc & ~1) >= ((DWORD)spin_end & ~1) || ctx.R4 != MAGIC ||
                ctx.R0 != (DWORD)&spins || !ctx.Sp || spins != before)
            {
                if (bad_spin++ < 5)
                {
                    wsprintfA( buf, "spinner: pc %08lx r0 %08lx r4 %08lx sp %08lx (loop %p-%p) counted %ld\n",
                               ctx.Pc, ctx.R0, ctx.R4, ctx.Sp, spin_start, spin_end, spins - before );
                    print( buf );
                }
            }
        }
        else if (!ctx.Pc || ctx.Pc == 0xcccccccc || !ctx.Sp || ctx.Sp == 0xcccccccc || !(ctx.Pc & 1))
        {
            if (bad_sleep++ < 5)
            {
                wsprintfA( buf, "sleeper: pc %08lx sp %08lx lr %08lx\n", ctx.Pc, ctx.Sp, ctx.Lr );
                print( buf );
            }
        }
        ResumeThread( thread );
    }

    /* SetThreadContext: r6 ends the loop and is its result */
    SuspendThread( spin );
    ctx.ContextFlags = CONTEXT_FULL;
    GetThreadContext( spin, &ctx );
    ctx.R6 = 0xabc;
    if (!SetThreadContext( spin, &ctx )) failed++;
    ResumeThread( spin );
    if (WaitForSingleObject( spin, 5000 )) print( "spinner didn't end after SetThreadContext\n" );
    GetExitCodeThread( spin, &code );

    wsprintfA( buf, "%d rounds: %d wrong spinner contexts, %d wrong sleeper contexts, %d failed calls, "
               "SetThreadContext result %lx (want abc)\n", ROUNDS, bad_spin, bad_sleep, failed, code );
    print( buf );
    ExitProcess( bad_spin || bad_sleep || failed || code != 0xabc );
}
