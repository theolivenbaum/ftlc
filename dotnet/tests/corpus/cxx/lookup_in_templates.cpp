// Functions declared after a template are found in it by their arguments only; members that 'using' brings;
// declarations that look like something else; partial ordering and conversions of templates.
#include <cstdio>
#include <tuple>
#include <type_traits>
int g(double) { return 0; }
template <class T> struct Two { int f() { return g(2); } };
inline int g(int) { return 1; }
namespace N { template <class T> T foo(T) { return T(); } template <class T> T bar(T t) { return foo(t); } }
struct S { S(int i = 0) : i(i) {} int i; };
namespace N { S foo(S) { return S(1); } }
struct F { template <class T> int bar() { return 1; } template <int I> int bar() { return 2; } };
struct G : F { using F::bar; template <int I> int bar() { return 3; } };
struct Val { int v; Val(int v) : v(v) {} };
struct Has { static Val v; static const int k; };
Val Has::v(42);
const int Has::k(6);
int variadic(const char* f ...) { return sizeof(f); }
static auto [ta, tb] = std::tuple<int, char>(3, 'b');
template <int N, bool B = (N >= 2)> struct Ge { static constexpr bool value = B; };
template <class T> concept Small = sizeof(T) <= 4;
template <class T> struct Mem { template <class U> requires Small<U> int m(U); template <class U> int m(U); };
template <class T> template <class U> requires Small<U> int Mem<T>::m(U) { return 1; }
template <class T> template <class U> int Mem<T>::m(U) { return 2; }
struct Priv { int a; private: int b; };
struct Std : Priv {};
struct Assign { virtual Assign& operator=(const Assign&) { puts("Assign"); return *this; } };
struct Assign2 : Assign { int z = 1; };
struct VB { int q; }; struct VD : virtual VB { int r; };
struct Fn { Fn(int) {} Fn operator()(int) const { puts("call"); return *this; } Fn operator()(int, int) const { puts("call2"); return *this; } };
int main() {
  printf("%d %d\n", Two<int>().f(), N::bar(S()).i);
  G b; F f;
  printf("%d %d %d %d\n", f.bar<1>(), f.bar<int>(), b.bar<1>(), 1);
  printf("%d %d %d %d%c\n", Has::v.v, Has::k, variadic("x", 1, 2), ta, tb);
  printf("%d %d\n", Ge<1>::value, Ge<3>::value);
  printf("%d %d\n", Mem<int>().m('c'), Mem<int>().m(1.0));
  printf("%d %d %d\n", std::is_standard_layout_v<Std>, std::is_standard_layout_v<S>, std::is_standard_layout_v<Assign>);
  Assign2 x, y; Assign& r = x; r = y;
  VD d = VD(); printf("%d %d\n", d.q, d.r);
  int i = 0;
  Fn(i)(1)(2, 3);
}
