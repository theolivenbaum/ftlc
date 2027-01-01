// Classes nested in class templates, and their members, defined outside.
#include <cstdio>
template<class T> struct O {
  struct I;
  struct J { int f(); static int s; J(int); ~J(); struct K { int g(T); }; template<class U> int h(U); operator int() const; J& operator+=(int); int z; };
  int f();
  class M;
  template<class U> struct N;
  template<class U, int I> class P;
  enum E { A = sizeof(T) };
};
template<class T> int O<T>::J::f() { return sizeof(T) + A; }
template<class T> int O<T>::f() { return -1; }
template<class T> int O<T>::J::s = sizeof(T) + 1;
template<class T> O<T>::J::J(int q) : z(q) {}
template<class T> O<T>::J::~J() { printf("~J %d\n", z); }
template<class T> int O<T>::J::K::g(T t) { return t + 1; }
template<class T> template<class U> int O<T>::J::h(U) { return sizeof(U); }
template<class T> O<T>::J::operator int() const { return z * 100; }
template<class T> typename O<T>::J& O<T>::J::operator+=(int n) { z += n; return *this; }
template<class U> struct O<U>::I { int a; U b; int m() const; struct Q; static const int c = 5; };
template<class U> struct O<U>::I::Q { U q[3]; int sum(); };
template<class U> int O<U>::I::Q::sum() { return q[0] + q[1] + q[2]; }
template<class U> int O<U>::I::m() const { return a + b; }
struct Base { int v = 7; };
template<class T> class O<T>::M final : public Base { T t; public: M(T x) : t(x) {} int go(); T tt() const { return t + v; } private: int& never(); };
template<class T> int O<T>::M::go() { return t * 2 + v + A; }
template<class T> template<class U> struct O<T>::N { U u; T t; int w() const { return u + t; } int y() const; static int count; N* next; template<class W> int z(W) const; };
template<class T> template<class U> int O<T>::N<U>::y() const { return u - t; }
template<class T> template<class U> int O<T>::N<U>::count = sizeof(U) * 10 + sizeof(T);
template<class T> template<class U> template<class W> int O<T>::N<U>::z(W) const { return sizeof(T) * 100 + sizeof(U) * 10 + sizeof(W); }
template<class T> template<class U, int K> class O<T>::P { T t[K]; U u; public: int n() const { return sizeof(*this); } };
template<class T> struct O<T*> { class I; int f(); };
template<class T> class O<T*>::I { public: int ptr() { return 99 + sizeof(T); } };
template<class T> int O<T*>::f() { return -2; }
namespace ns { template<class A, class B> struct X { class It; It begin(); struct End {}; }; }
template<class A, class B> class ns::X<A, B>::It { A a = 3; friend struct X<A, B>; public: int operator*() const { return a; } It& operator++(); bool operator!=(End) const { return a != 0; } };
template<class A, class B> typename ns::X<A, B>::It ns::X<A, B>::begin() { It i; i.a += sizeof(B); return i; }
template<class A, class B> typename ns::X<A, B>::It& ns::X<A, B>::It::operator++() { --a; return *this; }
int main() {
  O<int>::J j(5);
  printf("%d %d %d %d\n", j.f(), j.s, j.h('a'), O<int>().f());
  j += 2;
  printf("%d\n", (int)j);
  O<char>::J::K k;
  printf("%d\n", k.g('a'));
  O<int>::I i{3, 4};
  printf("%d %d\n", i.m(), O<int>::I::c);
  O<short>::I::Q q{{1, 2, 3}};
  printf("%d %d\n", (int)sizeof q, q.sum());
  O<int>::M m(4);
  printf("%d %d\n", m.go(), m.tt());
  O<int>::N<short> n{5, 2, nullptr};
  printf("%d %d %d %d\n", n.w(), n.y(), n.count, n.z('a'));
  O<char>::P<char, 7> p;
  printf("%d\n", p.n());
  O<char*>::I pp;
  printf("%d %d\n", pp.ptr(), O<char*>().f());
  ns::X<int, short> x;
  for (auto it = x.begin(); it != ns::X<int, short>::End(); ++it) printf("%d ", *it);
  puts("");
}
