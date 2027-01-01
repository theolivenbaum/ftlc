// Constructor and conversion templates of a class that is no template, defined outside.
#include <cstdio>
struct A { int v; template<class T> A(T t); template<class T> A(T* t, int); template<class T> operator T*(); template<class T> operator T(); template<class T> A& operator=(T t); };
template<class T> A::A(T t) : v(t) {}
template<class T> A::A(T* t, int n) : v(*t + n) {}
template<class T> A::operator T*() { static T x; x = v * 2; return &x; }
template<class T> A::operator T() { return v; }
template<class T> A& A::operator=(T t) { v = t * 3; return *this; }
int main() { A a(3); int i = 5; A b(&i, 6); int* p = a; int q = a; b = 4L; printf("%d %d %d %d\n", a.v, b.v, *p, q); }
