// Classes that a class template only declares, defined outside of it.
#include <cstdio>
struct B { int b = 3; };
template <class T, int N> class A { public: struct I; class J; template <class U> struct K; I* p; A(); int f() const; int g(); template <class U> int k(U u); typedef T value; private: static const int S = N; };
template <class X, int M> struct A<X, M>::I final : B { X v; int w = M + S; value z; static int count; int m() const; };
template <class T, int N> class A<T, N>::J { int v; friend class A; public: J(int i) : v(i) {} };
template <class T, int N> template <class U> struct A<T, N>::K { U u; T t; int s() { return sizeof(U) * 10 + sizeof(T) + N; } };
template <class T, int N> int A<T, N>::I::m() const { return w + b; }
template <class T, int N> int A<T, N>::I::count = N;
template <class T, int N> A<T, N>::A() : p(new I) { p->v = T(5); }
template <class T, int N> int A<T, N>::f() const { return p->m() + int(p->v) + p->count; }
template <class T, int N> int A<T, N>::g() { return J(9).v; }
template <class T, int N> template <class U> int A<T, N>::k(U u) { K<U> k{u, 1}; return k.s(); }
template <class T> struct A<T*, 1> { struct I; }; template <class T> struct A<T*, 1>::I { T t; };
int main() { A<short, 7> a; printf("%d %d %d\n", a.f(), a.g(), a.k(1.0)); A<char, 1>::I i{}; printf("%d %d\n", i.w, (int)sizeof(A<char*, 1>::I)); }
