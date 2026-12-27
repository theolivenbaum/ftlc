/* Counters that index memory: widened, scaled, wrapping. */
#include "common.h"
static int a[64], b[64][64];
static unsigned char bytes[300];
static short s2[40][3][5];
volatile int zero, one = 1, ten = 10, minus = -5;

__attribute__((noinline)) long up(int *p, int from, int to) { unsigned long s = 0; for (int i = from; i < to; i++) s = s * 3 + p[i]; return s; }
__attribute__((noinline)) long down(int *p, int from) { unsigned long s = 0; for (int i = from; i >= 0; i--) s = s * 3 + p[i]; return s; }
__attribute__((noinline)) long uns(int *p, unsigned from, unsigned n) { unsigned long s = 0; for (unsigned i = from; i < n; i += 3) s = s * 3 + p[i]; return s; }
/* The index wraps to the start of the array. */
__attribute__((noinline)) long wraps(int *p, unsigned i, int n) { unsigned long s = 0; while (n--) { s = s * 7 + p[i & 63]; i++; } return s; }
__attribute__((noinline)) long wraps2(int *p, unsigned i, int n) { unsigned long s = 0; do { s = s * 7 + p[i]; i += 0x80000001u; i &= 0x3f; } while (--n > 0); return s; }
__attribute__((noinline)) long wraps3(int *p, unsigned i, int n) { unsigned long s = 0; do { s = s * 7 + (i < 64 ? p[i] : 1); i++; } while (--n > 0); return s; }
__attribute__((noinline)) unsigned long sums(unsigned i, int n) { unsigned long s = 0; for (; n; n--, i++) s += i; return s; }
__attribute__((noinline)) long both(int i, int n) { unsigned long s = 0; for (; i != n; i++) s += (long)i * (unsigned)i; return s; }
__attribute__((noinline)) long offs(int *p, int k, int n) { unsigned long s = 0; for (int i = 0; i < n; i++) s = s * 5 + p[i + k] - p[i - k + 10] * p[2 * i + 1]; return s; }
__attribute__((noinline)) int mat(int n, int m) { int t = 0; for (int i = 0; i < n; i++) for (int j = 0; j < m; j++) { b[j][i] += i * 64 + j; t ^= b[j][i] + b[i][j]; } return t; }
__attribute__((noinline)) long odd(int n) { unsigned long t = 0; for (int i = 0; i < n; i++) for (int j = 0; j < 3; j++) for (int k = 4; k >= 0; k--) { s2[i][j][k] += i * j - k; t = t * 3 + s2[n - 1 - i][j][k]; } return t; }
__attribute__((noinline)) int find(const unsigned char *p, int n, int c) { int i = 0; while (i < n && p[i] != c) i++; return i; }
__attribute__((noinline)) int two(int n) { int i = 0, j = n - 1, c = 0; while (i < j) { int t = a[i]; a[i++] = a[j]; a[j--] = t; c += i - j; } return c; }
__attribute__((noinline)) int skip(int n) { unsigned i = 0, c = 0; while (i < n) { if (a[i] & 1) i += 2; else i++; c = c * 3 + i; if (i < 60) c += a[i]; } return c; }
__attribute__((noinline)) unsigned char narrow(void) { unsigned char i = 250; int n = 0; do { bytes[i] ^= n; n++; i++; } while (i != 5); return n; }
__attribute__((noinline)) long near_max(void) { unsigned long s = 0; for (int i = 2147483640; i < 2147483647; i++) s += (long)i + a[i - 2147483640]; return s; }
__attribute__((noinline)) long unear(void) { unsigned long s = 0; for (unsigned i = 4294967290u; i < 4294967295u; i++) s += i + (long)a[i - 4294967290u]; return s; }
__attribute__((noinline)) long step(int n, int k) { unsigned long s = 0; for (int i = 0; i < n; i += k) s = s * 3 + a[i]; return s; }

int main(void)
{
    for (int i = 0; i < 64; i++) a[i] = i * i - 7 * i + 3;
    for (int i = 0; i < 300; i++) bytes[i] = i * 13;
    printf("%ld ", up(a + 20, minus, ten)); printf("%ld ", up(a, ten, zero)); printf("%ld\n", up(a, zero, 64));
    printf("%ld ", down(a, 63)); printf("%ld ", down(a, -one)); printf("%ld\n", down(a, zero));
    printf("%ld ", uns(a, 1, 60)); printf("%ld ", uns(a, 60, 1)); printf("%ld\n", uns(a, zero, zero));
    printf("%ld ", wraps(a, 0xfffffff0u, 40)); printf("%ld ", wraps2(a, 5, 30)); printf("%ld\n", wraps3(a, 0xfffffffau, 20));
    printf("%lu ", sums(0xfffffff8u, 20)); printf("%ld\n", both(-3, 9));
    printf("%ld ", offs(a + 10, 3, 9)); printf("%d ", mat(64, 64)); printf("%d\n", mat(ten, one));
    printf("%ld ", odd(40)); printf("%d ", find(bytes, 300, bytes[77])); printf("%d\n", find(bytes, zero, 1));
    printf("%d ", two(64)); printf("%d ", two(one)); printf("%d\n", skip(64));
    printf("%d ", narrow()); printf("%d ", bytes[255]); printf("%d\n", bytes[0]);
    printf("%ld ", near_max()); printf("%ld\n", unear());
    printf("%ld ", step(64, 5)); printf("%ld\n", step(64, 100));
    return 0;
}
