// A static member function named through an object is a function like any other.
#include <algorithm>
#include <cstdio>
template <class T> struct A { T v[3]; class I; static bool less(const T& a, const T& b); template <class U> static U id(U u) { return u; } T* begin() { return v; } T* end() { return v + 3; } };
template <class T> bool A<T>::less(const T& a, const T& b) { return a < b; }
int g(bool (*p)(const int&, const int&)) { return p(1, 2); }
int h(int (*p)(int)) { return p(7); }
int main() { A<int> a{{3, 1, 2}}; std::sort(a.begin(), a.end(), a.less); printf("%d %d %d %d %d\n", a.v[0], a.v[1], a.v[2], g(a.less), h(a.id)); }
