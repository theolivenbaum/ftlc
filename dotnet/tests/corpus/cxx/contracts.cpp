// ftlc: c++26 observe
// Contract assertions, observed: when each is checked, and what the handler is told. Without them the checks are written out.
#ifdef __cpp_contracts
#include <contracts>
#include <cstdio>
#include <stdexcept>
#include <string>
void handle_contract_violation(const std::contracts::contract_violation& v) {
  printf("%s: %d%s\n", v.comment(), (int)v.kind(), v.mode() == std::contracts::detection_mode::evaluation_exception ? " threw" : "");
}
#define PRE(...) pre(__VA_ARGS__)
#define POST(...) post(__VA_ARGS__)
#define RET(e) return e
#define BEGIN(...)
#define END(...)
#define CHECK(...) contract_assert(__VA_ARGS__)
#else
#include <cstdio>
#include <stdexcept>
#include <string>
#define PRE(...)
#define POST(...)
#define SHOW(kind, ...) { bool ok; const char* how = ""; try { ok = (__VA_ARGS__); } catch (...) { ok = false; how = " threw"; } if (!ok) printf("%s: %d%s\n", #__VA_ARGS__, kind, how); }
#define CHECK(...) SHOW(3, __VA_ARGS__)
#define BEGIN(...) SHOW(1, __VA_ARGS__)
#define END(...) SHOW(2, __VA_ARGS__)
#endif
struct T {
  int v;
  T(int v) : v(v) {}
  ~T() { printf("~T%d\n", v); }
};
int quot(const int a, const int b) PRE(b != 0 && a >= 0) POST(r: r * b == a) {
  BEGIN(b != 0 && a >= 0)
  int r = b ? a / b : 7;
  END(r * b == a)
  return r;
}
int early(const int n) POST(r: r > n) {
#ifdef __cpp_contracts
  T a(1);
  if (n == 1) return 1;
  for (int i = 0;; i++) {
    T b(2);
    if (i == n) return i + 1;
  }
#else
  int r;
  {
    T a(1);
    if (n == 1) r = 1;
    else for (int i = 0;; i++) { T b(2); if (i == n) { r = i + 1; break; } }
  }
  END(r > n)
  return r;
#endif
}
bool fails(int n) { if (n == 2) throw std::runtime_error("two"); return n != 3; }
void may(int n) PRE(fails(n)) { BEGIN(fails(n)) printf("may %d\n", n); }
std::string text(const std::string& s) POST(r: r.size() == s.size() + 1) {
#ifdef __cpp_contracts
  std::string t = s;
  if (s == "x") return t + "yz";
  t += '!';
  return t;
#else
  std::string r = s == "x" ? s + "yz" : s + '!';
  END(r.size() == s.size() + 1)
  return r;
#endif
}
struct S {
  int n;
  S(int k) PRE(k > 0) : n(show(k)) { }
  static int show(int k) { printf("init %d\n", k); return k; }
  template <class U> U get(U u) const PRE(u < U(n)) { BEGIN(u < U(n)) return u + n; }
  void set(int v) POST(n < 9) { n = v; END(n < 9) }
};
template <class... A> int sum(A... a) PRE(((a > 0) && ...)) { BEGIN(((a > 0) && ...)) return (0 + ... + a); }
int thrown(int n) POST(r: r == 1) {
  if (n == 5) throw n;
  int r = n;
  END(r == 1)
  return r;
}
constexpr int twice(int a) PRE(a > 1) { if (!__builtin_is_constant_evaluated()) { BEGIN(a > 1) } return a * 2; }
static_assert(twice(4) == 8);
int main() {
  printf("%d\n", quot(6, 3));
  printf("%d\n", quot(7, 2));
  printf("%d\n", quot(1, 0));
  printf("%d\n", early(0));
  printf("%d\n", early(1));
  printf("%d\n", early(2));
  for (int i = 1; i < 4; i++) may(i);
  puts(text("abc").c_str());
  puts(text("x").c_str());
  S s(4);
  printf("%d\n", s.get(3));
  printf("%g\n", s.get(5.5));
  s.set(8);
  s.set(9);
  printf("%d %d %d\n", sum(), sum(1, 2), sum(1, -2, 3));
  try { thrown(5); } catch (int e) { printf("caught %d\n", e); }
  thrown(1);
  thrown(4);
  int k = 3;
  auto l = [k](int z) { CHECK(z > k); return z; };
  l(4);
  l(2);
  printf("%d\n", twice(k - 2));
}
