// Loads through an address that is one variable's or another's (std::max), and words read and written as a whole and in parts.
#include <stdio.h>
#include <string.h>
#define N __attribute__((noinline))
static inline const int *imax(const int *a, const int *b) { return *a < *b ? b : a; }
static inline const long *lmin(const long *a, const long *b) { return *b < *a ? b : a; }
N int one(int *p, int x) { return *p = *imax(p, &x); }
N int three(int a, int b, int c) { return *imax(imax(&a, &b), &c); }
N long chain(long *v, int n, long lo) { for (int i = 0; i < n; i++) { lo = *lmin(&lo, &v[i]); v[i] = lo; } return lo; }
N int stored(int a, int b, int c) { int *p = c ? &a : &b; b = 7; int r = *p; *p = 9; return r * 100 + a + b; }
N int null(int *q, int x, int c) { int *p = c ? q : &x; if (c && !q) return -1; return *p; }
N int late(int *q, int x, int c, void (*f)(int *)) { int *p = c ? q : &x; f(q); return *p; }
N int twice(int a, int b, int c) { struct { int u, v; } s = { a, b }, t = { b, c }, *p = c > 3 ? &s : &t; return p->u * 10 + p->v; }
N int sw(int k, int a, int b, int *q) { int *p; switch (k) { case 0: p = &a; break; case 1: p = &b; break; case 2: p = q; break; default: return -5; } return *p + 1; }
N int rounds(int n, int a, int b) { int *p = &a, *q = &b, s = 0; while (n--) { int *t = p; p = q; q = t; s = s * 3 + *p; } return s; }
N float fl(float a, float b) { const float *p = a < b ? &b : &a; return *p; }
static void inc(int *p) { if (p) ++*p; }
union W { unsigned long l; unsigned i[2]; float f[2]; unsigned short s[4]; signed char c[8]; };
N unsigned long word(unsigned long x, int n) { union W w = { x }; for (int i = 0; i < n; i++) { w.l = w.l * 31 + w.i[1]; if (w.c[7] < 0) w.l ^= w.s[2]; } return w.l; }
N unsigned long part(unsigned long x, int k) { union W w = { x }; w.l += 5; if (k & 1) w.i[1] = k; w.l *= 3; if (k & 2) w.s[1] = k * 1000; w.l ^= w.l >> 7; if (k & 4) w.c[7] = -k; w.l += 9; if (k & 8) w.f[0] = k; return w.l * 3 + w.c[0] + (int)w.f[1]; }
N unsigned long copied(unsigned long x, int k) { union W a = { x }, b; a.l *= 7; a.l += a.i[0]; b = a; if (k & 1) b.i[1] += 3; b.s[0]--; a = b; return a.l * 2 + b.l + a.c[3]; }
int main(void) {
    int v[] = { 5, -3, 0x7fffffff, 0 }; long l[] = { 9, 4, 6, 2, 8 };
    for (int k = 0; k < 4; k++) { int r = one(v + k, 2); printf("%d %d,", r, v[k]); }
    printf("%d %d %d\n", three(1, 2, 3), three(3, 1, 2), three(-1, 5, 2));
    long lo = chain(l, 5, 7); printf("%ld %ld %ld %ld %ld %ld\n", lo, l[0], l[1], l[2], l[3], l[4]);
    printf("%d %d %d %d %d\n", stored(1, 2, 0), stored(1, 2, 1), null(0, 4, 0), null(0, 4, 1), null(v, 4, 1));
    int l1 = late(v, 3, 1, inc), l2 = late(v, 3, 0, inc);
    printf("%d %d %d %d\n", l1, l2, twice(1, 2, 3), twice(4, 5, 6));
    for (int k = -1; k < 4; k++) printf("%d ", sw(k, 10, 20, v));
    printf("%d %d %g %g\n", rounds(0, 1, 2), rounds(5, 1, 2), fl(1, 2), fl(-0.0f, 0.0f));
    for (int k = 0; k < 16; k++) printf("%lx %lx %lx\n", word(0x8123456789abcdef * (k + 1), k), part(0x40400000deadbeef + k, k), copied(0x123456789abcdef0 - k, k));
}
