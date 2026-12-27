#include <cstdio>
#include <stdexcept>
#include <exception>
struct G { int i; G(int k) : i(k) { printf("G%d ", i); } ~G() { printf("~G%d ", i); } };
struct Err { int code; Err(int c) : code(c) { } Err(const Err& e) : code(e.code) { printf("copy "); } ~Err() { printf("~Err%d ", code); } }; struct Err2 : Err { using Err::Err; };
int thrower(int k) { G g(k); if (k == 1) throw 42; if (k == 2) throw Err(k); if (k == 3) throw Err2(k); if (k == 4) throw "str"; if (k == 5) throw std::runtime_error("rt"); if (k == 6) throw std::out_of_range("oor"); return k; }
void test(int k) { try { G o(100); printf("r%d ", thrower(k)); } catch (int i) { printf("int%d ", i); } catch (const Err2& e) { printf("Err2 %d ", e.code); } catch (Err& e) { printf("Err %d ", e.code); } catch (const char* s) { printf("%s ", s); } catch (const std::exception& e) { printf("ex %s ", e.what()); } printf("\n"); }
struct Mem { G a{1}, b; Mem(bool t) : b(thr(t)) {} static int thr(bool t) { if (t) throw 5; return 2; } }; struct Fin { ~Fin() { printf("fin%d ", std::uncaught_exceptions()); } };
void nest() { try { try { throw 1; } catch (int) { printf("in "); throw; } } catch (int x) { printf("out%d\n", x); } } int ftry() try { throw 3; } catch (int i) { return i * 2; } void ne() noexcept(false) { throw 1.5; }
struct Tmp { Tmp(int i) : i(i) { if (i == 3) throw i; printf("T%d ", i); } ~Tmp() { printf("~T%d ", i); } int i; }; int use(const Tmp& a, const Tmp& b, const Tmp& c) { return a.i + b.i + c.i; }
int main() {
  for (int k = 0; k < 7; k++) test(k); try { Mem m(true); } catch (int i) { printf("mem%d\n", i); } nest(); printf("%d\n", ftry()); try { Fin f; ne(); } catch (...) { printf("dots\n"); } { Fin f; } printf("\n");
  try { Tmp* p = new Tmp[5]{1, 2, 3, 4, 5}; } catch (int i) { printf("arr%d\n", i); } try { use(3, 3, 3); } catch (int i) { printf("args%d\n", i); } for (int i = 0; i < 3; i++) { try { G g(i); if (i == 1) continue; if (i == 2) break; } catch (...) {} printf("it%d ", i); } printf("\n");
  std::exception_ptr p; try { throw std::logic_error("saved"); } catch (...) { p = std::current_exception(); } try { std::rethrow_exception(p); } catch (std::logic_error& e) { printf("%s\n", e.what()); } try { try { throw 1; } catch (int) { throw 2; } } catch (int i) { printf("%d\n", i); } try { throw Err(9); } catch (Err e) { printf("val%d ", e.code); } printf("\n"); static_assert(noexcept(1)); printf("%d %d\n", noexcept(ne()), noexcept(use(1,2,3))); }
