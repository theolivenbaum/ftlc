// The value of a range is evaluated once, also in braces and when a later designator replaces its first element; a value without
// braces for a member with members itself. Clang does not compile ranges in local initializers: it gets the same in long form.
#include <stdio.h>
struct X { int x, y; }; struct I { int x, y[4]; };
struct I o[2] = { [0] = 130, [0 ... 1].y = 10 }, q[3] = { [2 ... 2] = -97, [1] = 463 };
int a[3][2][2] = { [0 ... 2][0 ... 1][1] = 1, [1] = 2 }; char s[2][4] = { [1] = "abc", [1][1] = 'x', [0 ... 1][2] = 'y' };
static int n; static int f(void) { return ++n; } static struct X g(void) { return (struct X){++n, 7}; }
static void show(const char* name, const void* v, int c) { const int* x = v; printf("%s", name); for (int i = 0; i < c; i++) printf(" %d", x[i]); printf(" (%d)\n", n); n = 0; }
int main(void) {
  show("o", o, 10); show("q", q, 15); show("a", a, 12); show("s", s, 2);
#ifdef __clang__
  int t = f(); struct X m[2] = {{t, 4}, {t, 4}}; show("m", m, 4);
  t = f(); int r[4] = {5, t, t, t}; show("r", r, 4);
  struct X u = g(); struct X w[3] = {u, {8, 9}, u}; show("w", w, 6);
  t = f(); struct I z[2] = {{.y = {t}}, {.y = {t, 7}}}; show("z", z, 10);
  t = f(); int t2 = f(); struct { struct X p[2]; int k; } d[2] = {{{{1, t}, {1, t}}, t2}, {{{1, t}, {1, t}}, t2}}; show("d", d, 10);
#else
  struct X m[2] = { [0 ... 1] = {f(), 4} }; show("m", m, 4);
  int r[4] = { [0 ... 3] = f(), [0] = 5 }; show("r", r, 4);
  struct X w[3] = { [0 ... 2] = g(), [1] = {8, 9} }; show("w", w, 6);
  struct I z[2] = { [0 ... 1].y = f(), 7 }; show("z", z, 10);
  struct { struct X p[2]; int k; } d[2] = { [0 ... 1] = { .p = { [0 ... 1] = {1, f()} }, f() } }; show("d", d, 10);
#endif
  return 0; }
