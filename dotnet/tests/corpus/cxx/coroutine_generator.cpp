// A coroutine's locals and parameters: copied, dropped at the end, when destroyed early and by an exception; lambdas.
#include <coroutine>
#include <cstdio>
#include <utility>
struct Noisy { int v; Noisy(int v):v(v){printf("make %d\n",v);} Noisy(Noisy&&o):v(o.v){o.v=-1;printf("move %d\n",v);} ~Noisy(){printf("drop %d\n",v);} };
struct Gen {
  struct promise_type {
    int cur;
    Gen get_return_object() { return Gen{std::coroutine_handle<promise_type>::from_promise(*this)}; }
    std::suspend_always initial_suspend() { return {}; }
    std::suspend_always final_suspend() noexcept { return {}; }
    std::suspend_always yield_value(int v) { cur = v; return {}; }
    void return_void() {}
    void unhandled_exception() { throw; }
  };
  std::coroutine_handle<promise_type> h;
  Gen(std::coroutine_handle<promise_type> h) : h(h) {}
  Gen(Gen&& o) : h(std::exchange(o.h, nullptr)) {}
  ~Gen() { if (h) h.destroy(); }
  bool next() { h.resume(); return !h.done(); }
};
Gen count(int n, Noisy a) {
  Noisy b(100);
  for (int i = 0; i < n; i++) { Noisy c(i); co_yield i * a.v; }
  puts("end");
}
Gen thrower() { co_yield 1; throw 42; }
int main() {
  { auto g = count(3, Noisy(5)); while (g.next()) printf("got %d\n", g.h.promise().cur); }
  { auto g = count(3, Noisy(6)); g.next(); g.next(); printf("got %d\n", g.h.promise().cur); }
  { auto g = thrower(); g.next(); try { g.next(); } catch (int e) { printf("caught %d done %d\n", e, g.h.done()); } }
  int base = 3;
  auto l = [base, &g = base](int k) -> Gen { co_yield base + k; g++; co_yield base + g; };
  auto g = l(4); g.next(); printf("%d\n", g.h.promise().cur); g.next(); printf("%d\n", g.h.promise().cur);
}
