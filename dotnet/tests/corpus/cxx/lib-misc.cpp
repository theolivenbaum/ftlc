#include <algorithm>
#include <chrono>
#include <thread>
#include <mutex>
#include <atomic>
#include <future>
#include <random>
#include <bitset>
#include <queue>
#include <stack>
#include <numeric>
#include <span>
#include <ranges>
#include <cstdio>
#include <cmath>
#include <condition_variable>
#include <string>
#include <vector>
int main() {
  using namespace std::chrono_literals; auto t0 = std::chrono::steady_clock::now(); std::this_thread::sleep_for(1ms); auto dt = std::chrono::steady_clock::now() - t0; printf("%d\n", dt >= 1ms); std::atomic<int> n{0}; std::mutex m; int k = 0; { std::vector<std::thread> ts; for (int i = 0; i < 4; i++) ts.emplace_back([&] { for (int j = 0; j < 1000; j++) { n++; std::lock_guard g(m); k++; } }); for (auto& t : ts) t.join(); } printf("%d %d\n", n.load(), k);
  auto fu = std::async(std::launch::async, [] { return 42; }); printf("%d\n", fu.get()); std::mt19937 g(1); printf("%u\n", (unsigned)g()); std::uniform_int_distribution<int> di(1, 6); int r = di(g); printf("%d\n", r >= 1 && r <= 6); std::bitset<8> b("1010"); printf("%zu %s\n", b.count(), b.to_string().c_str());
  std::priority_queue<int> q; for (int x : {3, 1, 4}) q.push(x); printf("%d\n", q.top()); std::stack<int> s; s.push(1); s.push(2); printf("%d\n", s.top()); std::vector<int> v{1, 2, 3, 4, 5, 6}; for (int x : v | std::views::filter([](int x) { return x % 2 == 0; }) | std::views::transform([](int x) { return x * x; })) printf("%d ", x); printf("\n");
  std::span<int> sp(v); printf("%d\n", sp.subspan(2)[0]); std::ranges::sort(v, std::greater{}); printf("%d\n", v[0]); for (auto [i, x] : std::views::enumerate(v)) if (i < 2) printf("%d:%d ", (int)i, x); for (int i : std::views::iota(1, 4)) printf("%d ", i); printf("\n"); printf("%g %g\n", std::sqrt(2.0), std::pow(2, 10));
}
