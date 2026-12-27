/* Loops that are unrolled: few rounds, many rounds, ends near the limits of the types, exits in the middle. */
#include "common.h"
volatile int zero, one = 1, seven = 7, hundred = 100;
static int a[200]; static double d[64]; static unsigned char out[64];
static NI int early(int x) { for (int i = 0; i < 8; i++) if (a[i] == x) return i; return -1; }
static NI int middle(int x) { int i, s = 0; for (i = 0; i < 6; i++) { if (a[i] > x) break; if (a[i] & 1) continue; s += a[i]; } return s * 10 + i; }
static NI unsigned shifts(unsigned x) { int n = 0; for (unsigned m = 0x80; m; m >>= 1) n = n * 2 + !(x & m); return n; }
static NI int nest(void) { int s = 0; for (int i = 0; i < 4; i++) for (int j = i; j < 4; j++) s = s * 3 + a[i * 4 + j]; return s; }
static NI int down(void) { int s = 0; for (int i = 5; i-- > 0;) s = s * 3 + a[i]; return s; }
static NI int never(void) { int s = 1; for (int i = 5; i < 5; i++) s = 7; return s; }
static NI int once(void) { int s = 1; do s = s * 5 + a[s]; while (0); return s; }
static NI int wrap8(void) { int n = 0; for (unsigned char c = 250; c > 10; c++) n++; return n; }
static NI unsigned sum(const int *p, int n) { unsigned s = 0; for (int i = 0; i < n; i++) s += p[i]; return s; }
static NI unsigned sumd(const int *p, int n) { unsigned s = 0; for (int i = n - 1; i >= 0; i--) s = s * 3 + p[i]; return s; }
static NI unsigned sumu(const int *p, unsigned from, unsigned n) { unsigned s = 0; for (unsigned i = from; i < n; i += 5) s = s * 3 + p[i]; return s; }
static NI unsigned suml(const int *p, long from, long n) { unsigned s = 0; for (long i = from; i <= n; i += 3) s = s * 3 + p[i]; return s; }
static NI unsigned sumz(const int *p, unsigned long from, unsigned long n) { unsigned s = 0; for (unsigned long i = from; i < n; i++) s = s * 3 + p[i]; return s; }
static NI double dot(const double *x, const double *y, int n) { double s = 0; for (int i = 0; i < n; i++) s += x[i] * y[i]; return s; }
static NI void copy(unsigned char *p, const unsigned char *q, int n) { for (int i = 0; i < n; i++) p[i] = q[i] ^ 0x55; }
static NI int last(int n) { int i, k = -5; for (i = 0; i < n; i++) k = a[i]; return k + i * 1000; }
static NI long top(long n) { long c = 0; for (long i = n; i < LONG_MAX - 1; i += 1) c += i & 3; return c; }
static NI long bottom(long n) { long c = 0; long i = LONG_MIN; do { c += i & 3; i++; } while (i < n); return c; }
static NI int fib(int n) { int x = 0, y = 1; for (int i = 0; i < n; i++) { int t = x + y; x = y; y = t; } return x; }
static NI int swap2(int n) { int x = 1, y = 2; for (int i = 0; i < n; i++) { int t = x; x = y; y = t; } return x * 10 + y; }
int main(void)
{
    for (int i = 0; i < 200; i++) a[i] = i * 37 % 101 - 20;
    for (int i = 0; i < 64; i++) d[i] = i * 0.25 - 3;
    printf("%d %d %d %d\n", early(a[7]), early(1000), middle(zero), middle(1000));
    printf("%u %d %d %d %d %d\n", shifts(0xA5), nest(), down(), never(), once(), wrap8());
    for (int n = 0; n < 20; n++) printf("%u %u %u %u %u %.3f %d\n", sum(a, n), sumd(a, n), sumu(a, n & 3, 7 * n), suml(a + 20, -n, n), sumz(a, 1, n), dot(d, d + 3, n), last(n));
    printf("%u %u %u\n", sumu(a, 9, 3), suml(a, 5, 4), sumz(a, 3, 3));
    for (int n = 0; n < 12; n++) { memset(out, n, sizeof out); copy(out + 1, (unsigned char *)a, n); for (int i = 0; i < 14; i++) h(out[i]); copy(out + 1, out, n); for (int i = 0; i < 14; i++) h(out[i]); }
    show("copy");
    printf("%ld %ld %ld %ld\n", top(LONG_MAX - 30), top(LONG_MAX - 2), top(LONG_MAX), bottom(LONG_MIN + 30));
    printf("%ld %d %d %d %d\n", bottom(LONG_MIN), fib(zero), fib(30), swap2(seven), swap2(hundred));
    return 0;
}
