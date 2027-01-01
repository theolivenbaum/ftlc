#include <cstdio>
template <class T, class S = void> struct D { static int f() { return 1; } };
template <class T, class> struct E { static int f() { return 2; } };
template <class T, class = void> struct G { static int f() { return 4; } };
template <template <class T, class S = void> class Ser> struct B { template <class U> static int get() { return Ser<U>::f(); } static int h() { return Ser<int>::f(); } };
int main() { printf("%d %d %d %d\n", B<D>::get<int>(), B<E>::get<int>(), B<E>::h(), B<G>::h()); }
