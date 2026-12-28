// __float128 and long double in constant expressions.
#include <cstdio>
constexpr __float128 a = 1.5 + 2, b = a * a / 3;
static_assert(a == 3.5); static_assert(b > 4 && b < 4.1); static_assert((int)b == 4); static_assert(-a < 0);
constexpr __float128 sq(__float128 x) { __float128 r = x; for (int i = 0; i < 60; i++) r = (r + x / r) / 2; return r; }
constexpr __float128 r2 = sq(2);
static_assert(r2 * r2 - 2 < 1e-30 && 2 - r2 * r2 < 1e-30);
constexpr long double inc(long double x) { x++; ++x; return x--; } static_assert(inc(1) == 3); constexpr __float128 inq(__float128 x) { x++; --x; x++; return x; } static_assert(inq(1) == 2);
constexpr long l = (long)(a * 1000000007);
constexpr double d = (double)r2; constexpr __float128 fd = 0.1; constexpr __float128 e = -0.0; constexpr bool z = !e;
__float128 q = 2.5; 
template <class T> const char* n(T) { return "other"; } const char* n(__float128) { return "q"; }
int main() { q += a; printf("%ld %.17g %.17g %d %.17g %s %d\n", l, d, (double)fd, z, (double)q, n(q), (int)sizeof q); __float128 v = 1; v /= 3; printf("%.17g %d\n", (double)v, v > 0.33); }
