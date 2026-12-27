// Thread-local arrays with an index: every width, floats, vectors, updates in place, comparisons, large and negative offsets.
#include <pthread.h>
#include <stdio.h>
#include <string.h>
#define N __attribute__((noinline))
static _Thread_local int a[100]; static _Thread_local unsigned char b[300]; static _Thread_local double d[20] = { 1, 2, 3 }; static _Thread_local float f[20];
static _Thread_local struct { long x; short y; char *p; } s[10]; static _Thread_local long l[8]; _Thread_local int one = 5;
N int ints(int i, int v) { a[i] += v; a[i + 1] = a[i] * 2; if (a[i] > 10) a[i]--; return a[i - 1] + a[i + 1]; }
N int bytes(unsigned i) { b[i]++; if (b[i] == 1) b[i + 7] = 200; return b[i] < b[i + 7] ? b[i + 7] & 0x90 : 1; }
N double doubles(long i, double v) { d[i] += v; f[i] = d[i] * f[i + 1]; if (d[i] < d[i + 1]) d[i] = d[i + 1]; return d[i] + f[i] + (float)d[i + 2] + (i ? d[0] : 0); }
N long structs(long i) { s[i].x -= i; s[i].y ^= 3; s[i].p = &b[1] ? "ab" : 0; return s[i].x + s[i].y + s[i].p[1]; }
N long *address(long i) { l[i] = i; return &l[i]; }
N int sum(int n) { int t = 0; for (int i = 0; i < n; i++) t += a[i] ^ i; for (int i = 0; i < n; i++) a[i] = i * t; return t + one; }
N void copy(long i, long j) { memcpy(&s[i], &s[j], sizeof *s); memset(&a[i], 1, 16); }
N int far(long i) { return a[i - 1000000] + a[1000000 - i]; }
static void *work(void *arg) {
    for (int i = 1; i < 9; i++) { int r = ints(i, i * 3); unsigned k = bytes(i * 5 % 11); double q = doubles(i, i * 1.5); long t = structs(i); printf("%d %u %g %ld %ld\n", r, k, q, t, *address(i % 8)); }
    int t = sum(90); copy(3, 4); printf("%d %d %d %ld %d %d\n", t, a[3], a[89], s[3].x, s[3].y, far(1000000));
    return arg;
}
int main(void) { pthread_t t; work(0); pthread_create(&t, 0, work, 0); pthread_join(t, 0); }
