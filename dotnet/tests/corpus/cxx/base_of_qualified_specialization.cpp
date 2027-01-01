#include <string_view>
#include <cstdio>
namespace f { template <class T, class C = char, class E = void> struct formatter { formatter() = delete; }; template <> struct formatter<std::string_view> { int n() { return 3; } }; template <class T, class C> struct formatter<T*, C> { int n() { return 4; } }; }
struct X {}; struct Y {};
template <> struct f::formatter<X> : formatter<std::string_view> { int m() { return n() + 1; } };
template <class C> struct f::formatter<Y*, C> : formatter<X> { int k() { return n() + 2; } formatter* self() { return this; } };
int main() { printf("%d %d\n", f::formatter<X>().m(), f::formatter<Y*>().self()->k()); }
