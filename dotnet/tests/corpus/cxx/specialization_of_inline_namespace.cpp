#include <cstdio>
namespace f { inline namespace v1 { template <class T, class C = char> struct fm { int v() { return 0; } }; template <> struct fm<int> { int v() { return 1; } }; template <class T> constexpr bool is() { return sizeof(T) > 1; } struct Y { Y() {} operator bool() const { return false; } }; template <class T> struct Z { operator bool() const { return true; } }; } }
template <class T> struct tt {};
namespace f { template <class T> struct fm<tt<T>> : fm<int> { int w() { return v() + 1; } }; template <class T> struct fm<T*>; template <class T> struct fm<T*> { int w() { return 7; } }; }
int main() { printf("%d %d\n", f::fm<tt<int>>().w(), f::fm<int*>().w()); if (bool b = bool(!(f::is<char>()))) printf("%d\n", b); printf("%d %d %d\n", !(f::is<int>()), !(f::Y()), !(f::Z<int>())); 
 }
