// Arithmetic of float values that C does in double: done in float, it must give the same bits, and only where it does.
#include <float.h>
#include <math.h>
#include <stdio.h>
#include <string.h>
#define NI __attribute__((noinline))
static unsigned long H = 1469598103934665603ul;
static void hf(float x) { unsigned u; if (x != x) { u = 7; } else memcpy(&u, &x, 4); H = (H ^ u) * 1099511628211ul; }
static void hd(double x) { unsigned long u; if (x != x) { u = 7; } else memcpy(&u, &x, 8); H = (H ^ u) * 1099511628211ul; }
NI static void two(float a, float b) {
  hf((double)a + b); hf((double)a - b); hf((double)a * b); hf((double)a / b);
  hf(((double)a + b) * 2.0); hf((double)a * b + 1.0); hf(a * 0.1); hf(a + 1e-9); hf(a * 0.5); hf(3.0 - a); hf(1.0 / a);
  hd((double)a * b); hd(a * 2.0); hd(fmax(a, b)); hd(fmin(a, 1.5)); hd(copysign(a, b)); hd(-(double)a);
  H = H * 31 + ((double)a < b) + 2 * (a < 0.1) + 4 * (a == 0.5) + 8 * ((double)a != b) + 16 * (a >= 1.5) + 32 * (a <= 1e300);
}
NI static void one(float a) {
  hf(sqrt(a)); hf(fabs(a)); hf(floor(a)); hf(ceil(a)); hf(trunc(a)); hf(rint(a)); hf(round(a)); hf(-(double)a); hf(sqrt(a) + 1); hf(sqrt(a + 1.0));
  hf(pow(a, 2)); hf(pow(a, 1)); hf(pow(a, 0)); hf(pow(a, -1)); hd(pow(a, 2.0)); hd(floor(a * 1.5)); hf(floor(a) + 0.5);
  if (a > -2e9f && a < 2e9f) H = H * 31 + (unsigned)(int)(double)a + (unsigned)(int)floor(a);
}
NI static float largest(const float *p, int n) { double m = -1.0; for (int i = 0; i < n; i++) { double x = p[i]; if (x > m) m = x; } return m; }
NI static float smallest(const float *p, int n) { double m = p[0]; for (int i = 1; i < n; i++) m = fmin(m, fabs(p[i])); return m; }
NI static double mixed(const float *p, int n) { double m = 0.1; for (int i = 0; i < n; i++) if (p[i] > m) m = p[i]; return m; }
NI static float last(const float *p, int n) { double a = 1, b = 2; for (int i = 0; i < n; i++) { double t = a; a = -b; b = i & 1 ? p[i] : t; } return a < b ? a : b; }
NI static float ints(int i, unsigned u, long l, short s) { hf((double)i); hf((double)u); hf((double)l); hf((double)s); hf((double)(unsigned long)l); hf((double)i / 2.0); return (double)i * 2.0; }
NI static double constants(void) { return sqrt(2.0) + floor(-2.5) + ceil(-0.5) + rint(2.5) + trunc(-7.9) + sqrtf(3.0f) + copysign(3, ceil(-0.5)); }
int main(void) {
  static const float v[] = { 0.0f, -0.0f, 1.0f, -1.0f, 0.1f, 1.5f, 0.5f, 16777215.0f, 16777217.0f, 8388609.5f, FLT_MAX, -FLT_MAX, FLT_MIN, 1e-45f, 3e-45f, 1.1754942e-38f, 1e-20f, 3.3333333f, -7.25f, 1e10f, INFINITY, -INFINITY, NAN, 2147483520.0f };
  enum { N = sizeof v / sizeof *v };
  for (int i = 0; i < N; i++) { one(v[i]); for (int k = 0; k < N; k++) two(v[i], v[k]); }
  unsigned s = 1;
  for (int i = 0; i < 20000; i++) {
    float a, b; s = s * 1103515245u + 12345u; unsigned x = s ^ s >> 9; s = s * 1103515245u + 12345u; unsigned y = s ^ s >> 9;
    memcpy(&a, &x, 4); memcpy(&b, &y, 4); two(a, b); one(a); one((int)x / 4096.0f);
    hf(ints((int)x, y, (long)((unsigned long)x << 32 | y), (short)x));
  }
  for (int n = 1; n <= 22; n++) { hf(largest(v, n)); hf(smallest(v, n)); hd(mixed(v, n)); hf(last(v, n)); }
  printf("%lx %.17g\n", H, constants());
}
