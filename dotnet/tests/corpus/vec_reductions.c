// Reductions done with vectors: every type and every length up to 67.
#include "common.h"
#define N 100
#define X(T, W) \
  static NI u64 sum_##T(const T* x, const T* y, int n) { W s = (W)0; for (int i = 0; i < n; i++) { s += (W)x[i]; } return (u64)s; } \
  static NI u64 sub_##T(const T* x, const T* y, int n) { W s = (W)7; for (int i = 0; i < n; i++) { s -= (W)x[i]; } return (u64)s; } \
  static NI u64 dot_##T(const T* x, const T* y, int n) { W s = (W)0; for (int i = 0; i < n; i++) { s += (W)x[i] * (W)y[i]; } return (u64)s; } \
  static NI u64 prod_##T(const T* x, const T* y, int n) { W s = (W)1; for (int i = 0; i < n; i++) { s *= (W)x[i] | 1; } return (u64)s; } \
  static NI u64 and_##T(const T* x, const T* y, int n) { W s = (W)-1; for (int i = 0; i < n; i++) { s &= (W)x[i] | 0x55; } return (u64)s; } \
  static NI u64 or_##T(const T* x, const T* y, int n) { W s = (W)0; for (int i = 0; i < n; i++) { s |= (W)x[i] & 0x1234; } return (u64)s; } \
  static NI u64 xor_##T(const T* x, const T* y, int n) { W s = (W)9; for (int i = 0; i < n; i++) { s ^= (W)x[i]; } return (u64)s; } \
  static NI u64 count_##T(const T* x, const T* y, int n) { int s = (int)0; for (int i = 0; i < n; i++) { if (x[i] > y[i]) s++; } return (u64)s; } \
  static NI u64 count2_##T(const T* x, const T* y, int n) { long s = (long)5; for (int i = 0; i < n; i++) { s += x[i] == y[i]; } return (u64)s; } \
  static NI u64 condsum_##T(const T* x, const T* y, int n) { W s = (W)0; for (int i = 0; i < n; i++) { if (x[i] < y[i]) s += (W)x[i]; } return (u64)s; } \
  static NI u64 condsub_##T(const T* x, const T* y, int n) { W s = (W)0; for (int i = 0; i < n; i++) { if (x[i] < y[i]) s -= (W)x[i]; else s += 3; } return (u64)s; } \
  static NI u64 min_##T(const T* x, const T* y, int n) { T s = (T)x[0]; for (int i = 0; i < n; i++) { if (x[i] < s) s = x[i]; } return (u64)s; } \
  static NI u64 max_##T(const T* x, const T* y, int n) { T s = (T)x[0]; for (int i = 0; i < n; i++) { s = x[i] > s ? x[i] : s; } return (u64)s; } \
  static NI u64 min2_##T(const T* x, const T* y, int n) { T s = (T)x[0]; for (int i = 0; i < n; i++) { s = s <= x[i] ? s : x[i]; } return (u64)s; } \
  static NI u64 sad_##T(const T* x, const T* y, int n) { u64 s = (u64)0; for (int i = 0; i < n; i++) { s += (u64)(x[i] > y[i] ? (W)x[i] - (W)y[i] : (W)y[i] - (W)x[i]); } return (u64)s; } \
  static NI u64 narrow_##T(const T* x, const T* y, int n) { T s = (T)0; for (int i = 0; i < n; i++) { s = (T)((W)s + (W)x[i]); } return (u64)s; } \
  static NI u64 long_##T(const T* x, const T* y, int n) { i64 s = (i64)0; for (int i = 0; i < n; i++) { s += (i64)x[i]; } return (u64)s; } \
  static NI u64 two_##T(const T* x, const T* y, int n) { u64 s = (u64)0; for (int i = 0; i < n; i++) { s += (W)x[i]; s ^= 0; } return (u64)s; } \
  static NI u64 sumi_##T(const T* x, const T* y, int n) { u64 s = (u64)1; for (int i = 0; i < n; i++) { s += (u64)i * (u64)x[i]; } return (u64)s; } \
  static NI u64 last_##T(const T* x, const T* y, int n) { T s = (T)0; for (int i = 0; i < n; i++) { s = (T)((W)x[i] + 1); } return (u64)s; } \
  static void run_##T(void) { static T a[N], b[N]; for (int i = 0; i < N; i++) { a[i] = (T)(i * 2654435761u >> 7); b[i] = (T)(i * 91 % 127 * (i % 5 - 2)); if (i % 11 == 3) b[i] = a[i]; if (i % 37 == 5) a[i] = (T)((u64)1 << (sizeof(T) * 8 - 1)); if (i % 41 == 6) b[i] = (T)-1; } \
    for (int n = 0; n <= 67; n++) h(sum_##T(a + n % 5, b + n % 3, n)); show(#T " sum"); \
    for (int n = 0; n <= 67; n++) h(sub_##T(a + n % 5, b + n % 3, n)); show(#T " sub"); \
    for (int n = 0; n <= 67; n++) h(dot_##T(a + n % 5, b + n % 3, n)); show(#T " dot"); \
    for (int n = 0; n <= 67; n++) h(prod_##T(a + n % 5, b + n % 3, n)); show(#T " prod"); \
    for (int n = 0; n <= 67; n++) h(and_##T(a + n % 5, b + n % 3, n)); show(#T " and"); \
    for (int n = 0; n <= 67; n++) h(or_##T(a + n % 5, b + n % 3, n)); show(#T " or"); \
    for (int n = 0; n <= 67; n++) h(xor_##T(a + n % 5, b + n % 3, n)); show(#T " xor"); \
    for (int n = 0; n <= 67; n++) h(count_##T(a + n % 5, b + n % 3, n)); show(#T " count"); \
    for (int n = 0; n <= 67; n++) h(count2_##T(a + n % 5, b + n % 3, n)); show(#T " count2"); \
    for (int n = 0; n <= 67; n++) h(condsum_##T(a + n % 5, b + n % 3, n)); show(#T " condsum"); \
    for (int n = 0; n <= 67; n++) h(condsub_##T(a + n % 5, b + n % 3, n)); show(#T " condsub"); \
    for (int n = 0; n <= 67; n++) h(min_##T(a + n % 5, b + n % 3, n)); show(#T " min"); \
    for (int n = 0; n <= 67; n++) h(max_##T(a + n % 5, b + n % 3, n)); show(#T " max"); \
    for (int n = 0; n <= 67; n++) h(min2_##T(a + n % 5, b + n % 3, n)); show(#T " min2"); \
    for (int n = 0; n <= 67; n++) h(sad_##T(a + n % 5, b + n % 3, n)); show(#T " sad"); \
    for (int n = 0; n <= 67; n++) h(narrow_##T(a + n % 5, b + n % 3, n)); show(#T " narrow"); \
    for (int n = 0; n <= 67; n++) h(long_##T(a + n % 5, b + n % 3, n)); show(#T " long"); \
    for (int n = 0; n <= 67; n++) h(two_##T(a + n % 5, b + n % 3, n)); show(#T " two"); \
    for (int n = 0; n <= 67; n++) h(sumi_##T(a + n % 5, b + n % 3, n)); show(#T " sumi"); \
    for (int n = 0; n <= 67; n++) h(last_##T(a + n % 5, b + n % 3, n)); show(#T " last"); \
  }
X(i8,u32) X(u8,u32) X(i16,u32) X(u16,u32) X(i32,u32) X(u32,u32) X(i64,u64) X(u64,u64)
#undef X
#define X(T, W) run_##T();
int main(void) { X(i8,u32) X(u8,u32) X(i16,u32) X(u16,u32) X(i32,u32) X(u32,u32) X(i64,u64) X(u64,u64) return 0; }
