// c23
// _BitInt(65) to _BitInt(128) are aligned to 8 bytes on x86-64, unlike __int128, and to 16 on ARM64 (GCC 14 for it wrote that output).
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
typedef _BitInt(100) B; typedef unsigned _BitInt(128) U;
struct S { char c; B b; char d; U u; char e; }; struct P { long a; B b; };
__attribute__((noinline)) B add(char c, B a, int k, U b, struct P p) { return a + (B)b + p.b + c + k; }
long va(int n, ...) { va_list l; va_start(l, n); long r = 0; while (n--) { r += va_arg(l, int); r = r * 3 + (long)va_arg(l, B); } va_end(l); return r; }
B g[5] = {1, 2, 3, 4, 5}; struct S gs[2] = {{1, 2, 3, 4, 5}, {6, 7, 8, 9, 10}};
int main(void) {
  printf("%zu %zu %zu %zu %zu\n", _Alignof(B), _Alignof(U), sizeof(struct S), _Alignof(struct S), sizeof(struct P));
  struct S s[3]; memset(s, 0, sizeof s); for (int i = 0; i < 3; i++) { s[i].b = ((B)i << 90) - 1; s[i].u = (U)-1 - i; s[i].d = i; }
  for (int i = 0; i < 3; i++) printf("%lx %lx %d\n", (long)(s[i].b >> 64), (long)(s[i].u), s[i].d);
  struct P p = {1, 2}; printf("%ld %ld\n", (long)add(1, 2, 3, 4, p), va(2, 1, (B)2, 3, (B)4)); B t = 0; for (int i = 0; i < 5; i++) t += g[i] * gs[i & 1].b * (B)gs[i & 1].u; printf("%ld\n", (long)t);
  char buf[64]; B *q = (B *)(buf + 8); *q = 5; *q *= 7; q[1] = *q / 3; printf("%ld %ld %g\n", (long)*q, (long)q[1], (double)q[0]);
  static B sb = 9; static struct { char c; B x[2]; } sc = {1, {2, 3}}; printf("%ld %ld\n", (long)(sb + sc.x[1]), (long)((char *)&sc.x - (char *)&sc));
}
