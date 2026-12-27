// Constants that change after all: initialized by code, with a mutable member, or changed by their destructor.
#include <cstdio>
#include <string>
struct M { int a; mutable int n; };
const M g = {1, 2}; constexpr M c = {3, 4}; static const M arr[2] = {{1,2},{3,4}};
struct D { int v; mutable int hits; D(int x) : v(x), hits(0) {} int get() const { return ++hits + v; } };
const D d(5); constinit const M ci = {5, 6};
struct H { const int id; M m; }; const H h = {1, {2, 3}};
struct Base { int q; Base() : q(9) {} }; const Base b;
struct S { static const int k; }; int z = 4; const int S::k = z + 1;
template <class T> struct T1 { static const T v; }; template <class T> const T T1<T>::v = T(z) * 2;
inline const int inl = z * 3;
const std::string s = "hello, constant world of strings";
const int& r = z; static const int late = r + 1;
int use(const M& m) { m.n++; return m.n; }
struct E { int n; constexpr E(int n) : n(n) {} ~E() { n += 5; printf("~E %d\n", n); } };
const E e = 3;
__attribute__((noinline)) int once() { static const int h = [] { int x = 1; for (int i = 0; i < z; i++) x = x * 3 + i; return x; }(); return h; }
int main() {
  printf("%d %d %d\n", once(), once(), e.n);
  g.n = 7; c.n += 10; arr[1].n = 9; h.m.n = 8; ci.n = 1; int u = use(g);
  printf("%d %d %d %d %d %d\n", g.n, c.n, arr[1].n, h.m.n, ci.n, u);
  int d1 = d.get(), d2 = d.get(); printf("%d %d %d\n", d1, d2, d.hits);
  printf("%d %d %d %d %d %s %d\n", b.q, S::k, T1<int>::v, inl, late, s.c_str(), (int)T1<double>::v);
  static const double sd[3] = {z * 1.5, 2, 3}; static const M sm = {z, z}; sm.n++;
  printf("%g %d %d\n", sd[0] + sd[1], sm.a, sm.n);
}
