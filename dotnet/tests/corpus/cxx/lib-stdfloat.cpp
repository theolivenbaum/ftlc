// The types of <stdfloat> in the library: each function gives the type back, and nothing calls itself forever.
#ifdef __clang__        // has no such types in C++
#include <cstdio>
int main() { puts("ok"); }
#else
#include <atomic>
#include <charconv>
#include <cmath>
#include <cstdio>
#include <format>
#include <limits>
#include <numbers>
#include <sstream>
#include <stdfloat>
#include <type_traits>
int bad;
#define CHECK(X) do if (!(X)) bad++, printf("%d: %s\n", __LINE__, #X); while (0)
template <class T, class P> void check(int digits) {
  volatile T va = T(1.5), vb = T(2.25);
  T a = va, b = vb;
  P pa = P(a), pb = P(b);
  static_assert(!std::is_same_v<T, P> && std::is_floating_point_v<T> && std::is_arithmetic_v<T>);
  CHECK(std::numeric_limits<T>::digits == digits && std::numeric_limits<T>::is_iec559 && std::numeric_limits<T>::infinity() > std::numeric_limits<T>::max());
#define ONE(N) static_assert(std::is_same_v<decltype(std::N(a)), T>); CHECK(std::N(a) == T(std::N(pa)));
#define TWO(N) static_assert(std::is_same_v<decltype(std::N(a, b)), T>); CHECK(std::N(a, b) == T(std::N(pa, pb)));
  ONE(sqrt) ONE(fabs) ONE(abs) ONE(sin) ONE(cos) ONE(exp) ONE(log) ONE(cbrt) ONE(floor) ONE(round) ONE(erf) ONE(tgamma) ONE(logb)
  TWO(pow) TWO(atan2) TWO(fmod) TWO(hypot) TWO(copysign) TWO(fdim) TWO(remainder) TWO(fmin) TWO(fmax)
  int e = 0;
  CHECK(std::frexp(b, &e) == T(0.5625) && e == 2 && std::ldexp(a, 2) == T(6) && std::ilogb(b) == 1 && std::lround(b) == 2);
  T whole;
  CHECK(std::modf(b, &whole) == T(0.25) && whole == T(2));
  CHECK(std::lerp(a, b, T(0.5)) == T(1.875) && std::fma(a, b, a) == T(4.875) && !std::isnan(a) && std::signbit(-a));
  CHECK(std::numbers::pi_v<T> == T(3.14159265358979323846L));
  std::ostringstream out;
  out << a << ' ' << std::format("{} {:.3f}", b, a);
  CHECK(out.str() == "1.5 2.25 1.500");
  char text[32];
  T back{};
  CHECK(std::from_chars(text, std::to_chars(text, text + 32, b).ptr, back).ec == std::errc() && back == b);
  std::atomic<T> at{a};
  at.store(b);
  CHECK(at.load() == b);
}
// More digits than long double has: the same value up to those.
void quad() {
  using Q = std::float128_t;
  volatile Q va = 1.5f128, vb = 2.25f128;
  Q a = va, b = vb;
  long double pa = a, pb = b;
#undef ONE
#undef TWO
#define NEAR(X, Y) static_assert(std::is_same_v<decltype(X), Q>); CHECK(std::fabs((long double)(X) - (Y)) <= 1e-17L);
#define ONE(N) NEAR(std::N(a), std::N(pa))
#define TWO(N) NEAR(std::N(a, b), std::N(pa, pb))
  ONE(sqrt) ONE(fabs) ONE(abs) ONE(sin) ONE(cos) ONE(tan) ONE(atan) ONE(sinh) ONE(cosh) ONE(tanh) ONE(asinh) ONE(acosh)
  ONE(exp) ONE(exp2) ONE(expm1) ONE(log) ONE(log2) ONE(log10) ONE(log1p) ONE(cbrt) ONE(floor) ONE(ceil) ONE(round) ONE(trunc)
  ONE(rint) ONE(nearbyint) ONE(erf) ONE(erfc) ONE(tgamma) ONE(lgamma) ONE(logb)
  NEAR(std::asin(a / 2), std::asin(pa / 2)) NEAR(std::acos(a / 2), std::acos(pa / 2)) NEAR(std::atanh(a / 2), std::atanh(pa / 2))
  TWO(pow) TWO(atan2) TWO(fmod) TWO(hypot) TWO(copysign) TWO(fdim) TWO(remainder) TWO(fmin) TWO(fmax)
  CHECK(std::format("{} {:.3e}", std::sqrt(b * 2 + a), Q(1) / 3) == "2.4494897427831780981972840747058912 3.333e-01");
  char text[60];
  Q back{};
  CHECK(std::from_chars(text, std::to_chars(text, text + 60, a / 7).ptr, back).ec == std::errc() && back == a / 7);
}
int main() {
  quad();
  check<std::float16_t, float>(11);
  check<std::bfloat16_t, float>(8);
  check<std::float32_t, float>(24);
  check<std::float64_t, double>(53);
  if (!bad) puts("ok");
}
#endif
