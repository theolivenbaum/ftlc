// flags: -fsized-deallocation
#include <generator>
#include <cstdio>
#include <vector>
#include <string>
#include <ranges>
#include <memory>
#include <map>
#include <utility>
std::generator<int> iota(int a, int b) { for (; a < b; a++) co_yield a; }
struct Node { int v; std::unique_ptr<Node> l, r; };
void insert(std::unique_ptr<Node>& n, int v) { if (!n) n.reset(new Node{v}); else insert(v < n->v ? n->l : n->r, v); }
std::generator<int> walk(const Node* n) {
  if (!n) co_return;
  co_yield std::ranges::elements_of(walk(n->l.get()));
  co_yield n->v;
  co_yield std::ranges::elements_of(walk(n->r.get()));
}
std::generator<const std::string&> words(std::string s) {
  std::string w;
  for (char c : s) if (c == ' ') { if (!w.empty()) co_yield w; w.clear(); } else w += c;
  if (!w.empty()) co_yield w;
}
std::generator<int> bad(int n) { for (int i = 0; i < n; i++) co_yield i; throw std::string("bad end"); }
std::generator<int> outer() { try { co_yield std::ranges::elements_of(bad(2)); } catch (std::string& s) { printf("inner threw %s\n", s.c_str()); } co_yield 99; }
template <class T> std::generator<T> twice(T a) { co_yield a; co_yield a + a; }
std::generator<std::pair<int,std::string>> pairs() { std::map<int,std::string> m{{1,"a"},{2,"b"}}; for (auto& [k, v] : m) co_yield {k, v}; }
struct S { int k; std::generator<int> mem(int n) { while (n--) co_yield k++; } };
std::generator<long> fib() { long a = 0, b = 1; while (true) { co_yield a; a = std::exchange(b, a + b); } }
int main() {
  for (int x : iota(3, 7)) printf("%d ", x); puts("");
  std::unique_ptr<Node> t; for (int v : {5, 2, 8, 1, 9, 3}) insert(t, v);
  for (int x : walk(t.get())) printf("%d ", x); puts("");
  for (auto& w : words("the quick  brown fox")) printf("[%s]", w.c_str()); puts("");
  for (int x : outer()) printf("%d\n", x);
  for (auto x : twice(std::string("ab"))) printf("%s\n", x.c_str());
  for (double x : twice(1.5)) printf("%g\n", x);
  for (auto [k, v] : pairs()) printf("%d=%s\n", k, v.c_str());
  S s{10}; for (int x : s.mem(3)) printf("%d ", x); printf("%d\n", s.k);
  for (long x : fib() | std::views::take(10)) printf("%ld ", x); puts("");
  for (long x : fib() | std::views::filter([](long v) { return v % 2 == 0; }) | std::views::take(5)) printf("%ld ", x); puts("");
  auto l = [](auto... xs) -> std::generator<int> { (co_yield xs, ...); };
  for (int x : l(1, 2, 3)) printf("%d ", x); puts("");
  std::vector<int> v{4,5,6};
  auto e = [&]() -> std::generator<const int&> { co_yield std::ranges::elements_of(v); co_yield 7; };
  int sum = 0; for (int x : e()) sum = sum * 10 + x; printf("%d\n", sum);
}
