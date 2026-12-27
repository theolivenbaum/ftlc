// flags: -frounding-math
// rint and arithmetic depend on the rounding mode: not to be moved across a change of it, or done once.
#include <fenv.h>
#include <math.h>
#include <stdio.h>
double a[6] = {2.25, 2.5, 3.5, -2.25, -2.5, -3.5};
int main(void) {
  static const int mode[4] = {FE_TONEAREST, FE_DOWNWARD, FE_UPWARD, FE_TOWARDZERO};
  double b[4][6], q[4]; volatile double three = 3;
  fesetround(FE_TONEAREST); for (int i = 0; i < 6; i++) b[0][i] = rint(a[i]); q[0] = 1 / three;
  fesetround(FE_DOWNWARD); for (int i = 0; i < 6; i++) b[1][i] = rint(a[i]); q[1] = 1 / three;
  fesetround(FE_UPWARD); for (int i = 0; i < 6; i++) b[2][i] = nearbyint(a[i]); q[2] = 1 / three;
  fesetround(FE_TOWARDZERO); for (int i = 0; i < 6; i++) b[3][i] = rint(a[i]); q[3] = 1 / three;
  fesetround(mode[0]);
  for (int k = 0; k < 4; k++) printf("%g %g %g %g %g %g %a\n", b[k][0], b[k][1], b[k][2], b[k][3], b[k][4], b[k][5], q[k]);
}
