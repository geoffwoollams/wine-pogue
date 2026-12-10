/* native.c: armtest.exe's work (mkarmexe.py) in C, to compare the interpreter's speed with the host's */
#include <stdio.h>
#include <stdlib.h>
#include <time.h>

static int compare( const void *a, const void *b ) { return *(const unsigned *)a - *(const unsigned *)b; }

int main(void)
{
    enum { N = 20000, LIMIT = 2000000 };
    struct timespec t0, t1;
    unsigned *v, x = 2026, i, j, primes = 0, bad = 0;
    unsigned char *composite;
    char text[256];

    clock_gettime( CLOCK_MONOTONIC, &t0 );
    v = malloc( N * 4 );
    for (i = 0; i < N; i++) { x = x * 1103515245u + 12345; v[i] = x >> 8; }
    qsort( v, N, 4, compare );
    for (i = 1; i < N; i++) if (v[i - 1] > v[i]) bad++;
    free( v );
    composite = calloc( LIMIT, 1 );
    for (i = 2; i < LIMIT; i++) if (!composite[i]) { primes++; for (j = 2 * i; j < LIMIT; j += i) composite[j] = 1; }
    free( composite );
    sprintf( text, "qsort %d values, %u out of order, %u primes below %d (%.3f%%)", N, bad, primes, LIMIT,
             primes * 100.0 / LIMIT );
    clock_gettime( CLOCK_MONOTONIC, &t1 );
    printf( "%s: %.4f s\n", text, t1.tv_sec - t0.tv_sec + (t1.tv_nsec - t0.tv_nsec) / 1e9 );
    return 0;
}
