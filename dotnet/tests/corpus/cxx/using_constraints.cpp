// Members brought by using next to ones that differ only in constraints; more constrained functions; concepts on classes in progress.
#include <concepts>
#include <cstdio>
#include <typeinfo>
#include <type_traits>
struct B { template <class T> int f(T) { return 1; } template <class T> requires std::integral<T> int g(T) { return 2; } };
struct D : B { using B::f; using B::g; template <class T> requires std::floating_point<T> int f(T) { return 3; } template <class T> requires std::floating_point<T> int g(T) { return 4; } };
struct Late : B { template <class T> int f(T) { return 7; } using B::f; template <std::integral T> int g(T) { return 8; } using B::g; };
template <class T> concept Sized = requires { sizeof(T); };
template <class T> concept HasX = requires(T t) { t.x; };
template <class T> int pick(T) { return 0; }
template <class T> requires std::integral<T> int pick(T) { return 1; }
template <class T> requires (std::integral<T> && std::signed_integral<T>) int pick(T) { return 2; }
template <class T> int which(T) requires HasX<T> { return 5; }
template <class T> int which(T) requires (HasX<T> && sizeof(T) == 4) { return 6; }
struct X4 { int x; }; struct X8 { int x, y; };
template <class T> struct Wrap { int size() const { return 0; } int size() const requires Sized<T> { return sizeof(T); } };
struct S { void a() volatile; void b() &; void c() const &&; void d(); };
int main() {
  printf("%d\n", Late().f(1));
  D d; printf("%d %d %d %d\n", d.f(1), d.f(1.5), d.g(1), d.g(1.5));
  printf("%d %d %d\n", pick(1.5), pick(1u), pick(1));
  printf("%d %d %d\n", which(X4{}), which(X8{}), Wrap<int>().size());
  printf("%s\n%s\n%s\n%s\n", typeid(&S::a).name(), typeid(&S::b).name(), typeid(&S::c).name(), typeid(&S::d).name());
  static_assert(!std::is_same_v<decltype(&S::a), decltype(&S::d)>);
}
