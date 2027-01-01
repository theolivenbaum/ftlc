// A friend operator of a template's instance that nothing has needed complete before the call.
#include <cstdio>
template<class D> struct Base { template<class T> friend D operator*(const T& k, const Base& b) { D r = static_cast<const D&>(b); r.v *= k; return r; } friend int value(const Base& b) { return static_cast<const D&>(b).v; } };
template<class T> struct Vec : Base<Vec<T>> { T v; };
template<class T> Vec<T>& make(T x) { static Vec<T> r; r.v = x; return r; }
Vec<long>& declared();
int main() {
  Vec<int>& a = make(7);
  printf("%d\n", value(3 * a));
  printf("%d\n", value(2 * declared()));
}
Vec<long>& declared() { return make(21L); }
