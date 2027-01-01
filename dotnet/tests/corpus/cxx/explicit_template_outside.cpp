// 'explicit' of a member template that is defined outside of its class.
#include <cstdio>
template<bool B> struct If {};
struct V { int v; template<class T> explicit operator T(); template<class T> explicit V(T t, long); template<class T, bool E> explicit(E) V(If<E>, T t); V() = default; V(const V&) = default; };
template<class T> V::operator T() { return T(v); }
template<class T> V::V(T t, long) : v(t) {}
template<class U, bool X> V::V(If<X>, U t) : v(t) {}
struct R { V v; int e; R(V&& x) : v(x), e(0) {} R(int x) : e(x) {} R(R&&) = default; };
R f() { V v(3, 4L); return static_cast<V&&>(v); }
template<class T> concept Two = requires { T{If<true>(), 1}; [](T) {}({If<true>(), 1}); };
V g(V v) { return v; }
int main() {
  R r = f();
  printf("%d %d\n", r.v.v, r.e);
  printf("%d %d\n", g({If<false>(), 5}).v, V{If<true>(), 6}.v);
}
