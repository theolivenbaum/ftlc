// GCC's gnu99-init-1: nested range designators, initializers that replace earlier ones.
#include <stdio.h>
typedef unsigned short char16_t;
int a[][2][4] = { [2 ... 4][0 ... 1][2 ... 3] = 1, [2] = 2, [2][0][2] = 3 };
struct I { int J; int K[3]; int L; }; struct M { int N; struct I O[3]; int P; };
struct M n[] = { [0 ... 5].O[1 ... 2].K[0 ... 1] = 4, 5, 6, 7 };
struct M o[] = { [0 ... 5].O = { [1 ... 2].K[0 ... 1] = 4 }, [5].O[2].K[2] = 5, 6, 7 };
struct M p[] = { [0 ... 5].O[1 ... 2].K = { [0 ... 1] = 4 }, [5].O[2].K[2] = 5, 6, 7 };
int q[3][3] = { [0 ... 1] = { [1 ... 2] = 23 }, [1][2] = 24 };
struct X { int x, y, z; }; struct X r[4] = { [0 ... 3] = {1, 2, 3}, [1] = {4}, [2].y = 9, [0] = {.z = 5}, {.y = 6} };
struct U { union { struct { int i, j; } s; char c; } u; int k; } u1 = {.u.s.i = -1, .u.s.j = -2, .k = 3}, u2 = {.u.s = {-1, -1}, .u.c = 1};
const char* t[] = { [0 ... 2] = "x", [1] = "y", "z" }; struct { unsigned b : 3, c : 7; } bf[4] = { [0 ... 3] = {5, 99}, [2] = {.c = 1} };
struct S { char16_t s[6]; int m; } sa[] = {{{u"foo"}, 1}, [0].s[2] = u'x', [0].s[4] = u'y'}, sb[] = {{{u"foo"}, 1}, [0] = {.s[0] = u'b'}}, sc[] = {{{u"foo"}, 1}, [0].s = {u"a"}, [0].m = 2};
struct X xs[3] = {{1, 2, 3}, {4, 5, 6}, {7, 8, 9}, [1] = {.y = 1}, {.z = 2}, [0] = {}}; struct U u3 = {{{1, 2}}, 3, .u.c = 4}, u4 = {{{1, 2}}, 3, .u = {.c = 5}};
static int calls; static int f(void) { return ++calls; }
static void d(const char* s, const void* v, int c) { const int* x = v; printf("%s", s); for (int i = 0; i < c; i++) printf(" %d", x[i]); puts(""); }
struct D { int x, y[2]; struct { int p, q; } z[3]; int w; };
static __attribute__((noinline)) void dirty(int k) { volatile int a[64]; for (int i = 0; i < 64; i++) a[i] = k + i; }
static __attribute__((noinline)) void twice(int k) { struct D v = {k, {540, 519, [0] = 629}, {{.p = 832, 672, .q = 308}, {173, .p = 189, .p = 663}}, 291, .w = 22}; d("twice", &v, 10); }
int main(void) {
  dirty(7); twice(3);
  d("a", a, sizeof a / 4); d("n", n, sizeof n / 4); d("o", o, sizeof o / 4); d("p", p, sizeof p / 4); d("q", q, 9); d("r", r, 12); d("u1", &u1, 3); printf("%d %s%s%s\n", u2.u.c, t[0], t[1], t[2]); d("bf", bf, 4); d("sa", sa, 4); d("sb", sb, 4); d("sc", sc, 4); d("xs", xs, 9); printf("%d %d %d %d\n", u3.u.c, u3.k, u4.u.c, u4.k);
  int l[6] = {[1] = f(), f(), [4] = f()}; d("l", l, 6); struct X s = {7, 8, 9}, m[3] = {s, [1].y = f(), [2] = {f(), .z = 4}}; d("m", m, 9); return 0; }
