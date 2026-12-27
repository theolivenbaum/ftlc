// Exceptions of all kinds: function try blocks, nested and system errors, unwinding, terminate.
#include <cstdio>
#include <stdexcept>
#include <exception>
#include <string>
#include <utility>
#include <typeinfo>
#include <system_error>
struct G { const char* n; G(const char* n) : n(n) { printf("+%s ", n); } ~G() { printf("-%s%s ", n, std::uncaught_exceptions() ? "!" : ""); } };
struct Base : std::exception { const char* what() const noexcept override { return "base"; } }; struct V1 : virtual Base { }; struct V2 : virtual Base { }; struct D : V1, V2 { const char* what() const noexcept override { return "d"; } };
int f(int k) try { G g("f"); switch (k) { case 0: throw 1; case 1: throw std::string("s"); case 2: throw D(); case 3: throw std::out_of_range("oor"); case 4: throw "lit"; case 5: std::rethrow_exception(std::make_exception_ptr(2.5)); case 6: throw std::system_error(std::make_error_code(std::errc::no_such_file_or_directory), "open"); } return k; } catch (int i) { printf("int%d ", i); throw; }
struct M { G a{"a"}; G b; M(bool t) try : b(t ? throw 7L : "b") { printf("M "); } catch (long l) { printf("ctor%ld ", l); } ~M() noexcept(false) { } };
struct Nest { static void go(int n) { try { if (n == 0) throw std::runtime_error("deep"); go(n - 1); } catch (...) { std::throw_with_nested(std::logic_error("level" + std::to_string(n))); } } static void show(const std::exception& e, int d = 0) { printf("%d:%s ", d, e.what()); try { std::rethrow_if_nested(e); } catch (const std::exception& x) { show(x, d + 1); } } };
int fin(int x) { struct F { int& r; ~F() { r++; } }; int r = x; { F a{r}; r *= 2; } return r; } int loop() { int n = 0; for (int i = 0; i < 5; i++) { G g("l"); if (i == 1) continue; if (i == 3) break; try { if (i == 2) throw i; n += 10; } catch (int) { n++; continue; } } return n; }
void nt() noexcept { try { throw 1; } catch (...) { printf("nt "); } } template <class T> void tt() { try { throw T(); } catch (const T&) { printf("%s ", typeid(T).name()); } }
int main() { for (int k = 0; k < 8; k++) { try { printf("r%d ", f(k)); } catch (int i) { printf("got%d", i); } catch (const std::string& s) { printf("got %s", s.c_str()); } catch (const Base& b) { printf("got %s", b.what()); } catch (const std::system_error& e) { printf("got %d %s", e.code().value(), e.what()); } catch (std::exception& e) { printf("got %s", e.what()); } catch (const char* s) { printf("got %s", s); } catch (...) { printf("got ..."); } puts(""); }
  { M m(false); } puts(""); try { M m(true); } catch (long l) { printf("L%ld\n", l); } try { Nest::go(2); } catch (std::exception& e) { Nest::show(e); } puts(""); printf("%d %d\n", fin(4), loop()); nt(); tt<int>(); tt<char*>(); tt<D>(); puts(""); std::set_terminate([] { printf("term\n"); fflush(stdout); std::_Exit(0); }); struct Bad { ~Bad() { throw 1; } }; { Bad b; } }
