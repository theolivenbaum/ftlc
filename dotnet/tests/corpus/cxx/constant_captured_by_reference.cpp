// A constant named in a lambda that captures by reference is the object itself where a reference binds to it, also as an
// arm of a conditional expression; the generic lambda and the conditional one made a copy.
#include <cstdio>
const int& pick(const int& a, const int& b) { return a < b ? b : a; }
const int* at(const int& a) { return &a; }
struct R { const int& r; };
struct W { const int& r; W(const int& r) : r(r) {} };
template <class T> int tf(T) { const int n = 7; auto g = [&](const int* x) { const int& b = n; return &b == x; }; return g(&n); }
static int late();
static void generic();
static void results();
int main() {
  const int a = 4; int n = 2; constexpr long k = 8;
  auto f1 = [&](const int* x) { const int& b = a; return &b == x; };
  auto f2 = [&](const int* x) { return at(a) == x; };
  auto f3 = [&](const int* x) { return &pick(a, n) == x; };
  auto f4 = [&](const int* x) { W w(a); return &w.r == x; };
  auto f5 = [&](const int* x) { const int& b = x ? a : n; return &b == x; };
  auto f6 = [&a](const int* x) { const int& b = a; return &b == x; };
  auto f7 = [=](const int* x) { const int& b = a; return &b == x; };
  auto f8 = [&](int x) { int t[a]; return sizeof t + k + a; };
  auto f9 = [](int x) { return a + k + x; };
  auto fa = [&](const int* x) { return [&](auto y) { const int& b = a; return &b == y; }(x); };
  auto fb = [&](const int* x) { return [&] { const int& b = a; return &b == x; }(); };
  auto fc = [&](const int* x) -> const int& { return a; };
  auto fd = [&](const long* x) { const long& b = k; return &b == x; };
  auto fe = [&](const int* x) { auto&& b = a; return &b == x; };
  printf("%d%d%d%d%d%d%d %d %ld %d%d%d%d%d %d\n", f1(&a), f2(&a), f3(&a), f4(&a), f5(&a), f6(&a), f7(&a), (int)f8(1), f9(1), fa(&a), fb(&a), &fc(&a) == &a, fd(&k), fe(&a), tf(1));
  generic(), results();
  printf("%d\n", late());
}
static int late() {
  const int a = 4; const int z = 6; int n = 2;
  auto g = [&](bool x) { const int& b = x ? a : n; n++; return b; };
  auto h = [&](bool x) { return [](const int& b, int& m) { m += 10; return b; }(x ? a : n, n); };
  auto i = [&](bool x) { const int& b = x ? a : z; return (&b == &a) + 2 * (&b == &z); };
  auto j = [&](bool x) { const long& b = x ? a : n; n++; return (int)b; };
  return g(0) * 100000 + g(1) * 10000 + h(0) * 100 + i(1) * 10 + i(0) + j(0) * 1000000;
}
static void generic() {
  const int a = 4; int n = 2; constexpr long k = 8;
  auto f1 = [&](auto x) { const int& b = a; return &b == x; };
  auto f2 = [&](auto x) { return at(a) == x; };
  auto f3 = [&](auto x) { return &pick(a, n) == x; };
  auto f4 = [&](auto x) { W w(a); return &w.r == x; };
  auto f5 = [&](auto x) { const int& b = x ? a : n; return &b == x; };
  auto f6 = [&a](auto x) { const int& b = a; return &b == x; };
  auto f7 = [=](auto x) { const int& b = a; return &b == x; };
  auto f8 = [&](auto x) { int t[a]; return sizeof t + k + a; };
  auto f9 = [](auto x) { return a + k + x; };
  auto fa = [&](auto x) { return [&](auto y) { const int& b = a; return &b == y; }(x); };
  auto fb = [&](auto x) { return [&] { const int& b = a; return &b == x; }(); };
  auto fc = [&](auto x) -> const int& { return a; };
  auto fd = [&](auto x) { const long& b = k; return &b == x; };
  auto fe = [&](auto x) { auto&& b = a; return &b == x; };
  printf("%d%d%d%d%d%d%d %d %ld %d%d%d%d%d %d\n", f1(&a), f2(&a), f3(&a), f4(&a), f5(&a), f6(&a), f7(&a), (int)f8(1), f9(1), fa(&a), fb(&a), &fc(1) == &a, fd(&k), fe(&a), tf(1));
}
static void results() { const int a = 4; int n = 2;
 auto f = [&](int x) -> const int& { return x ? a : n; };
 auto g = [&](auto x) -> const int& { return x ? a : n; };
 auto h = [&](int x) -> decltype(auto) { return (x ? a : n); };
 auto i = [&](int x) { R r{x ? a : n}; return &r.r == &a; };
 auto j = [&](int x) { return &(x ? a : n) == &a; };
 printf("%d%d%d%d%d\n", &f(1) == &a, &g(1) == &a, &h(1)==&a, i(1), j(1)); }
