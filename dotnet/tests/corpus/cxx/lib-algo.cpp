#include <algorithm>
#include <numeric>
#include <vector>
#include <functional>
#include <array>
#include <cstdio>
#include <deque>
#include <list>
struct P { int a; double b; bool operator==(const P&) const = default; auto operator<=>(const P&) const = default; };
int main() {
  std::vector<int> v(10); std::iota(v.begin(), v.end(), 1); std::reverse(v.begin(), v.end()); std::sort(v.begin(), v.end(), [](int a, int b) { return a % 3 != b % 3 ? a % 3 < b % 3 : a < b; });
  for (int x : v) printf("%d ", x); printf("\n"); printf("%d %d\n", std::accumulate(v.begin(), v.end(), 0), *std::max_element(v.begin(), v.end()));
  auto it = std::find_if(v.begin(), v.end(), [](int x) { return x > 5; }); printf("%d %ld\n", *it, it - v.begin()); v.erase(std::remove_if(v.begin(), v.end(), [](int x) { return x % 2; }), v.end()); printf("%zu\n", v.size());
  std::function<int(int)> f = [k = 3](int x) { return x * k; }; printf("%d\n", f(5)); f = [](int x) { return -x; }; printf("%d %d\n", f(5), (bool)f); std::array<int, 4> a{4, 3, 2, 1}; std::sort(a.begin(), a.end()); printf("%d %zu\n", a[0], a.size());
  std::vector<P> ps{{2, 1.5}, {1, 2.5}, {2, 0.5}}; std::sort(ps.begin(), ps.end()); for (auto& p : ps) printf("%d:%g ", p.a, p.b); printf("\n"); std::deque<int> d; d.push_back(1); d.push_front(0); d.push_back(2); for (int x : d) printf("%d", x); printf("\n");
  std::list<int> l{3, 1, 2}; l.sort(); l.push_front(9); for (int x : l) printf("%d", x); printf("\n"); std::vector<int> w; std::transform(v.begin(), v.end(), std::back_inserter(w), [](int x) { return x * x; }); for (int x : w) printf("%d ", x); printf("\n");
  std::stable_sort(w.begin(), w.end(), std::greater<>()); printf("%d %d\n", w[0], std::binary_search(v.begin(), v.end(), 4)); std::vector<std::vector<int>> g(3, std::vector<int>(4, 7)); g[1][2] = 5; int s = 0; for (auto& r : g) for (int x : r) s += x; printf("%d\n", s);
  auto [mn, mx] = std::minmax_element(w.begin(), w.end()); printf("%d %d %d\n", *mn, *mx, std::clamp(15, 0, 10)); std::nth_element(w.begin(), w.begin() + 1, w.end()); do { } while (std::next_permutation(a.begin(), a.end())); printf("%d\n", a[0]); printf("%d %d\n", std::gcd(12, 18), std::lcm(4, 6));
}
