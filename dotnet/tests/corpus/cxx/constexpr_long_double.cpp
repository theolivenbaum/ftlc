// Constant evaluation of long double, whose format depends on the target.
#include <cstdio>
struct M { double v; long double l; };
constexpr M operator""_km(long double x) { return {static_cast<double>(x * 1000), -x}; }
constexpr long double power(long double x, int n) { long double r = 1; for (; n > 0; n--) r *= x; return r; }
constexpr int below(long double a, long double b) { return a < b ? 1 : a > b ? 2 : 3; }
double operator""_plain(long double x) { return static_cast<double>(x / 2); }
template <long double V> double value() { return static_cast<double>(V * 2); }
struct Table { long double a[4]; constexpr Table() : a{} { for (int i = 0; i < 4; i++) a[i] = i / 4.0L - 1; } };
int main()
{
    constexpr M m = 1.5_km;
    std::printf("%g %g\n", m.v, static_cast<double>(m.l));
    static_assert(power(2, 10) == 1024 && below(-0.5L, 0.25L) == 1 && static_cast<int>(power(1.5L, 2) * 4) == 9);
    constexpr Table t;
    for (long double x : t.a) std::printf("%g ", static_cast<double>(x));
    static constexpr float f = static_cast<float>(power(0.5L, 3));
    std::printf("%g %d\n", f, below(t.a[0], t.a[3]));
    std::printf("%g %g %g %g\n", 5.5_plain, value<1.25L>(), value<-3.0L>(), static_cast<double>(-t.a[1]));
}
