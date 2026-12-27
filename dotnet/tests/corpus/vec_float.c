// Floating point loops done with vectors: NaN, signed zeros, infinities, and additions that must stay in order.
#include "common.h"
#define N 240
#include <math.h>
static int w[N], z[N]; static short s_[N]; static unsigned char b[N]; static float g[N];
static NI void bits(double d) { if (d != d) h(0x7ff8); else hd(d); }
#define X(T, F) \
  static NI void add_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i] + y[i]; } } \
  static NI void axpy_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = r[i] + k * x[i]; } } \
  static NI void sub_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i] - k; } } \
  static NI void div_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i] / y[i]; } } \
  static NI void neg_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = -x[i]; } } \
  static NI void abs_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = F(fabs)(x[i]); } } \
  static NI void sqrt_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = F(sqrt)(F(fabs)(x[i])); } } \
  static NI void floor_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = F(floor)(x[i]); } } \
  static NI void copysign_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = F(copysign)(x[i], y[i]); } } \
  static NI void min_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i] < y[i] ? x[i] : y[i]; } } \
  static NI void max_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i] > y[i] ? x[i] : y[i]; } } \
  static NI void min2_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i] <= y[i] ? x[i] : y[i]; } } \
  static NI void clamp_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i] < 0 ? 0 : x[i] > 1 ? 1 : x[i]; } } \
  static NI void cond_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { if (x[i] < y[i]) r[i] = x[i]; } } \
  static NI void cond2_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { if (x[i] != y[i]) r[i] = x[i] * 2; else r[i] = k; } } \
  static NI void not_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { if (!(x[i] < y[i])) r[i] = 5; } } \
  static NI void eq_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i] == y[i]; } } \
  static NI void toint_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { z[i] = (int)(q[i] * 3); } } \
  static NI void fromint_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)w[i] * k; } } \
  static NI void short_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)s[i]; } } \
  static NI void byte_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)b[i] / 255; } } \
  static NI void ext_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)((double)g[i] * 1.1); } } \
  static NI void trunc_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { g[i] = (float)(x[i] * 2); } } \
  static NI void bitsel_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = w[i] & 1 ? x[i] : y[i]; } } \
  static NI void iota_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)i * k; } } \
  static NI void stencil_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (x[i] + x[i + 1] + x[i + 2]) * k; } } \
  static NI void even_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[2 * i] * x[2 * i + 1]; } } \
  static NI void rev_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[n - 1 - i] + 1; } } \
  static NI void stride_##T(T* restrict r, const T* x, const T* y, const T* q, const short* restrict s, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[3 * i] * k + y[i] * x[3 * i + 1] + 1; } } \
  static NI T rsum_##T(const T* x, const T* y, int n) { T s = 0.5; for (int i = 0; i < n; i++) { s += x[i]; } return s; } \
  static NI T rdot_##T(const T* x, const T* y, int n) { T s = 0.5; for (int i = 0; i < n; i++) { s += x[i] * y[i]; } return s; } \
  static NI T rdiff_##T(const T* x, const T* y, int n) { T s = 0.5; for (int i = 0; i < n; i++) { s -= x[i] * y[i] + 1; } return s; } \
  static NI T rtwo_##T(const T* x, const T* y, int n) { T s = 0.5; for (int i = 0; i < n; i++) { s += x[i]; s += y[i] * y[i]; } return s; } \
  static NI T rcond_##T(const T* x, const T* y, int n) { T s = 0.5; for (int i = 0; i < n; i++) { if (x[i] < y[i]) s += x[i]; } return s; } \
  static NI T rconde_##T(const T* x, const T* y, int n) { T s = 0.5; for (int i = 0; i < n; i++) { if (x[i] < y[i]) s += x[i]; else s = s; } return s; } \
  static NI T rnorm_##T(const T* x, const T* y, int n) { T s = 0.5; for (int i = 0; i < n; i++) { T d = x[i] - y[i]; s += d * d; } return s; } \
  static NI T rminr_##T(const T* x, const T* y, int n) { T s = 0.5; for (int i = 0; i < n; i++) { if (x[i] < s) s = x[i]; } return s; } \
  static NI T rmaxr_##T(const T* x, const T* y, int n) { T s = 0.5; for (int i = 0; i < n; i++) { s = s < x[i] ? x[i] : s; } return s; } \
  static NI T rcnt_##T(const T* x, const T* y, int n) { T s = 0.5; for (int i = 0; i < n; i++) { s += x[i] > 0; } return s; } \
  static T a_##T[N], b_##T[N], c_##T[N], q_##T[N]; static void set_##T(void) { for (int i = 0; i < N; i++) { a_##T[i] = (T)((i * 37 % 113 - 50) * 0.37); b_##T[i] = (T)((i * 91 % 127 - 60) * 1.7 + 0.01); q_##T[i] = a_##T[i]; c_##T[i] = (T)i; w[i] = i * 7919 * (i % 3 - 1); z[i] = i; s_[i] = (short)(i * 7919); b[i] = (unsigned char)(i * 91); g[i] = (float)a_##T[i]; \
      if (i % 11 == 3) b_##T[i] = a_##T[i]; if (i % 13 == 5) a_##T[i] = (T)-0.0; if (i % 17 == 6) b_##T[i] = 0; if (i % 23 == 7) a_##T[i] = (T)NAN; if (i % 29 == 8) b_##T[i] = (T)NAN; if (i % 31 == 9) a_##T[i] = (T)-INFINITY; } } \
  static void run_##T(void) { \
    for (int n = 0; n <= 67; n++) { set_##T(); add_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " add"); \
    for (int n = 0; n <= 67; n++) { set_##T(); axpy_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " axpy"); \
    for (int n = 0; n <= 67; n++) { set_##T(); sub_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " sub"); \
    for (int n = 0; n <= 67; n++) { set_##T(); div_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " div"); \
    for (int n = 0; n <= 67; n++) { set_##T(); neg_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " neg"); \
    for (int n = 0; n <= 67; n++) { set_##T(); abs_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " abs"); \
    for (int n = 0; n <= 67; n++) { set_##T(); sqrt_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " sqrt"); \
    for (int n = 0; n <= 67; n++) { set_##T(); floor_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " floor"); \
    for (int n = 0; n <= 67; n++) { set_##T(); copysign_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " copysign"); \
    for (int n = 0; n <= 67; n++) { set_##T(); min_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " min"); \
    for (int n = 0; n <= 67; n++) { set_##T(); max_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " max"); \
    for (int n = 0; n <= 67; n++) { set_##T(); min2_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " min2"); \
    for (int n = 0; n <= 67; n++) { set_##T(); clamp_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " clamp"); \
    for (int n = 0; n <= 67; n++) { set_##T(); cond_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " cond"); \
    for (int n = 0; n <= 67; n++) { set_##T(); cond2_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " cond2"); \
    for (int n = 0; n <= 67; n++) { set_##T(); not_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " not"); \
    for (int n = 0; n <= 67; n++) { set_##T(); eq_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " eq"); \
    for (int n = 0; n <= 67; n++) { set_##T(); toint_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " toint"); \
    for (int n = 0; n <= 67; n++) { set_##T(); fromint_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " fromint"); \
    for (int n = 0; n <= 67; n++) { set_##T(); short_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " short"); \
    for (int n = 0; n <= 67; n++) { set_##T(); byte_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " byte"); \
    for (int n = 0; n <= 67; n++) { set_##T(); ext_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " ext"); \
    for (int n = 0; n <= 67; n++) { set_##T(); trunc_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " trunc"); \
    for (int n = 0; n <= 67; n++) { set_##T(); bitsel_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " bitsel"); \
    for (int n = 0; n <= 67; n++) { set_##T(); iota_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " iota"); \
    for (int n = 0; n <= 67; n++) { set_##T(); stencil_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " stencil"); \
    for (int n = 0; n <= 67; n++) { set_##T(); even_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " even"); \
    for (int n = 0; n <= 67; n++) { set_##T(); rev_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " rev"); \
    for (int n = 0; n <= 67; n++) { set_##T(); stride_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, q_##T, s_, n, (T)(n * 0.3 - 1)); for (int i = 0; i < N; i++) bits((double)c_##T[i]), bits(g[i]), h((u64)z[i]); } show(#T " stride"); \
    for (int n = 0; n <= 67; n++) { set_##T(); bits((double)rsum_##T(a_##T + n % 5, b_##T + n % 3, n)); bits((double)rsum_##T(q_##T + n % 5, q_##T + n % 3, n)); } show(#T " rsum"); \
    for (int n = 0; n <= 67; n++) { set_##T(); bits((double)rdot_##T(a_##T + n % 5, b_##T + n % 3, n)); bits((double)rdot_##T(q_##T + n % 5, q_##T + n % 3, n)); } show(#T " rdot"); \
    for (int n = 0; n <= 67; n++) { set_##T(); bits((double)rdiff_##T(a_##T + n % 5, b_##T + n % 3, n)); bits((double)rdiff_##T(q_##T + n % 5, q_##T + n % 3, n)); } show(#T " rdiff"); \
    for (int n = 0; n <= 67; n++) { set_##T(); bits((double)rtwo_##T(a_##T + n % 5, b_##T + n % 3, n)); bits((double)rtwo_##T(q_##T + n % 5, q_##T + n % 3, n)); } show(#T " rtwo"); \
    for (int n = 0; n <= 67; n++) { set_##T(); bits((double)rcond_##T(a_##T + n % 5, b_##T + n % 3, n)); bits((double)rcond_##T(q_##T + n % 5, q_##T + n % 3, n)); } show(#T " rcond"); \
    for (int n = 0; n <= 67; n++) { set_##T(); bits((double)rconde_##T(a_##T + n % 5, b_##T + n % 3, n)); bits((double)rconde_##T(q_##T + n % 5, q_##T + n % 3, n)); } show(#T " rconde"); \
    for (int n = 0; n <= 67; n++) { set_##T(); bits((double)rnorm_##T(a_##T + n % 5, b_##T + n % 3, n)); bits((double)rnorm_##T(q_##T + n % 5, q_##T + n % 3, n)); } show(#T " rnorm"); \
    for (int n = 0; n <= 67; n++) { set_##T(); bits((double)rminr_##T(a_##T + n % 5, b_##T + n % 3, n)); bits((double)rminr_##T(q_##T + n % 5, q_##T + n % 3, n)); } show(#T " rminr"); \
    for (int n = 0; n <= 67; n++) { set_##T(); bits((double)rmaxr_##T(a_##T + n % 5, b_##T + n % 3, n)); bits((double)rmaxr_##T(q_##T + n % 5, q_##T + n % 3, n)); } show(#T " rmaxr"); \
    for (int n = 0; n <= 67; n++) { set_##T(); bits((double)rcnt_##T(a_##T + n % 5, b_##T + n % 3, n)); bits((double)rcnt_##T(q_##T + n % 5, q_##T + n % 3, n)); } show(#T " rcnt"); \
  }
#define D(f) f
#define S(f_) f_##f
X(double, D) X(float, S)
int main(void) { run_double(); run_float(); return 0; }
