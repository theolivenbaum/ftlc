// The ways to count the iterations of a loop, bounds and counters that may be written in it, and counters that wrap around.
#include "common.h"
#define N 400
static int a[N], b[N]; static u8 c[N]; static double d[N];
static void set(void) { for (int i = 0; i < N; i++) a[i] = i * 13 % 257, b[i] = i, c[i] = (u8)(i * 7), d[i] = i; }
static void sum(void) { for (int i = 0; i < N; i++) h((u64)a[i]), h((u64)b[i]), h(c[i]), hd(d[i]); }
static NI void up(int n) { for (int i = 0; i < n; i++) a[i] += 3; }
static NI void upto(int n) { for (int i = 0; i <= n; i++) a[i] += 3; }
static NI void down(int n) { for (int i = n; i > 0; i--) a[i] += b[i]; }
static NI void downto(int n) { for (int i = n; i >= 0; i--) a[i] += b[i]; }
static NI void by3(int n) { for (int i = 0; i < n; i += 3) a[i] += b[i]; }
static NI void by2(int n) { for (int i = 1; i < n; i += 2) a[i] = b[i] * 5; }
static NI void ne(int n) { for (int i = 0; i != n; i++) a[i] ^= b[i]; }
static NI void uns(unsigned n) { for (unsigned i = 0; i < n; i++) a[i] ^= b[i]; }
static NI void unsoff(unsigned n, unsigned k) { for (unsigned i = 0; i < n; i++) a[i + k] ^= b[i]; }
static NI void wrap(unsigned from, unsigned n) { for (unsigned i = 0; i < n; i++) c[(from + i) & 255] = 1, d[i] += 1; }
static NI void wrapu(unsigned from, unsigned n, u8* p) { for (unsigned i = from; i != n; i++) p[i & 127] += 2; }
static NI void ulong_(unsigned long n) { for (unsigned long i = 0; i < n; i++) a[i] -= 7; }
static NI void size8(u8 n) { for (u8 i = 0; i < n; i++) a[i] -= 7; }
static NI void size16(short n) { for (short i = 0; i < n; i++) d[i] = i * 0.5; }
static NI void ptr(int* p, int* e) { for (; p < e; p++) *p = -*p; }
static NI void ptrne(int* p, int* e) { while (p != e) *p++ += 9; }
static NI void ptrdown(int* p, int* e) { while (e > p) *--e += 9; }
static NI void countdown(int n) { int* p = a; const int* q = b; while (n-- > 0) *p++ = *q++; }
static NI void dowhile(int n) { int i = 0; do { a[i] = b[i] + 1; i++; } while (i < n); }
static NI void bound(int* n) { for (int i = 0; i < *n; i++) a[i] = i + 5; }
static NI void bound2(int* p, int* n) { for (int i = 0; i < *n; i++) p[i] = 40; }
static NI void factor(int* p, int* k) { for (int i = 0; i < 60; i++) p[i] = b[i] * *k; }
static NI int leave(int n, int v) { int i; for (i = 0; i < n; i++) a[i] = v; return i; }
static NI int leave2(int n) { int i, k = 5, s = 0; for (i = 0; i < n; i++, k += 7) s += a[i] * k; return i + k + s; }
static NI void fixed12(void) { for (int i = 0; i < 12; i++) a[i] += b[i]; for (int i = 0; i < 100; i++) c[i] ^= 1; for (int i = 0; i < 7; i++) b[i] = 2; }
static NI void mixed(int n) { for (int i = 0; i < n; i++) { d[i] = a[i]; c[i] = (u8)b[i]; a[i] = c[i + 1] * 3; } }
static NI void start(int from, int n) { for (int i = from; i < n; i++) a[i] = b[i] + i; }
static NI int maxwrap(int from) { int s = 0; for (int i = from; i < 2000000000; i += 1000003) s += i >> 20; return s; }
static NI void nest(int n, int m) { for (int i = 0; i < n; i++) for (int j = 0; j < m; j++) a[i * m + j] += b[j] * i; }
static NI void tri(int n) { for (int i = 0; i < n; i++) for (int j = i; j < n; j++) d[i] += a[j]; }
int main(void) {
  for (int n = 0; n <= 67; n++) {
    set(); up(n); sum(); upto(n); downto(n); down(n); sum(); by3(n * 3); by2(n * 2); sum(); ne(n); uns((unsigned)n); unsoff((unsigned)n, 5); sum(); wrap(200, (unsigned)n); wrap(~0u - 20, (unsigned)n); wrapu(~0u - 9, (unsigned)n, c); sum();
    ulong_((unsigned long)n); size8((u8)n); size16((short)n); sum(); ptr(a + 3, a + 3 + n); ptrne(a + 1, a + 1 + n); ptrdown(a + 2, a + 2 + n); sum(); countdown(n); sum(); dowhile(n); sum(); show("counts");
    set(); a[70] = n; bound(&a[70]); sum(); set(); a[n / 2] = 67; bound(&a[n / 2]); sum(); set(); b[5] = n; bound2(b, b + 5); sum(); set(); b[80] = n; bound2(b, b + 80); sum(); set(); factor(a, a + n); sum(); set(); factor(a, b + n); sum(); set(); factor(b + n, b + 1); sum(); show("bounds");
    h((u64)leave(n, n)); h((u64)leave2(n)); fixed12(); mixed(n); start(n / 2, n); start(-3 + 3, n); sum(); h((u64)maxwrap(n << 24)); set(); nest(5, n); tri(n); sum(); show("others");
  }
  return 0;
}
