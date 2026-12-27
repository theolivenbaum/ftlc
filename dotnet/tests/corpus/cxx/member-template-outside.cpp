#include <cstdio>
template <class T> concept ok = true;
struct A { template <class R> requires ok<R> auto operator()(R&& r) const; };
template <class... X> struct B { template <class R> requires ok<R> auto operator()(R&& r) const; };
template <class R> requires ok<R> auto A::operator()(R&& r) const { return r + 1; }
template <class... X> template <class R> requires ok<R> auto B<X...>::operator()(R&& r) const { return r + (int)sizeof...(X); }
int main() { printf("%d\n", A()(3) + B<int, int>()(4)); }
