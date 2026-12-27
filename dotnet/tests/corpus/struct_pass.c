// Structs of every small size and shape as arguments, results, copies and members.
#include "common.h"
#define S(N) struct s##N { u8 b[N]; }; static NI struct s##N r##N(struct s##N x, int k) { for (int i = 0; i < N; i++) x.b[i] = (u8)(x.b[i] * 3 + k); return x; } \
  static void t##N(void) { struct s##N a, b; for (int i = 0; i < N; i++) a.b[i] = (u8)(i * 7 + N); b = r##N(a, 5); a = r##N(r##N(b, 1), 2); struct s##N c[3] = {a, b, a}; c[1] = c[2]; c[2] = r##N(c[0], 9); for (int i = 0; i < 3 * N; i++) h(((u8*)c)[i]); for (int i = 0; i < N; i++) h(a.b[i] + b.b[i]); }
#define ALL(X) X(1) X(2) X(3) X(4) X(5) X(6) X(7) X(8) X(9) X(10) X(11) X(12) X(13) X(15) X(16) X(17) X(23) X(24) X(25) X(31) X(32) X(33) X(40) X(47) X(63) X(64) X(65) X(100) X(255) X(256) X(257) X(1000)
ALL(S)
struct M { char c; double d; short s; float f[3]; }; struct F2 { float x, y; }; struct FI { float x; int y; }; struct DD { double x, y; }; struct IP { int* p; long n; }; struct LD { long double v; char t; };
static NI struct M m(int a, struct M x, double b, struct F2 y, struct FI z, struct DD w, long c, struct IP p, struct LD l, int d) { x.d += b + y.x * y.y + z.x * (float)z.y + w.x / w.y; x.c = (char)(x.c + a + d); x.s = (short)(x.s + *p.p + p.n + c); x.f[1] = (float)l.v + l.t; return x; }
struct N { struct { struct M a[2]; int k; } in; union { long l; char c[8]; } u; }; static NI long deep(struct N n) { n.in.a[1].s++; n.u.c[0] ^= 1; return n.in.a[1].s + n.u.l + n.in.k; }
typedef struct M (*Fn)(int, struct M, double, struct F2, struct FI, struct DD, long, struct IP, struct LD, int); struct L { struct L* next; int v; }; static NI struct L cons(struct L* n, int v) { return (struct L){n, v}; }
static NI struct DD swap(struct DD a) { return (struct DD){a.y, a.x}; } struct E {}; static NI int empty(struct E e, int x) { (void)e; return x; }
int main(void) {
#define T(N) t##N();
  ALL(T) show("sizes"); int q = 1000; Fn volatile fn = m; struct M a = {1, 2.5, 3, {4, 5, 6}};
  struct M r = fn(2, a, 1.25, (struct F2){2, 3}, (struct FI){0.5f, 8}, (struct DD){9, 4}, 11, (struct IP){&q, 7}, (struct LD){1.5L, 3}, 30); printf("%d %g %d %g %g %g\n", r.c, r.d, r.s, r.f[0], r.f[1], r.f[2]);
  struct N n = {{{a, r}, 17}, {123456}}, n2 = n; printf("%ld %ld %d\n", deep(n), n.u.l, memcmp(&n.in.k, &n2.in.k, 4)); struct L x = cons(0, 1), y = cons(&x, 2), z = cons(&y, 3); int s = 0; for (struct L* p = &z; p; p = p->next) s = s * 10 + p->v;
  printf("%d %g %d\n", s, swap(swap(swap((struct DD){1, 2}))).x, empty((struct E){}, 5)); struct M arr[4] = {a, r}; arr[3] = arr[1]; arr[0] = q > 5 ? arr[3] : arr[2]; printf("%g %g %g\n", arr[0].d, arr[2].d, (arr[1] = a).d); return 0;
}
