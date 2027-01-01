#include <typeinfo>
#include <any>
#include <cstdio>
#include <string>
template <class T> const std::type_info& u() { struct Loc {}; return typeid(Loc); }
template <class T> std::any v() { struct Loc { int a = sizeof(T); }; return Loc(); }
template <int N> struct S { char c[N]; constexpr S(const char (&s)[N]) { for (int i = 0; i < N; i++) c[i] = s[i]; } };
template <S> struct W {};
int main() { printf("%d %d %d %d\n", u<int>() == u<char>(), v<int>().type() == v<char>().type(), typeid(W<"a">) == typeid(W<"b">), u<int>().before(u<char>()) != u<char>().before(u<int>()));
 try { struct E1 { int x; }; try { throw E1{1}; } catch (std::string&) {} } catch (...) { puts("x"); } }
