#include <vector>
#include <map>
#include <compare>
#include <cstdio>
template <class T> struct J {
  using array = std::vector<J>; using object = std::map<int, J>;
  array a; T v;
  bool operator==(const J& o) const { return v == o.v && a == o.a; }
  template <class U> requires std::is_scalar_v<U> bool operator==(U r) const { return v == r; }
  std::partial_ordering operator<=>(const J& o) const noexcept { if (a.size() && o.a.size()) return a <=> o.a; return v <=> o.v; }
  template <class U> requires std::is_scalar_v<U> std::partial_ordering operator<=>(U r) const noexcept { return v <=> r; }
};
int main() { J<int> x{{}, 1}, y{{x}, 2}, z{{x, x}, 2}; printf("%d %d %d %d\n", x < y, y < z, z < y, y == y); }
struct Q { int x; bool operator<(const Q& o) const { return x < o.x; } bool operator==(const Q&) const = default; };
struct More { More() { std::vector<Q> a{{1}}, b{{2}}; printf("%d %d %d\n", (a <=> b) < 0, a < b, std::vector{1.0} <=> std::vector{0.5, 1.0} > 0);
  printf("%d %d\n", std::is_same_v<decltype(std::vector{1} <=> std::vector{2}), std::strong_ordering>, std::is_same_v<decltype(a <=> b), std::weak_ordering>); } } more;
