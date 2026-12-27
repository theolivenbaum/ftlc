// Throws that nobody or only the library sees, next to ones with handlers; destructors on the way; rethrow.
#include <stdexcept>
#include <vector>
#include <string>
#include <map>
#include <cstdio>
#include <optional>
#include <functional>
struct T { const char* n; ~T() { printf("~%s\n", n); } };
[[gnu::noinline]] int deep(int n) { T t{"deep"}; if (n == 0) throw std::out_of_range("deep"); return deep(n - 1) + 1; }
[[gnu::noinline]] int ptr(int (*f)(int), int x) { T t{"ptr"}; return f(x); }
int quiet(int n) { if (n > 100) throw n; return n; }
struct V { virtual int go(int) { return 1; } virtual ~V() = default; };
struct U : V { int go(int x) override { if (x) throw std::string("virtual"); return 2; } };
[[gnu::noinline]] int call(V& v, int x) { T t{"call"}; return v.go(x); }
int nested() { try { try { throw 1; } catch (int& i) { i = 7; throw; } } catch (int i) { return i; } }
struct Ctor { T a{"member"}; Ctor(bool b) { if (b) throw 2.5; } };
int main() {
  try { deep(2); } catch (const std::exception& e) { printf("%s\n", e.what()); }
  try { ptr(quiet, 101); } catch (int i) { printf("%d\n", i); }
  printf("%d\n", ptr(quiet, 5));
  U u; V v; printf("%d %d\n", call(u, 0), call(v, 1));
  try { call(u, 1); } catch (std::string& s) { puts(s.c_str()); }
  printf("%d\n", nested());
  try { Ctor c(true); } catch (double d) { printf("%g\n", d); }
  try { std::vector<int>(3).at(4); } catch (std::out_of_range&) { puts("at"); }
  try { std::map<int, int>().at(1); } catch (std::logic_error&) { puts("map"); }
  try { (void)std::optional<int>().value(); } catch (...) { puts("optional"); }
  try { std::function<void()>()(); } catch (std::bad_function_call&) { puts("function"); }
  try { (void)std::stoi("x"); } catch (std::invalid_argument&) { puts("stoi"); }
  auto n = []() noexcept { try { throw 3; } catch (int i) { return i; } }; printf("%d\n", n());
}
