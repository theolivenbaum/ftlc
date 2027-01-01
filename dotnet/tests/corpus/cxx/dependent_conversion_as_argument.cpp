// Conversions of dependent values as template arguments: bool(X::template Y<D>::V) is no function type.
#include <cstdio>
template<bool B, class T> struct en { typedef T type; };
template<class T> struct en<false, T> {};
template<bool B, class T> struct ic { enum { v = B }; };
template<class T> struct tr { template<class D> struct match { enum { V = sizeof(D) == sizeof(T) }; static const bool W = V; }; };
template<class T> struct R {
  typedef tr<T> Tr;
  template<class D> R(const D&, typename en<bool(Tr::template match<D>::V), D>::type* = 0) : k(1) {}
  template<class D> R(const D&, typename en<!bool(Tr::template match<D>::W), D>::type* = 0) : k(2) {}
  int k;
};
template<class T> struct Z {
  enum { a = ic<bool(sizeof(T) > 2), T>::v, b = ic<bool(int(T::k) & 1), T>::v };
  template<class D> static int g(D*, typename en<bool(D::k), int>::type* = 0) { return 1; }
  template<class D> static int g(D*, typename en<T::k == T::k + bool(D::k), int>::type* = 0) { return 2; }
  template<class D> static int w(typename en<bool(typename D::type(3)), D>::type*) { return 4; }
  template<class D> static int f(typename en<true, bool(D)>::type* p) { return p(D()); }
};
struct K1 { enum { k = 1 }; typedef int type; };
struct K0 { enum { k = 0 }; int x; };
template<class T, T V> struct C { static const T value = V; };
template<class T, class U> struct Conv : C<T, T(U::k)> {};
static bool isz(int x) { return x == 0; }
int main() {
  int i = 0; short s = 0; K1 k1; K0 k0;
  printf("%d %d\n", R<int>(i).k, R<int>(s).k);
  printf("%d %d %d %d\n", Z<K1>::a, Z<K1>::b, Z<K0>::a, Z<K0>::b);
  printf("%d %d %d %d\n", Z<K1>::g(&k1), Z<K1>::g(&k0), Z<K1>::w<K1>(&k1), Z<K1>::f<int>(isz));
  printf("%d\n", Conv<long, K1>::value == 1);
}
