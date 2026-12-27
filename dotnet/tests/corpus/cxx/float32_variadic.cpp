// _Float32 goes through '...' as it is, float as double.
#include <stdarg.h>
#include <stdio.h>
#ifdef __clang__        // has no such type in C++
struct F32 { float f; operator float() const { return f; } };
#define _Float32 F32
#endif
volatile float a = 1, c = -2.5f;
float one(float x, ...) { va_list ap; va_start(ap, x); float r = x + va_arg(ap, _Float32); va_end(ap); return r; }
float two(float x, ...) {
  va_list ap;
  va_start(ap, x);
  double d = va_arg(ap, double);
  float r = va_arg(ap, _Float32);
  va_end(ap);
  return r + d;
}
int main() {
  printf("%g\n", one(a, _Float32(c)));
  printf("%g\n", two(a, 2.0f, _Float32(c)));
}
