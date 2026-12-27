// ftlc: c++26
#ifdef __cpp_contracts
import std;
import std.compat;
#else
#include <bits/stdc++.h>
#endif
struct P {
  int x, y;
  auto operator<=>(const P&) const = default;
};
int main() {
  std::vector<std::string> v{"b", "a", "c"};
  std::ranges::sort(v);
  for (const auto& s : v) std::cout << s << std::endl;
  std::map<P, std::string> m{{{2, 1}, "late"}, {{1, 5}, "early"}};
  for (const auto& [k, t] : m) std::cout << std::format("{:>3},{} {}\n", k.x, k.y, t);
  std::cout.flush();
  auto p = std::make_unique<int>(4);
  std::optional<double> o = std::sqrt(16.0);
  uint32_t u = 7;
  printf("%d %g %u %zu\n", *p, *o, u, strlen("four"));
  for (int i : std::views::iota(1, 9) | std::views::filter([](int i) { return i % 3 == 0; })) std::printf("%d\n", i);
}
