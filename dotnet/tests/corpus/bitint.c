// c23
#include <stdio.h>
#include <stdarg.h>
typedef _BitInt(37) i37; typedef unsigned _BitInt(5) u5; typedef _BitInt(100) i100; typedef unsigned _BitInt(65) u65; typedef unsigned _BitInt(128) u128b;
#define P(x) do { __typeof__(x) t_ = (x); unsigned __int128 u_ = (unsigned __int128)(__int128)t_; printf("%s: %zu %016lx %016lx\n", #x, sizeof t_, (long)(u_ >> 64), (long)u_); } while (0)
i37 g = 12345678901wb; u5 gu = 31; i100 gw = -1234567890123456789012345wb; u65 g65 = 0x1ffffffffffffffffuwb; struct S { char c; i37 a; u5 b : 3; i100 w : 77; __int128 q : 90; unsigned __int128 z : 10; } gs = {1, -5, 7, -99, 12345, 1023};
i37 add(i37 a, u5 b) { return a + b; } i100 mul(i100 a, i37 b) { return a * b; }
long va(int n, ...) { va_list ap; va_start(ap, n); long s = 0; while (n--) { s += va_arg(ap, i37); s += (long)va_arg(ap, i100); s += va_arg(ap, u5); } va_end(ap); return s; }
int main(void) {
  volatile i37 a = 68719476735wb, b = 3; volatile u5 u = 30; volatile i100 w = gw; volatile u65 x = g65;
  P(a + b); P(a * b); P(a / b); P(a % b); P(-a); P(~a); P(a << 3); P(a >> 5); P(u + u); P((u5)(u + b)); P(u * 2); P(u << 1); P(a + u); P(a + 1); P(a + 1L); P(u + 1); P(w + a); P(w * b); P(w / a); P(w % a); P(w >> 50); P(w << 20); P(x + 1); P(x * x); P(x >> 60); P(x / 10); P(~x); P(w < a); P(w == gw);
  P(add(a, u)); P(mul(w, b)); P((i37)gs.a); P((int)gs.b); P((i100)gs.w); P((__int128)gs.q); P((unsigned)gs.z); gs.w = -7; gs.q = -1; gs.z = 5; gs.b++; P((i100)gs.w); P((__int128)gs.q); P((unsigned)gs.z); P((int)gs.b); printf("%zu %zu\n", sizeof gs, _Alignof(struct S));
  u++; u++; P(u); a++; P(a); w += 1000; P(w); w--; P(w); u = 40; P(u); P((i37)1e10); printf("%g %g\n", (double)w, (double)a); P((_Bool)u); P(1 ? a : u); P(5wb); P(5uwb); P(-5wb); printf("%ld\n", va(2, a, w, u, b, gw, gu));
  int arr[3] = {1, 2, 3}; P(arr[(u5)2]); switch (u) { case 8: puts("8"); } for (u5 i = 28; i; i++) printf("%d ", (int)i); puts(""); P((u5)~u); P(!u); i37 *p = &g; *p += 5; P(*p); P((u128b)-1);
  int o; long ol; __int128 o1; i37 oi; printf("%d\n", __builtin_add_overflow(2147483647, 1, &o)); printf("%d\n", __builtin_mul_overflow((__int128)1 << 100, 1 << 30, &o1)); P(o1); printf("%d\n", __builtin_sub_overflow((__int128)5, 10ul, &ol)); P(ol); printf("%d\n", __builtin_add_overflow(-1, (unsigned __int128)1, &o1));
}
