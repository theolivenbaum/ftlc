// <complex>, <valarray>, <ratio>, <numbers>, <limits>, <cmath>'s additions.
#include <cmath>
#include <complex>
#include <iomanip>
#include <iostream>
#include <limits>
#include <numbers>
#include <ratio>
#include <sstream>
#include <valarray>
using namespace std::complex_literals; using C = std::complex<double>; using A = std::valarray<int>;
static void show(const char* n, const A& a) { std::cout << n << ':'; for (int x : a) std::cout << ' ' << x; std::cout << '\n'; }
static C r(C z) { auto f = [](double d) { d = std::round(d * 1e6) / 1e6; return d == 0 ? 0.0 : d; }; return {f(z.real()), f(z.imag())}; }
int main() {
    C a(1, 2), b = 3.0 - 4i; std::cout << a + b << a - b << a * b << r(a / b) << -a << a + 1.0 << 2.0 * a << (a == C(1, 2)) << (b != a) << '\n';
    std::cout << std::abs(b) << ' ' << r(std::arg(1i)) << std::norm(b) << std::conj(a) << r(std::polar(2.0, std::numbers::pi / 2)) << a.real() << b.imag() << std::real(a) << std::proj(a) << '\n';
    std::cout << r(std::exp(a)) << r(std::log(a)) << r(std::log10(a)) << r(std::sqrt(b)) << r(std::pow(a, 2)) << r(std::pow(a, b)) << r(std::pow(2.0, a)) << r(std::sin(a)) << r(std::cos(a)) << r(std::tan(a)) << '\n';
    std::cout << r(std::sinh(a)) << r(std::cosh(a)) << r(std::tanh(a)) << r(std::asin(a)) << r(std::acos(a)) << r(std::atan(a)) << r(std::asinh(a)) << r(std::acosh(a)) << r(std::atanh(a)) << '\n';
    a += b; a *= 2.0; a -= 1i; a /= C(0, 1); a.real(5); std::cout << a; std::istringstream is("(1.5,2) (3) 4"); C x, y, z; is >> x >> y >> z; std::cout << x << y << z; std::complex<float> cf(x); std::cout << cf << sizeof cf << '\n';
    A v{3, 1, 4, 1, 5, 9, 2, 6}, w(2, 8); show("+", v + w); show("*", v * 2); show("-", -v); show("%", v % w); show("<<", 1 << w); std::cout << v.sum() << v.min() << v.max() << v.size() << '\n'; show("shift", v.shift(2)); show("cshift", v.cshift(-1)); show("apply", v.apply([](int q) { return q * q; }));
    show("slice", v[std::slice(1, 3, 2)]); show("gslice", v[std::gslice(0, {2, 2}, {4, 1})]); show("mask", v[v > 3]); std::valarray<std::size_t> ix{0, 7}; show("indirect", v[ix]); v[std::slice(0, 2, 1)] = 0; v[v == 9] = -9; v[ix] += A{10, 20}; show("written", v); v += 1; v *= w; show("compound", v); std::valarray<double> d{1, 4, 9}; std::valarray<double> s = std::sqrt(d) + std::pow(d, 0.5); for (double q : s) std::cout << q << ' '; std::cout << ((d == d).min()) << '\n'; v.resize(3, 7); show("resize", v); A u = v; u.swap(w); std::cout << u.size() << w[0] << (std::begin(u) + 8 == std::end(u)) << '\n';
    using R = std::ratio_add<std::ratio<1, 3>, std::ratio<1, 6>>; std::cout << R::num << '/' << R::den << std::ratio_less_v<std::milli, std::micro> << std::ratio_multiply<std::kilo, std::milli>::type::den << std::ratio<6, -4>::num << '\n';
    std::cout << std::setprecision(17) << std::numbers::pi << ' ' << std::numbers::e_v<float> << ' ' << std::numbers::sqrt2 << std::setprecision(6) << '\n';
    using L = std::numeric_limits<double>; std::cout << L::max() << ' ' << L::min() << ' ' << L::epsilon() << ' ' << L::digits10 << L::max_digits10 << L::is_iec559 << ' ' << std::numeric_limits<int>::lowest() << ' ' << std::numeric_limits<unsigned char>::digits << std::numeric_limits<long long>::max() << std::numeric_limits<bool>::max() << '\n';
    std::cout << std::hypot(2.0, 3.0, 6.0) << ' ' << std::lerp(1.0, 5.0, 0.25) << ' ' << std::fma(2.0, 3.0, 1.0) << ' ' << std::cbrt(27.0) << ' ' << std::tgamma(5.0) << ' ' << std::erf(0.5) << ' ' << std::beta(2.0, 3.0) << ' ' << std::riemann_zeta(2.0) << ' ' << std::legendre(2, 0.5) << ' ' << std::hermite(3, 1.0) << ' ' << std::laguerre(2, 1.0) << ' ' << std::comp_ellint_1(0.5) << ' ' << std::expint(1.0) << ' ' << std::sph_legendre(1, 0, 0.5) << ' ' << std::assoc_laguerre(1, 1, 0.5) << '\n';
    int q; std::cout << std::remquo(10.0, 3.0, &q) << q << std::ilogb(8.0) << std::signbit(-0.0) << std::isnan(NAN) << std::isinf(1.0f) << std::fpclassify(0.0) << std::lround(2.5) << std::nearbyint(2.5) << std::trunc(-2.7) << std::copysign(1.0, -2.0) << std::fmod(7.5, 2.0) << std::abs(-3) << std::abs(-2.5f) << std::nextafter(1.0, 2.0) - 1.0 << '\n';
}
