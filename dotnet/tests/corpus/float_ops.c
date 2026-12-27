// Floating-point arithmetic and comparisons, with NaN, infinities, signed zeros and subnormals.
#include "common.h"
#include <math.h>
#define OPS(T, s) \
  static NI T add##s(T a, T b) { return a + b; } static NI T sub##s(T a, T b) { return a - b; } static NI T mul##s(T a, T b) { return a * b; } static NI T div##s(T a, T b) { return a / b; } \
  static NI T neg##s(T a) { return -a; } static NI T sq##s(T a) { return a * a; } static NI T k1##s(T a) { return a + (T)0; } static NI T k2##s(T a) { return a - (T)0; } static NI T k3##s(T a) { return a * (T)1; } \
  static NI T k4##s(T a) { return (T)0 - a; } static NI T k5##s(T a) { return a * (T)2; } static NI T k6##s(T a) { return a / (T)4; } static NI T k7##s(T a) { return a / (T)3; } static NI T k8##s(T a) { return a * (T)0; } \
  static NI T k9##s(T a) { return a * (T)-1; } static NI T k10##s(T a) { return a - a; } static NI T k11##s(T a) { return (T)1 / a; } \
  static NI int cmp##s(T a, T b) { return (a < b) | (a <= b) << 1 | (a > b) << 2 | (a >= b) << 3 | (a == b) << 4 | (a != b) << 5 | !(a < b) << 6 | !(a >= b) << 7 | (a == a) << 8 | !(a == b) << 9; } \
  static NI int br##s(T a, T b) { int r = 0; if (a < b) r |= 1; else r |= 2; if (a >= b) r |= 4; if (!(a > b)) r |= 8; if (a == b) r |= 16; if (a != b) r |= 32; if (!(a <= b)) r |= 64; if (a) r |= 128; if (!b) r |= 256; \
    if (a < b && b > 0) r |= 512; if (a > b || a == 0) r |= 1024; while (a != a) { r |= 2048; break; } return r; } \
  static NI T sel1##s(T a, T b) { return a < b ? a : b; } static NI T sel2##s(T a, T b) { return a > b ? a : b; } static NI T sel3##s(T a, T b) { return a <= b ? b : a; } static NI T sel4##s(T a, T b) { return a == b ? a : b; } \
  static NI int isel##s(T a, T b, int x, int y) { return a == b ? x : y; } static NI int isel2##s(T a, T b, int x, int y) { return a != b ? x : y; } static NI int isel3##s(T a, T b, int x, int y) { return a < b ? x : y; } \
  static NI T poly##s(T x) { return (((x * (T)1.5 + (T)2.25) * x - (T)3.125) * x + (T)0.1) * x - (T)7; } \
  static NI T many##s(T a, T b, T c, T d, T e, T f, T g, T i, T j, T k) { return a - b * c + d / e - f * g + i - j * k; }
OPS(float, f) OPS(double, d) OPS(long double, l)
static void hl(long double x) { u64 b; u16 e; if (x != x) { h(7); return; } memcpy(&b, &x, 8); memcpy(&e, (char*)&x + 8, 2); h(b); h(e); }
int main(void) {
  double V[] = {0.0, -0.0, 1.0, -1.0, 0.5, 2.0, 3.0, 0.1, -0.1, 1e10, 1e-10, 1e38, -1e38, 1e300, 1e-300, 1e-45, 5e-324, 2.2250738585072014e-308, INFINITY, -INFINITY, NAN, 16777216.0, 1.0000000000000002, 123456.789};
#define RUN(T, s, hx) for (int i = 0; i < LEN(V); i++) { T a = (T)V[i]; hx(neg##s(a)); hx(sq##s(a)); hx(k1##s(a)); hx(k2##s(a)); hx(k3##s(a)); hx(k4##s(a)); hx(k5##s(a)); hx(k6##s(a)); hx(k7##s(a)); hx(k8##s(a)); hx(k9##s(a)); hx(k10##s(a)); hx(k11##s(a)); hx(poly##s(a)); \
    for (int j = 0; j < LEN(V); j++) { T b = (T)V[j]; hx(add##s(a, b)); hx(sub##s(a, b)); hx(mul##s(a, b)); hx(div##s(a, b)); h((u64)cmp##s(a, b)); h((u64)br##s(a, b)); hx(sel1##s(a, b)); hx(sel2##s(a, b)); hx(sel3##s(a, b)); hx(sel4##s(a, b)); \
      h((u64)isel##s(a, b, i, j)); h((u64)isel2##s(a, b, i, j)); h((u64)isel3##s(a, b, i, j)); hx(many##s(a, b, a, b, 3, a, 2, b, a, 1)); } } show(#T);
  RUN(float, f, hf) RUN(double, d, hd) RUN(long double, l, hl)
  for (int i = 0; i < LEN(V); i++) { double a = V[i]; float b = (float)a;
    hd(sqrt(a)); hd(fabs(a)); hd(floor(a)); hd(ceil(a)); hd(trunc(a)); hd(round(a)); hd(rint(a)); hd(nearbyint(a)); hf(sqrtf(b)); hf(fabsf(b)); hf(floorf(b)); hf(ceilf(b)); hf(truncf(b)); hf(roundf(b)); hf(rintf(b));
    h((u64)(isnan(a) != 0 | (isinf(a) != 0) << 1 | (isfinite(a) != 0) << 2 | (a == a ? (signbit(a) != 0) << 3 : 0) | (isnormal(a) != 0) << 4));
    for (int j = 0; j < LEN(V); j++) { double c = V[j]; if (c == c) hd(copysign(a, c)); hd(fma(a, c, 1.0)); hf(fmaf(b, (float)c, -1.0f)); if (a != c) { hd(fmin(a, c)); hd(fmax(a, c)); } hd(fmod(a, c)); } } show("functions");
  return 0;
}
