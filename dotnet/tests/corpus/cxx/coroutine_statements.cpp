// co_await in every kind of statement and expression; destroying at each suspension; goto and try blocks; members, templates.
#include <coroutine>
#include <cstdio>
#include <exception>
#include <functional>
#include <map>
#include <memory>
#include <optional>
#include <string>
#include <utility>
#include <vector>
struct T { std::string n; T(std::string n) : n(n) { printf("+%s ", n.c_str()); } T(const T& o) : n(o.n + "'") { printf("+%s ", n.c_str()); } ~T() { printf("-%s ", n.c_str()); } };
struct Co {
  struct promise_type {
    int val = 0; const char* st = "run";
    Co get_return_object() { return Co{std::coroutine_handle<promise_type>::from_promise(*this)}; }
    std::suspend_never initial_suspend() { return {}; }
    std::suspend_always final_suspend() noexcept { return {}; }
    struct Tr { int v; bool await_ready() { return v % 3 == 0; } void await_suspend(std::coroutine_handle<>) {} int await_resume() { if (v == 77) throw v; return v; } ~Tr() { printf("~%d ", v); } };
    Tr await_transform(int v) { return Tr{v}; }
    std::suspend_always await_transform(std::suspend_always a) { return a; }
    Tr yield_value(std::pair<int, int> p) { return Tr{p.first * p.second}; }
    Tr yield_value(int p) { return Tr{p}; }
    void return_value(int v) { val = v; }
    void unhandled_exception() { try { throw; } catch (int e) { val = -e; } catch (...) { val = -1; } }
  };
  std::coroutine_handle<promise_type> h;
  int run() { int n = 0; while (!h.done()) { h.resume(); n++; } int v = h.promise().val; h.destroy(); printf("[%d steps %d]\n", n, v); return v; }
  void kill(int n) { while (n-- && !h.done()) h.resume(); printf("| "); h.destroy(); puts("killed"); }
};
Co exprs(int a) {
  int x = co_await 1 + co_await 2 * co_await a;
  if (co_await 4 > 3 && co_await 5 || co_await 6) x++;
  int y = a ? co_await 7 : co_await 8;
  for (int i = co_await 1; i < co_await 4; i += co_await 1) { if (i == 2) continue; x += i; }
  switch (co_await 2) { case 1: x = 0; case 2: { T t("sw"); x += co_await 10; } [[fallthrough]]; default: x += 100; break; }
  do { x++; } while (co_await x % 5);
  while (int z = co_await (x % 4)) { x += z; if (x > 300) break; }
  auto [p, q] = std::pair{co_await 3, co_await 4};
  co_return x * 1000 + y + p * q;
}
Co flow(int k) {
  T a("a");
again:
  try {
    T b("b");
    co_await 1;
    if (k == 3) { k = 0; goto again; }
    try { T c("c"); co_await (k ? 77 : 5); } catch (int e) { printf("int%d ", e); if (k == 2) throw std::string("s"); }
    catch (...) { printf("NEVER "); }
    co_await 2;
  } catch (std::string& s) { printf("str %s ", s.c_str()); }
  catch (...) { printf("NEVER2 "); throw; }
  co_yield {3, 5};
  for (const T& t : std::vector<T>{T("v1"), T("v2")}) { printf("(%s) ", t.n.c_str()); co_await 1; }
  co_return k;
}
Co arr(std::vector<int> v, const std::map<int, std::string>& m, std::unique_ptr<int> u, int (&r)[3], std::string&& s) {
  int buf[100]; for (int i = 0; i < 100; i++) buf[i] = i;
  static int cnt; cnt++;
  double d = 1.5; float f = 2.5f; long double ld = 3.25L; __int128 big = (__int128)1 << 100; char ch = 'x'; bool bo = true; short sh = -3;
  for (int i : v) { co_await i; d *= 2; f += 1; ld += 1; big += i; ch++; bo = !bo; sh--; buf[i]++; }
  int sum = 0; for (int i = 0; i < 100; i++) sum += buf[i];
  for (auto& [k, w] : m) { co_await k; sum += k * w.size(); }
  for (int& e : r) e += co_await 1;
  printf("{%g %g %Lg %d %c %d %d %d %zu} ", d, f, ld, (int)(big >> 100) + (int)big, ch, bo, sh, *u, s.size());
  co_return sum + cnt;
}
Co early(int n) { if (n == 0) co_return 7; if (n == 1) throw 5; if (n == 2) throw "x"; T t("e"); { auto g = std::make_unique<T>("g"); co_await 1; if (n == 3) co_return (T("r"), 8); } co_await 1; co_return 9; }
struct M { int f = 4; Co a() { co_return co_await f; } Co b() const& { co_await 1; co_return f + 1; } template <class U> Co c(U u) { co_return co_await (int)u + f; } static Co d(M m) { co_await 1; m.f++; co_return m.f; }
  Co lam() { auto g = [this, k = 5](int z) -> Co { co_await 1; f += k; co_return f + z; }; int v = g(2).run(); co_return v; } };
Co opt(std::optional<int> o) { if (auto x = o; x && co_await *x) co_return *x; else co_return -1; }
template <class... A> Co var(A... a) { int s = 0; ((s += co_await a), ...); co_return s; }
Co tryfn(int k) try { T t("tf"); co_await 1; if (k) throw 3; co_return 1; } catch (int e) { printf("fc%d ", e); throw e + 1; }
int main() {
  exprs(3).run(); exprs(0).run();
  for (int k = 0; k < 4; k++) { flow(k).run(); }
  for (int k = 0; k < 9; k++) { flow(1).kill(k); flow(3).kill(k); }
  int r[3] = {1, 2, 3}; std::string s = "hello";
  arr({1, 5, 7, 7}, {{4, "ab"}, {5, "cde"}}, std::make_unique<int>(42), r, std::move(s)).kill(1);
  std::map<int, std::string> m{{4, "ab"}, {5, "cde"}};
  arr({1, 5, 7, 7}, m, std::make_unique<int>(42), r, std::move(s)).run(); printf("%d %d %d\n", r[0], r[1], r[2]);
  for (int i = 0; i < 5; i++) early(i).run();
  early(3).kill(0); early(4).kill(1);
  M x; x.a().run(); x.b().run(); x.c(2.5).run(); M::d(x).run(); x.lam().run();
  opt(5).run(); opt({}).run(); opt(0).run(); var(1, 2, 3, 4).run(); var().run();
  tryfn(0).run(); tryfn(1).run(); tryfn(1).kill(0);
  std::function<Co(int)> fn = [&](int q) -> Co { co_await q; co_return q * x.f; }; fn(4).run();
}
