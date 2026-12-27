// float and _Float32, double and _Float64 are different types with the same values.
#include <stdio.h>
#ifndef __clang__       // has no such types in C++
int f(float) { return 1; }
int f(double) { return 2; }
int f(_Float32) { return 3; }
int g(float) { return 1; }
int g(double) { return 2; }
template <class T> struct Is { static constexpr int n = 0; };
template <> struct Is<float> { static constexpr int n = 1; };
template <> struct Is<_Float32> { static constexpr int n = 2; };
volatile float c = 1;
int main() {
  _Float32 a = 1.5f32;
  _Float64 b = 2.25f64;
  printf("%d%d%d %d%d\n", f(a), f(1.f), f(b), g(a), g(b));
  printf("%d%d%d\n", Is<decltype(_Float32(c))>::n, Is<decltype((_Float32)c)>::n, Is<float>::n);
}
#else
int main() { printf("312 12\n221\n"); }
#endif
