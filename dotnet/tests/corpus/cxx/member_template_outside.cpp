#include <cstdio>
#include <type_traits>
// Constructor and conversion templates of a class that is no template, defined outside of it.
namespace n {
template <bool B, class T> using enable_if_t = typename std::enable_if<B, T>::type;
struct A {
  int v; const char* how = "";
  using Num = int;
  template <class T, n::enable_if_t<sizeof(T) != 1, int> = 0> explicit A(const T& t, int add = 1);
  template <class T> requires(sizeof(T) == 1) A(T* p);
  template <class T, class... R> A(const char*, T, R...);
  template <class T> operator T() const;
  template <class T> operator T*() const;
  template <class T, n::enable_if_t<sizeof(T) != 1, int> = 0> int f(T) const;
  template <class T, n::enable_if_t<sizeof(T) == 1, int> = 0> int f(T) const;
  A(const A&) = default;
};
}
template <class T, n::enable_if_t<sizeof(T) != 1, int>> n::A::A(const T& t, int add) : v((int)t + add), how("value") {}
template <class U> requires(sizeof(U) == 1) n::A::A(U* p) : v(*p), how("bytes") {}
template <class T, class... R> n::A::A(const char*, T, R...) : A(2.0, (int)sizeof...(R)) { how = "pack"; }
template <class T> n::A::operator T() const { return (T)(Num)(v * 2); }
template <class T> n::A::operator T*() const { return nullptr; }
namespace n {
template <class T, enable_if_t<sizeof(T) != 1, int>> int A::f(T) const { return 10; }
template <class T, enable_if_t<sizeof(T) == 1, int>> int A::f(T) const { return 20; }
}
int main() {
  char c = 7;
  n::A a(2.5), b(2, 5), d(&c), e("", 2.0f, 'c', "d");
  long l = a; double x = b; int* p = d;
  printf("%d %s %d %s %d %s %d %s %ld %g %d %d %d\n", a.v, a.how, b.v, b.how, d.v, d.how, e.v, e.how, l, x, p == nullptr, a.f(1), a.f('c'));
}
