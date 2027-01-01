// abi::__cxa_demangle: names of types as typeid gives them, and of functions.
#include <cxxabi.h>
#include <cstdio>
#include <cstdlib>
#include <string>
#include <map>
#include <vector>
#include <functional>
#include <memory>
#include <typeinfo>
#include <stdexcept>
namespace a { namespace b { struct C { struct D {}; template <class T, int N> struct E {}; enum F { x }; int m(int) const; }; template <class... T> struct P {}; } namespace { struct Anon {}; } }
enum class Z : char { q = 3 };
template <auto V> struct Val {};
union U { int a; };
static void p(const char* m) { int st = 9; char* d = abi::__cxa_demangle(m, nullptr, nullptr, &st); printf("%d %s\n", st, d ? d : m); free(d); }
template <class T> void t() { p(typeid(T).name()); }
template <class T> void u() { struct Loc {}; t<Loc>(); auto l = [](int, char) {}; t<decltype(l)>(); }
int main() {
  t<int>(); t<char>(); t<unsigned long>(); t<a::b::C>(); t<a::b::C::D>(); t<a::b::C::E<int, 5>>(); t<a::b::C::F>(); t<a::b::P<>>(); t<a::b::P<int, a::b::P<char>>>(); t<a::Anon>(); t<Z>(); t<U>();
  t<std::string>(); t<std::vector<int>>(); t<std::map<std::string, std::vector<double>>>(); t<std::runtime_error>(); t<std::shared_ptr<a::b::C>>(); t<std::function<int(const char*, double&)>>();
  t<int*>(); t<const int* const*>(); t<const char&>(); t<void (*)(int, char)>(); t<void(int)>(); t<int (*(*)(char))[3]>(); t<int[3]>(); t<int[2][4]>(); t<int (*)[3]>(); t<int a::b::C::*>(); t<int (a::b::C::*)(int) const>(); t<void (**)()>(); t<void (*)(int, ...)>(); t<void () noexcept>(); t<int (&)(int)>(); t<const volatile int*>(); t<a::b::P<const int&, int&&>>();
  t<Val<3>>(); t<Val<3u>>(); t<Val<-3l>>(); t<Val<true>>(); t<Val<'a'>>(); t<Val<Z::q>>(); t<Val<5ull>>(); t<std::nullptr_t>(); t<char16_t>(); t<char32_t>(); t<wchar_t>(); t<__int128>(); t<long double>(); t<float>(); t<short>(); t<signed char>(); t<bool>(); t<void>();
  t<std::pair<const std::string, int>>();
  for (const char* m : {"_Z1fv", "_Z3foo3bar", "_ZN1A1fEi", "_ZNK1A1fEic", "_ZN1AC1Ev", "_ZN1AD2Ev", "_Z1fIiEvT_", "_Z1fIiET_S0_", "_ZN1AplERKS_", "_ZStlsISt11char_traitsIcEERSt13basic_ostreamIcT_ES5_PKc", "_ZNSt6vectorIiSaIiEE9push_backERKi", "_ZTV1A", "_ZTI1A", "_ZTS1A", "_ZL1x", "_ZN1AcviEv", "_Zli2_xy", "_ZN3fooB3barEv", "_ZNSsC1Ev", "_ZNKSs4sizeEv", "_Z1fPFviE", "_Z1gM1AFivE", "_ZZ1fvE1x", "_ZZ1fvE1x_0", "_ZN12_GLOBAL__N_11fEv", "main", "_Z", "", "zz", "_ZN1A", "_Z1fIJicEEvDpT_", "_Z1fv.cold", "_ZN1AnwEm", "_Z1fz", "_ZNKR1A1fEv", "_Z1fILi3EEvv", "_Z1fIiEDaT_"}) p(m);
  char* big = (char*)malloc(100); size_t n = 100; int st; printf("%d %s %zu\n", 0, abi::__cxa_demangle("_Z1fi", big, &n, &st), n); printf("%d\n", (abi::__cxa_demangle(nullptr, 0, 0, &st), st));
}
