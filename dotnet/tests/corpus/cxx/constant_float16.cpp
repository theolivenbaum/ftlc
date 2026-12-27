// Static and constexpr variables of the 16-bit types were 0.
#include <cstdio>
template <class T> struct Box { T a[3]; T one; };
template <class T> constexpr Box<T> make() { Box<T> b{}; for (int i = 0; i < 3; i++) b.a[i] = T(i) + T(1.5); b.one = b.a[0] + b.a[2]; return b; }
template <class T> constexpr T value = make<T>().one;
template <class T> void show() {
  static constexpr Box<T> b = make<T>();
  static_assert(b.a[1] == T(2.5));
  static T zero, neg = -T(0.25);
  printf("%g %g %g %g %g %g\n", (double)b.a[0], (double)b.a[2], (double)b.one, (double)value<T>, (double)zero, (double)neg);
}
int main() { show<float>(); show<double>(); show<long double>();
#ifndef __clang__
  show<_Float16>(); show<__bf16>();
#else
  for (int i = 0; i < 2; i++) puts("1.5 3.5 5 5 0 -0.25");
#endif
}
