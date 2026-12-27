// Loops whose arrays overlap, in both directions and by every small distance: the order of loads and stores must hold.
#include "common.h"
#define N 300
#define X(T) \
  static NI void copy_##T(T* r, const T* x, int n) { for (int i = 0; i < n; i++) r[i] = x[i]; } \
  static NI void inc_##T(T* r, const T* x, int n) { for (int i = 0; i < n; i++) r[i] = (T)(x[i] + 1); } \
  static NI void down_##T(T* r, const T* x, int n) { for (int i = n - 1; i >= 0; i--) r[i] = (T)(x[i] + 1); } \
  static NI void two_##T(T* r, T* x, int n) { for (int i = 0; i < n; i++) { T t = x[i]; r[i] = (T)(t + 3); x[i] = (T)(r[i] - 1); } } \
  static NI void rev_##T(T* r, const T* x, int n) { for (int i = 0; i < n; i++) r[i] = x[n - 1 - i]; } \
  static NI void half_##T(T* r, const T* x, int n) { for (int i = 0; i < n; i++) r[i] = x[2 * i]; } \
  static NI void twice_##T(T* r, const T* x, int n) { for (int i = 0; i < n; i++) { r[2 * i] = x[i]; r[2 * i + 1] = 1; } } \
  static NI void three_##T(T* r, const T* x, const T* y, int n) { for (int i = 0; i < n; i++) r[i] = (T)(x[i] + y[i + 1]); } \
  static NI void lag_##T(T* r, int n) { for (int i = 0; i < n; i++) { r[i + 1] = (T)(r[i] + 1); r[i + 40] = r[i + 41]; } } \
  static NI void lead_##T(T* r, int n) { for (int i = 0; i < n; i++) r[i] = (T)(r[i + 1] + r[i + 7]); } \
  static NI void far_##T(T* r, int n) { for (int i = 0; i < n; i++) r[i + 8] = (T)(r[i] + 1); } \
  static T m_##T[N]; static void set_##T(void) { for (int i = 0; i < N; i++) m_##T[i] = (T)(i * 7 % 101); } static void sum_##T(void) { for (int i = 0; i < N; i++) hd((double)m_##T[i]); } \
  static void run_##T(void) { T* p = m_##T + 100; int ns[] = { 5, 16, 33, 64, 67 }; for (int k = 0; k < 5; k++) { int n = ns[k]; for (int d = -70; d <= 70; d++) { \
      set_##T(); copy_##T(p + d, p, n); sum_##T(); set_##T(); inc_##T(p + d, p, n); sum_##T(); set_##T(); down_##T(p + d, p, n); sum_##T(); set_##T(); two_##T(p + d, p, n); sum_##T(); \
      set_##T(); rev_##T(p + d, p, n); sum_##T(); set_##T(); half_##T(p + d, p, n / 2); sum_##T(); set_##T(); twice_##T(p + d, p, n / 2); sum_##T(); set_##T(); three_##T(p, p + d, p - d, n); sum_##T(); } \
      show(#T " pairs"); set_##T(); lag_##T(p, n); lead_##T(p, n); far_##T(p, n); sum_##T(); show(#T " single"); } }
X(u8) X(i16) X(i32) X(u64) X(float) X(double)
#undef X
#define X(T) run_##T();
int main(void) { X(u8) X(i16) X(i32) X(u64) X(float) X(double) return 0; }
