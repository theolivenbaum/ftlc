#include <tgmath.h>
#include <stdio.h>
#define K(x) _Generic((x), float: "f", double: "d", long double: "l", float _Complex: "cf", double _Complex: "cd", long double _Complex: "cl", int: "i", long: "L", long long: "LL", default: "?")
int main(void) {
  float f = 2; double d = 2; long double l = 2; int i = 2; float complex cf = 1 + I; double complex cd = 1 + 2 * I; short s = 3; long long ll = 4;
  puts(K(sin(f))); puts(K(sin(d))); puts(K(sin(l))); puts(K(sin(i))); puts(K(sin(cf))); puts(K(exp(cd)));
  puts(K(pow(f, f))); puts(K(pow(f, d))); puts(K(pow(f, i))); puts(K(pow(cf, f))); puts(K(pow(l, i))); puts(K(sqrt(s))); puts(K(fabs(cf))); puts(K(fabs(ll)));
  puts(K(ldexp(f, 2))); puts(K(frexp(l, &i))); puts(K(carg(f))); puts(K(creal(cf))); puts(K(conj(cd))); puts(K(cproj(d))); puts(K(lrint(f))); puts(K(llround(l))); puts(K(ilogb(f)));
  puts(K(fma(f, f, d))); puts(K(nexttoward(f, l))); puts(K(fmax(f, i))); puts(K(remquo(f, f, &i))); puts(K(atan2(l, f))); puts(K(scalbln(f, 3L))); puts(K(hypot(i, s)));
  printf("%.6f %.15g %.15Lg %.6f %.6f\n", (double)sin(f), exp(d), cbrt(l), (double)creal(sqrt(cf)), cimag(log(cd)));
}
