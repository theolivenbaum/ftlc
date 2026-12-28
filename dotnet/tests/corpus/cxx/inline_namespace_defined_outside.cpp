// A function of an inline namespace defined as the outer namespace's; the literal 0 is an int before it is a nullptr_t.
#include <cstddef>
#include <iostream>
namespace a
{
inline namespace v1 { int f(); extern int x; struct S { int m(); static int k; }; template <class T> struct U { int m(); }; template <class T> int g(T) { return 3; } void h(int); }
void h(long);
}
int a::f() { return 1; }
int a::x = 2;
int a::S::m() { return 4; }
int a::S::k = 5;
template <class T> int a::U<T>::m() { return 6; }
template <> int a::g<char>(char) { return 7; }
template <> struct a::U<char> { int m() { return 8; } };
void a::h(long) { std::cout << "l\n"; }
void a::v1::h(int) { std::cout << "i\n"; }
struct P { int operator<<(int) { return 1; } int operator<<(std::nullptr_t) { return 2; } int operator<<(const void*) { return 3; } } p;
int main()
{
    a::v1::h(1);
    std::cout << a::f() << a::x << a::g(1) << a::S().m() << a::S::k << a::U<int>().m() << a::g('c') << a::U<char>().m() << '\n';
    std::cout << 0 << 1 << (p << 0) << (p << nullptr) << (p << &p) << '\n';
}
