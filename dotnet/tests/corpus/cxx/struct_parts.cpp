// Small structs as parameters and results: by value, through pointers, empty, with deleted copies, partly padded, recursive.
#include <cstdio>
#include <string_view>
#include <utility>
#include <optional>
struct P { int a, b; }; struct M { char c; long l; }; struct F { float x, y; double z; }; struct E {}; struct L { long a, b, c; };
struct NC { int v; NC(int x) : v(x) {} NC(const NC&) = delete; NC(NC&& o) : v(o.v) { o.v = -1; } };
struct Bits { unsigned a : 3, b : 9; int c; }; union Un { int i; float f; }; struct Arr { short s[5]; }; struct Nest { P p; M m; };
#define NI [[gnu::noinline]]
NI P swap(P p) { return {p.b, p.a}; }
NI M more(M m, E, int k) { m.l += k; m.c++; return m; }
NI F scale(F f, float k) { f.x *= k; f.y *= k; f.z *= k; return f; }
NI L three(L l, P p) { l.a += p.a; l.c += p.b; return l; }
NI int take(NC n) { return n.v * 2; }
NI NC give(int x) { return NC(x); }
NI Bits bits(Bits b) { b.a++; b.b += b.a; b.c = -b.c; return b; }
NI float un(Un u) { u.f *= 2; return u.f; }
NI Arr arr(Arr a, int i) { a.s[i] += 10; return a; }
NI Nest nest(Nest n) { std::swap(n.p.a, n.p.b); n.m.l = n.p.a; return n; }
NI std::string_view tail(std::string_view s, int n) { return n == 0 || s.empty() ? s : tail(s.substr(1), n - 1); }
NI std::optional<int> half(std::optional<int> x) { if (!x || *x % 2) return {}; return *x / 2; }
NI std::pair<int, long> fib(int n) { if (n == 0) return {0, 1}; auto [a, b] = fib(n - 1); return {(int)b, a + b}; }
struct O { P p; NI P get() const { return p; } NI O& set(P q) { p = q; return *this; } NI virtual P twice(P q) { return {q.a * 2, p.b}; } };
struct Q : O { P twice(P q) override { return {q.b, q.a * 3}; } };
int main() {
  P (*volatile fp)(P) = swap; P p = fp({1, 2}); printf("%d %d\n", p.a, p.b);
  M m = more({'a', 1L << 40}, {}, 3); printf("%c %ld\n", m.c, m.l);
  F f = scale({1, 2, 3}, 1.5f); printf("%g %g %g\n", f.x, f.y, f.z);
  L l = three({1, 2, 3}, p); printf("%ld %ld %ld\n", l.a, l.b, l.c);
  NC n = give(21); printf("%d ", take(std::move(n))); printf("%d\n", n.v);
  Bits b = bits({6, 100, 5}); printf("%d %d %d\n", b.a, b.b, b.c);
  Un u; u.f = 1.25f; printf("%g %g\n", un(u), u.f);
  Arr a = arr({{1, 2, 3, 4, 5}}, 4); printf("%d %d\n", a.s[0], a.s[4]);
  Nest q = nest({{1, 2}, {'x', 9}}); printf("%d %d %c %ld\n", q.p.a, q.p.b, q.m.c, q.m.l);
  printf("%s %d %d\n", tail("abcdef", 4).data(), half(8).value_or(-1), half(7).value_or(-1));
  auto [x, y] = fib(30); printf("%d %ld\n", x, y);
  Q o; o.set({3, 4}); O* volatile op = &o; P r = op->twice(o.get()); printf("%d %d\n", r.a, r.b);
  P (O::*volatile mp)(P) = &O::twice; r = (o.*mp)({5, 6}); printf("%d %d\n", r.a, r.b);
}
