// Protected members reached by a friend of a derived class, which names them in that class.
#include <cstdio>
class A { protected: static int f(int k) { return k; } int v = 5; int m() { return 7; } static int s; };
int A::s = 9;
class T { class D : public A { friend class T; }; public: int k() const { D d; return D::f(1) + d.v * 10 + d.m() * 100 + D::s * 1000; } };
class E : public A { friend int g(E&); };
int g(E& e) { return e.v + E::f(2) + e.f(3); }
int main() { E e; printf("%d %d\n", T().k(), g(e)); }
