// Closures without captures are default constructible and assignable, with captures not; none is an aggregate.
#include <cstdio>
#include <set>
#include <type_traits>
#include <string>
#include <map>
auto less = [](const std::string& a, const std::string& b) { return a.size() != b.size() ? a.size() < b.size() : a < b; };
template <class F> struct Holder { F f; int operator()(int x) const { return f(x); } };
template <class T> struct Tagged { [[no_unique_address]] T t = T(); int v = 1; };
struct Base { int a; Base(int x = 5) : a(x) {} };
struct Derived : Base { using Base::Base; int b = 2; };
struct Point { int x = 3, y = 4; constexpr int sum() const { return x + y; } };
constexpr int local() { constexpr Point p; return p.sum(); }
int main() {
  int n = 2;
  auto plain = [](int x) { return x + 1; };
  auto by = [n](int x) { return x + n; };
  auto ref = [&](int x) { return x * n; };
  using P = decltype(plain); using B = decltype(by); using R = decltype(ref);
  static_assert(std::is_default_constructible_v<P> && std::is_copy_assignable_v<P>);
  static_assert(!std::is_default_constructible_v<B> && !std::is_copy_assignable_v<B>);
  static_assert(!std::is_default_constructible_v<R> && !std::is_aggregate_v<P> && !std::is_aggregate_v<B>);
  static_assert(std::is_empty_v<P> && std::is_copy_constructible_v<B>);
  std::set<std::string, decltype(less)> s{"pear", "fig", "apple", "kiwi"};
  for (auto& x : s) printf("%s ", x.c_str());
  std::map<int, int, decltype([](int a, int b) { return a > b; })> m{{1, 2}, {3, 4}};
  printf("%d %d %d\n", m.begin()->first, Holder<P>{}(4), Holder<B>{by}(4));
  Tagged<P> t; printf("%d %d\n", t.t(1), t.v);
  static_assert(local() == 7);
  Derived d, e(9); printf("%d %d %d\n", d.a, e.a, e.b);
}
