// Constants of a function in its lambdas: captured where their address may count, and constant all the same.
#include <algorithm>
#include <cstdio>
#include <type_traits>
const int& pick(const int& a, const int& b) { return a < b ? b : a; }
int main() {
  const int a = 4; constexpr int k = 9; int n = 2;
  auto f = [&](const int* p) { const int& b = a; return &b == p; };
  auto g = [&](const int* p) { return &a == p; };
  auto h = [=](const int* p) { const int& b = a; return &b == p; };
  auto i = [&]() -> const int& { return pick(a, n); };
  auto j = [] { return a + k; };
  auto l = [&] { int t[k]; return sizeof t + a; };
  auto m = [&] { return std::max(k, n); };
  auto o = [&](auto x) { const int& b = a; return &b == x; };
  printf("%d %d %d %d %d %d %d %d\n", f(&a), g(&a), h(&a), i(), j(), (int)l(), m(), o(&a));
  printf("%d %d %d\n", (int)sizeof j, (int)std::is_empty_v<decltype(l)>, (int)std::is_empty_v<decltype(j)>);
  int (*fp)() = [] { return k; }; printf("%d\n", fp());
}
template <int N> struct V { static constexpr int v = N; };
int g2() { const int a = 4; constexpr double d = 2.5;
  auto f = [a] { int t[a]; t[0] = 1; return sizeof t + V<a>::v; }; auto g = [=] { constexpr int z = a; return z + pick(a, 3); }; auto h = [&] { return [&] { return &a; }(); };
  auto i = [=] { switch (4) { case a: return d; } return pick(a, 1) + d; }; auto j = [&] { const double& r = d; return &r == &d; };
  printf("%d %d %d %.1f %d\n", (int)f(), g(), h() == &a, i(), j()); return 0; }
int g3 = g2();
