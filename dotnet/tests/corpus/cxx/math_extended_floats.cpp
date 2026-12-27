// Functions of two numbers for the types of <stdfloat>: std::pow(1.5f32, 2.25f32) called itself for ever. Clang 18 has no such types.
#include <cmath>
#include <cstdio>
#ifdef __STDCPP_FLOAT32_T__
#include <stdfloat>
using f32 = std::float32_t; using f64 = std::float64_t; using f16 = std::float16_t;
#else
using f32 = float; using f64 = double; using f16 = float;
#endif
template <class T, class U> bool same(T, U) { return __is_same(T, U); }
#define F(f, a, b) std::printf(#f " %d %.2f\n", (int)same(std::f(a, b), a + b), (double)std::f(a, b));
#define G(a, b) F(pow, a, b) F(atan2, a, b) F(fmod, a, b) F(hypot, a, b) F(copysign, a, b) F(fdim, a, b) F(remainder, a, b) F(fmax, a, b) F(fmin, a, b)
int main() {
  G(f32(1.5), f32(2.25)) G(f64(1.5), f64(2.25)) F(pow, f16(1.5), f16(2.25)) F(fmod, f16(1.5), f16(2.25)) G(f32(1.5), f64(2.25)) G(1.5f, 2.25) G(1.5L, 2.25f)
  std::printf("%.8f\n", (double)std::nextafter(f32(1.5), f32(2)));
}
