// The long double functions have all 64 bits, not those of double.
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <complex.h>
int main(void) {
  volatile long double x = 2, y = 0.3L; int e; long double ip;
  printf("%.20Lg\n", sqrtl(x));
  printf("%.20Lg %.20Lg %.20Lg\n", copysignl(y, -1), fabsl(-y), fmal(x, y, y));
  long double m = frexpl(y * 100, &e); printf("%.20Lg %d\n", m, e);
  m = modfl(y + 5, &ip); printf("%.20Lg %.20Lg\n", m, ip);
  printf("%.20Lg %.20Lg\n", ldexpl(y, 1000), scalbnl(y, -3));
  printf("%.20Lg\n", strtold("0.1234567890123456789", 0));
  printf("%.20Lg %.20Lg %.20Lg\n", floorl(1e18L + y), ceill(-1e18L - y), nextafterl(1, 2));
  printf("%d %.20Lg\n", ilogbl(1e4000L), fmodl(1e4000L, 7));
  long double (*f)(long double) = sqrtl;
  printf("%.20Lg\n", f(3));
  long double _Complex z = 1.0L / 3 + 2.0Li, w = z * z;
  printf("%.20Lg %.20Lg\n", creall(w), cimagl(w));
  z = (1e3000L + 1e3000Li) / (1e3000L + 0.0Li);
  printf("%.20Lg %.20Lg\n", creall(z), cimagl(z));
}
