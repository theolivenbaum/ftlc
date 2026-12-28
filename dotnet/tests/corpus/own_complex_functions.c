#include <stdio.h>
long double _Complex cexpl(long double _Complex);
double _Complex csqrt(double _Complex z);
__attribute__((noinline)) static long double _Complex twice(long double _Complex z) { return cexpl(z) + cexpl(z); }
volatile double _Complex in = 3 + 4i;
int main(void) {
  long double _Complex a = twice(1.5L + 2.0iL);
  double _Complex b = csqrt(in);
  printf("%Lg %Lg %g %g\n", __real__ a, __imag__ a, __real__ b, __imag__ b);
}
long double _Complex cexpl(long double _Complex z) { return z * 10; }
double _Complex csqrt(double _Complex z) { return z + 1; }
