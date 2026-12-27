// n += x with a number n is the built-in operator: an operator+ of the class or the enumeration of x is not looked at.
#include <cstdio>
struct C { unsigned v; C(unsigned v = 1) : v(v) {} friend C operator+(const C& a, const C& b) { return C(a.v + b.v); } };
struct L : C { using C::C; operator unsigned() const { return v + 20; } };
struct M { operator int() const { return 3; } };
int operator+(int a, const M&) { return a + 1000; }
int operator*(int a, const M&) { return a + 1000; }
int operator<<(int a, const M&) { return a + 1000; }
const char* operator+(const char* p, const M&) { return p + 1; }
enum E { one = 1, five = 5 };
int operator+(int a, E) { return a + 2000; }
int operator|(unsigned a, E) { return a + 2000; }
struct D { operator double() const { return 2.5; } }; double operator-(double a, D) { return a + 3000; }
struct F { operator E() const { return five; } }; int operator+(int a, F) { return a + 4000; }
template <class T, class U> T add(T a, U u) { a += u; return a; }
struct R { int n; operator int&() { return n; } }; int operator+(const R& a, const M&) { return a.n + 5000; }
int main() {
  L o(5u); unsigned r = o; r += L(); printf("%u\n", r); r = r + 2; printf("%u\n", r);
  M m; int n = 1; n += m; printf("%d", n); n *= m; printf(" %d", n); n <<= m; printf(" %d", n); n = n + m; printf(" %d\n", n);
  const char* p = "abcdef"; p += m; printf("%s %s\n", p, p + m);
  n = 1; n += five; printf("%d %d", n, n + five); unsigned u = 8; u |= one; printf(" %u\n", u);
  double d = 10; d -= D(); printf("%g %g\n", d, d - D()); int k = 10; k += D(); printf("%d\n", k);
  int q = 0; q += F(); printf("%d\n", q); long long w = 1; __int128 i = 2; i += m; i -= D(); w += (long long)i; printf("%lld\n", w);
  printf("%d %u %g\n", add(1, m), add(1u, five), add(1.5f, D())); R z{7}; z += m; printf("%d\n", z.n); int a[2] = {1, 2}, j = 0; a[j++] += m; printf("%d %d %d\n", a[0], a[1], j);
}
