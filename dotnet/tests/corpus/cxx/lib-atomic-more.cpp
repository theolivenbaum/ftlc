// volatile atomic_flag, atomic<shared_ptr> from nullptr, <=> of reverse iterators of a deque.
#include <atomic>
#include <memory>
#include <deque>
#include <compare>
#include <cstdio>
struct N { int v; ~N() { printf("~%d\n", v); } };
int main() {
  volatile std::atomic_flag f = ATOMIC_FLAG_INIT;
  printf("%d", f.test_and_set()); printf("%d", f.test(std::memory_order_relaxed)); f.clear(std::memory_order_release); printf("%d", std::atomic_flag_test(&f));
  printf("%d", std::atomic_flag_test_and_set(&f)); std::atomic_flag_clear(&f); printf("%d\n", f.test());
  std::atomic<std::shared_ptr<N>> p = nullptr;
  printf("%d\n", p.load() == nullptr);
  p = std::make_shared<N>(1);
  auto q = p.exchange(std::make_shared<N>(2));
  printf("%d %d\n", q->v, p.load()->v);
  p = nullptr;
  auto want = std::shared_ptr<N>();
  printf("%d\n", p.compare_exchange_strong(want, q));
  std::atomic<std::weak_ptr<N>> w{q}; printf("%d\n", w.load().lock()->v);
  std::deque<int> d(1000, 1);
  auto a = d.rbegin(), b = d.rbegin() + 700;
  printf("%d%d%d\n", (a <=> b) < 0, (b <=> a) > 0, (a + 700 <=> b) == 0);
  std::deque<int>::const_reverse_iterator c = a; printf("%d\n", (c <=> d.crend()) < 0);
}
