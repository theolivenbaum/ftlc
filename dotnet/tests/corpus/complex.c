#include <complex.h>
#include <stdio.h>
#include <stdarg.h>
#include <math.h>
#ifndef CMPLX
#define CMPLX(a,b) __builtin_complex((double)(a),(double)(b))
#endif
#define P(z) printf("%s: %.12g %.12g\n", #z, (double)creal(z), (double)cimag(z))
double _Complex g = 1.0 + 2.0i, garr[3] = {1, 2i, 3 + 4i};
static float _Complex gf = 1.5f - 0.5fi;
long double _Complex gl = 3.0L + 4.0Li;
_Complex int gi = 3 + 4i;
struct S { char c; double _Complex z; float _Complex f; } gs = {1, 2 + 3i, 4 - 5i};
double _Complex add(double _Complex a, double _Complex b) { return a + b; }
float _Complex mulf(float _Complex a, float b) { return a * b; }
long double _Complex mull(long double _Complex a, long double _Complex b) { return a * b; }
_Complex int muli(_Complex int a, _Complex int b) { return a * b; }
double sum(int n, ...) { va_list ap; va_start(ap, n); double s = 0; for (int i = 0; i < n; i++) { double _Complex z = va_arg(ap, double _Complex); s += creal(z) * cimag(z); float _Complex f = va_arg(ap, float _Complex); s += crealf(f); long double _Complex l = va_arg(ap, long double _Complex); s += cimagl(l); } va_end(ap); return s; }
int main(void) {
  P(g); P(garr[1]); P(garr[2]); P(gf); P(gl); P(gi); P(gs.z); P(gs.f);
  double _Complex a = 1 + 2i, b = 3 - 4i;
  volatile double _Complex va = a;
  P(add(a, b)); P(a - b); P(a * b); P(a / b); P(-a); P(~a); P(a * 2); P(2 / b); P(a / 2); P(va * va);
  P(mulf(1 + 2.0if, 3)); P(mull(1 + 2iL, 3 + 4iL)); P(muli(1 + 2i, 3 + 4i));
  P(gl / (1.0L + 2.0Li)); P(gf / (1.0f + 2.0fi)); 
  printf("%d %d %d\n", a == b, a != b, a == a);
  __real__ a = 7; __imag__ a += 2; P(a); a += 3; P(a); a *= b; P(a); a /= 2i; P(a); a++; P(a); --a; P(a);
  double d = a; printf("%g\n", d); int i = b; printf("%d\n", i);
  printf("%d %d\n", !a, a && b); if (a) puts("yes"); P(1 ? a : 2.0f);
  printf("%g\n", sum(2, a, gf, gl, b, gf, gl));
  P(csqrt(-1)); P(cexp(I * M_PI)); P(clog(-1)); P(cpow(a, b));  P(cexpl(1 + 1i)); printf("%g %g %g\n", cabs(3 + 4i), cargf(1i), (double)cabsl(3 + 4iL));
  P(conj(a)); P(cproj(INFINITY + 1i)); P(ccosh(1 + 2i));
  double _Complex inf = INFINITY + 1i * NAN; P(inf * (1 + 1i));  P((float _Complex)INFINITY * (2 + 1.0if));
  printf("%zu %zu %zu %zu %zu %zu\n", sizeof(float _Complex), sizeof(double _Complex), sizeof(long double _Complex) / sizeof(long double), sizeof(_Complex int), sizeof(struct S), _Alignof(struct S));
  double _Complex c = CMPLX(1, -0.0); printf("%d\n", signbit(cimag(c))); P(__builtin_complex(1.0, 2.0)); P(_Generic(1.0fi, float _Complex: 5, default: 6));
  double _Complex *p = &garr[0]; p[1] = 9; 
}
