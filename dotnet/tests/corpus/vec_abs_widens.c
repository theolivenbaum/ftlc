// The absolute value of the smallest number of a narrow type is positive when it is used as an int.
#include "common.h"
#define F(T) \
  static NI long sum_##T(const T* a, int n) { int s = 0; for (int i = 0; i < n; i++) { int z = a[i]; s += z < 0 ? -z : z; } return s; } \
  static NI void wide_##T(int* d, const T* a, int n) { for (int i = 0; i < n; i++) d[i] = (a[i] < 0 ? -a[i] : a[i]) + 1; } \
  static NI void half_##T(T* d, const T* a, int n) { for (int i = 0; i < n; i++) d[i] = (T)((a[i] < 0 ? -a[i] : a[i]) / 3); } \
  static NI int big_##T(const T* a, int n, int k) { int s = 0; for (int i = 0; i < n; i++) s += abs(a[i]) > k; return s; } \
  static void t_##T(T low) { static T a[200], r[200]; static int d[200]; for (int k = 0; k < 200; k++) a[k] = k % 3 ? (T)(k * 7919) : low; \
    for (int n = 0; n < 70; n++) { h((u64)sum_##T(a + n, n)); h((u64)sum_##T(a, n)); wide_##T(d, a + n, n); half_##T(r, a + n, n); h((u64)big_##T(a, n, low < -128 ? 32767 : 127)); \
      for (int k = 0; k < n; k++) h((u64)d[k]), h((u64)r[k]); } show(#T); }
F(i8) F(i16)
int main(void) { t_i8(-128); t_i16(-32768); return 0; }
