// Every way to use the value of an atomic object of several words, or to change it: all go through one atomic operation.
#include <stdio.h>
#include <stddef.h>
#include <stdatomic.h>
#include <complex.h>
typedef struct { long a, b; } S; typedef struct { int v[5]; } V; typedef struct { char c[3]; } C3;
_Atomic S s, s2; _Atomic V v; _Atomic C3 c3; volatile _Atomic S vs;
_Atomic __int128 q = 5; _Atomic long double ld = 1.5L; _Atomic _Complex double z = 1 + 2i; _Atomic _Complex float zf = 3 + 4i; _Atomic _Complex long double zl = 5 + 6i;
_Atomic _Float16 h = 1.5f16; _Atomic __float128 f = 2.5;
struct M { int k; _Atomic S s; _Atomic V v; _Atomic long double l; } m;
S rs(void) { return s; } V rv(void) { return v; } __int128 rq(void) { return q; } long double rl(void) { return ld; } _Complex double rz(void) { return z; } S rc(int k) { return k ? s : s2; }
long as(S x) { return x.a * 10 + x.b; } int av(V x) { return x.v[4] + x.v[0]; } int ai(__int128 x) { return (int)x; } double al(long double x) { return x; } double az(_Complex double x) { return creal(x) * 10 + cimag(x); }
int main(void) {
  s = (S){1, 2}; v = (V){{1, 2, 3, 4, 5}}; c3 = (C3){"ab"}; m.l = 3;
  S a = s, b; b = s; s2 = a; s2 = s; S c = rs(); vs = s; S d = vs; printf("%ld %ld %ld %ld %ld\n", as(a), as(b), as(s2), as(c), as(d));
  V w = v; v = (V){{6, 7, 8, 9, 10}}; printf("%d %d %d\n", av(w), av(v), av(rv())); C3 e = c3; c3 = (C3){"xy"}; C3 g; g = c3; printf("%s %s\n", e.c, g.c);
  printf("%ld %ld\n", as(rc(0)), as(rc(1))); S *p = &(S){0}; *p = s; printf("%ld\n", as(*p)); _Atomic S *ps = &s; *ps = (S){4, 5}; b = *ps; printf("%ld\n", as(b)); S arr[2] = {s, s2}; printf("%ld %ld\n", as(arr[0]), as(arr[1]));
  struct { S x; int y; } ag = {s, 3}; printf("%ld %d\n", as(ag.x), ag.y); m.s = s; m.v = v; m.l += 2; printf("%ld %d %g\n", as(m.s), av(m.v), (double)m.l);
  printf("%d %d %d %d\n", ai(q), (int)q, (int)(q + 1), (int)rq()); q *= 3; q <<= 2; q /= 7; printf("%d ", (int)q++); printf("%d ", (int)++q); printf("%d ", (int)q--); printf("%d\n", (int)-q); printf("%d %d %d\n", !q, q ? 1 : 0, q == 8); if (q && q > 3) puts("q");
  printf("%g %g %g\n", al(ld), (double)ld, (double)(ld * 2)); ld *= 3; ld -= 1; printf("%g ", (double)ld++); printf("%g ", (double)++ld); printf("%g ", (double)ld--); printf("%g\n", (double)-ld); printf("%d %d %Lg\n", !ld, ld ? 1 : 0, (long double)ld); if (ld) puts("ld");
  printf("%g %g\n", az(z), az(rz())); z *= 2; z += 1; printf("%g %g %g\n", creal(z), cimag(z), az(-z)); z++; printf("%g %d\n", az(z), z == 4 + 4i); z = z + 1i; printf("%g\n", az(z));
  zf *= 2; zf += 1; zf--; _Complex float x = zf; printf("%g %g %d\n", crealf(x), cimagf(x), zf != 0); zf = 1i; x = zf; printf("%g %g\n", crealf(x), cimagf(x));
  zl *= 2; zl += 1; _Complex long double y = zl; printf("%g %g\n", (double)creall(y), (double)cimagl(y)); zl = 7; y = zl; printf("%g\n", (double)creall(y));
  h += 1; h *= 2; h++; printf("%g %g\n", (double)h, (double)(h + 1)); _Float16 k = h; k = h--; printf("%g %g\n", (double)k, (double)h); f += 1; f *= 2; printf("%g %g\n", (double)f, (double)(f / 2));
  _Atomic S loc, l2 = s; loc = l2; a = (0, loc); printf("%ld\n", as(a)); S u = (l2 = (S){1, 1}); printf("%ld %ld\n", as(u), as(l2 = u)); ld = q; q = ld; z = ld; printf("%g %d %g\n", (double)ld, (int)q, az(z));
  __auto_type au = s; typeof(s) ty = s2; printf("%ld %ld\n", as(au), as(ty)); _Bool bb = ld; int n = ld; n += ld; n += q; printf("%d %d\n", bb, n); (void)s; s;
  printf("%zu %zu %zu %zu\n", _Alignof(s), _Alignof(v), _Alignof(zl), offsetof(struct M, l) % _Alignof(long double));
}
