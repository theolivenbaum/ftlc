// Arrays and user closures in pipes, and pipes composed first.
#include <cstdio>
#include <ranges>
#include <vector>
#include <list>
namespace v = std::views;
struct Twice : std::ranges::range_adaptor_closure<Twice> {
  template <std::ranges::viewable_range R> auto operator()(R&& r) const { return std::forward<R>(r) | v::transform([](int x) { return x * 2; }); }
};
void show(const char* n, auto&& r) { printf("%s:", n); for (auto&& x : r) printf(" %d", (int)x); puts(""); }
int main() {
  int a[] = {5, 1, 4, 2, 3};
  const int c[] = {1, 2, 3, 4, 5, 6};
  auto odd = [](int x) { return x % 2 != 0; };
  auto sq = [](int x) { return x * x; };
  show("take", a | v::take(2)); show("take c", c | v::take(3));
  show("drop", a | v::drop(3)); show("drop c", c | v::drop(4));
  show("transform", a | v::transform(sq)); show("transform c", c | v::transform(sq));
  show("reverse", a | v::reverse); show("reverse c", c | v::reverse);
  show("filter", a | v::filter(odd)); show("filter c", c | v::filter(odd) | v::reverse);
  show("twice", a | Twice{}); show("twice c", c | Twice{} | v::take(2));
  auto both = v::filter(odd) | v::transform(sq);
  show("both", a | both); show("both c", c | both); show("both list", std::list{1, 2, 3} | both);
  auto own = Twice{} | v::reverse;
  show("own", a | own); show("own v", std::vector{1, 2, 3} | own);
  auto three = v::drop(1) | (v::take(3) | v::reverse);
  show("three", a | three); show("three c", c | three);
  show("chunks", c | v::chunk(2) | v::transform([](auto r) { return *r.begin(); }));
  show("zip", v::zip(a, c) | v::transform([](auto t) { return std::get<0>(t) * std::get<1>(t); }));
  for (int& x : a | v::take(2)) x = 0;
  show("written", a); show("same", v::all(a) | v::take_while([](int x) { return x == 0; }));
}
