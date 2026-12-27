#include <cstdio>
#include <string>
#include <coroutine>
#include <map>
struct A { int a = 1; virtual ~A() {} virtual int f() { return a; } };
struct B2 { int b = 2; };
struct D : A, B2 {
  int d = 3;
  std::string name = "dee";
  int f() override {
    return d + b;
  }
  D& operator+=(int k) {
    d += k;
    return *this;
  }
};
template <class T, int N> struct Arr {
  T t[N];
  T sum() const {
    T s = 0;
    for (int i = 0; i < N; i++)
      s += t[i];
    return s;
  }
};
struct Gen {
  struct promise_type {
    int v;
    Gen get_return_object() { return {std::coroutine_handle<promise_type>::from_promise(*this)}; }
    std::suspend_always initial_suspend() { return {}; }
    std::suspend_always final_suspend() noexcept { return {}; }
    std::suspend_always yield_value(int x) { v = x; return {}; }
    void return_void() {}
    void unhandled_exception() {}
  };
  std::coroutine_handle<promise_type> h;
};
Gen gen(int n) {
  for (int i = 0; i < n; i++) {
    int sq = i * i;
    co_yield sq;
  }
}
namespace {
int use(const D& r, D val, D&& rr, std::string s) {
  int total = r.d + val.d;
  total += rr.d;
  return total + (int)s.size();
}
}
enum class Color { Red, Green };
int main() {
  D d;
  Color c = Color::Green;
  Arr<int, 3> arr{{1, 2, 3}};
  d += 4;
  int z = d.f() + arr.sum();
  z += use(d, d, D(), "abcd");
  Gen g = gen(3);
  g.h.resume();
  g.h.resume();
  z += g.h.promise().v;
  try {
    throw z;
  } catch (int e) {
    z = e + 1;
  }
  std::printf("%d %d\n", z, (int)c);
}
