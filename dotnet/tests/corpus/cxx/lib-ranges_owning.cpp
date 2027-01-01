#include <ranges>
#include <vector>
#include <algorithm>
#include <memory>
#include <cstdio>
#include <string>
#include <sstream>
// What 202110 to 202302 added: owning views, views without default constructors, move-only views, no more poison pills.
struct V : std::ranges::view_interface<V> { int* p; explicit V(int* q) : p(q) {} int* begin() const { return p; } int* end() const { return p + 2; } };
struct M { std::unique_ptr<int> u; int n; M(int n) : n(n) {} M(M&&) = default; M& operator=(M&&) = default; int* begin() { return &n; } int* end() { return &n + 1; } };
namespace n { struct X { int a[2]; friend int* begin(X& x) { return x.a; } friend int* end(X& x) { return x.a + 2; } friend const int* begin(const X& x) { return x.a; } friend const int* end(const X& x) { return x.a + 2; } }; }
int main() { int a[] = {1, 2}; static_assert(std::ranges::view<V>); static_assert(!std::default_initializable<V>);
  for (int i : V(a) | std::views::transform([](int i) { return i * 2; })) printf("%d ", i);
  auto o = std::vector{3, 1, 2} | std::views::filter([](int i) { return i > 1; }); for (int i : o) printf("%d ", i);
  static_assert(!std::copyable<std::ranges::owning_view<std::vector<std::unique_ptr<int>>>>);
  auto w = std::views::all(M(5)); static_assert(std::is_same_v<decltype(w), std::ranges::owning_view<M>>); for (int i : w) printf("%d ", i);
  n::X x{{7, 8}}; for (int i : x | std::views::all) printf("%d ", i); std::istringstream is("1 2 3"); for (int i : std::views::istream<int>(is)) printf("%d ", i); puts(""); }
