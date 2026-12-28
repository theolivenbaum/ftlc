// Coroutines: symmetric transfer, tasks, exceptions, allocation, parameters, the lifetimes of temporaries.
#include <coroutine>
#include <cstdio>
#include <cstdlib>
#include <exception>
#include <new>
#include <stdexcept>
#include <string>
#include <utility>
#include <variant>
#include <vector>
struct T { const char* n; T(const char* n) : n(n) { printf("+%s ", n); } T(const T& o) : n(o.n) { printf("c%s ", n); } T(T&& o) : n(o.n) { printf("m%s ", n); } ~T() { printf("-%s ", n); } };
template <class V> struct task {
  struct promise_type {
    std::variant<std::monostate, V, std::exception_ptr> r;
    std::coroutine_handle<> up;
    task get_return_object() { return task{std::coroutine_handle<promise_type>::from_promise(*this)}; }
    std::suspend_always initial_suspend() noexcept { return {}; }
    struct fin { bool await_ready() noexcept { return false; } std::coroutine_handle<> await_suspend(std::coroutine_handle<promise_type> h) noexcept { return h.promise().up ? h.promise().up : std::noop_coroutine(); } void await_resume() noexcept {} };
    fin final_suspend() noexcept { return {}; }
    template <class U> void return_value(U&& u) { r.template emplace<1>(std::forward<U>(u)); }
    void unhandled_exception() { r.template emplace<2>(std::current_exception()); }
  };
  std::coroutine_handle<promise_type> h;
  explicit task(std::coroutine_handle<promise_type> h) : h(h) {}
  task(task&& o) : h(std::exchange(o.h, {})) {}
  ~task() { if (h) h.destroy(); }
  auto operator co_await() && { struct aw { std::coroutine_handle<promise_type> h; bool await_ready() { return false; } auto await_suspend(std::coroutine_handle<> u) { h.promise().up = u; return h; } V await_resume() { auto& r = h.promise().r; if (r.index() == 2) std::rethrow_exception(std::get<2>(r)); return std::move(std::get<1>(r)); } }; return aw{h}; }
  V run() { h.resume(); auto& r = h.promise().r; if (r.index() == 2) std::rethrow_exception(std::get<2>(r)); return std::move(std::get<1>(r)); }
};
task<int> leaf(int i) { if (i == 13) throw std::runtime_error("thirteen"); co_return i * 2; }
task<long> deep(int n) { long s = 0; for (int i = 0; i < n; i++) if (i != 13) s += co_await leaf(i); co_return s; }
task<std::string> text(std::string a, const std::string& b) {
  std::string r = a + b;
  try { r += std::to_string(co_await leaf(13)); } catch (std::exception& e) { r += e.what(); }
  r += std::to_string(co_await leaf(4) + co_await leaf(5) * co_await leaf(6));
  co_return r;
}
task<int> order(T a) {
  T c("c");
  { T d("d"); int k = (T("tmp"), co_await leaf(1)); printf("<%d> ", k); }
  co_return (T("ret"), 5);
}
struct Alloc {
  struct promise_type {
    static void* operator new(size_t n, int a, const char* s) { return malloc(n); }
    static void operator delete(void* p) { free(p); }
    promise_type(int a, const char* s) { printf("promise %d %s\n", a, s); }
    ~promise_type() { puts("~promise"); }
    Alloc get_return_object() { puts("gro"); return {}; }
    std::suspend_never initial_suspend() { puts("initial"); return {}; }
    std::suspend_never final_suspend() noexcept { puts("final"); return {}; }
    void return_void() { puts("return_void"); }
    void unhandled_exception() { puts("unhandled"); }
  };
};
Alloc al(int a, const char* s) { T t("t"); puts(s); if (a) co_return; throw 1; }
struct Sleeper { std::vector<std::coroutine_handle<>>& q; bool await_ready() { return false; } bool await_suspend(std::coroutine_handle<> h) { if (q.size() == 2) return false; q.push_back(h); return true; } int await_resume() { return (int)q.size(); } };
struct Fire { struct promise_type { Fire get_return_object() { return {}; } std::suspend_never initial_suspend() { return {}; } std::suspend_never final_suspend() noexcept { return {}; } void return_void() {} void unhandled_exception() { std::terminate(); } }; };
Fire worker(std::vector<std::coroutine_handle<>>& q, int id) { T t("w"); for (int i = 0; i < 3; i++) { int k = co_await Sleeper{q}; printf("w%d.%d:%d ", id, i, k); } }
struct Obj { int v = 3; task<int> get(int k) const { co_return v + k + co_await leaf(k); } struct Bad { bool await_ready() { return false; } void await_suspend(std::coroutine_handle<>) { throw 7; } void await_resume() {} }; task<int> thr() { T t("q"); try { co_await Bad{}; } catch (int e) { v = e; } co_return v; } };
int main() {
  printf("%ld\n", deep(2000).run());
  puts(text("x", "y").run().c_str());
  printf("%d\n", order(T("a")).run());
  { auto t = order(T("a")); puts("|"); }
  puts("");
  al(1, "one"); al(0, "zero");
  std::vector<std::coroutine_handle<>> q;
  worker(q, 1); worker(q, 2); worker(q, 3);
  puts("");
  while (!q.empty()) { auto h = q.back(); q.pop_back(); h.resume(); if (q.size() > 3) break; }
  puts("");
  Obj o; printf("%d\n", o.get(5).run()); printf("%d\n", o.thr().run());
    try { leaf(13).run(); } catch (std::exception& e) { puts(e.what()); }
  auto rec = [](auto self, int n) -> task<int> { if (n < 2) co_return n; co_return co_await self(self, n - 1) + co_await self(self, n - 2); };
  printf("%d\n", rec(rec, 15).run());
  for (auto h : q) h.destroy();
}
