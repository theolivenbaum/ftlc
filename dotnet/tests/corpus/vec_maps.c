// Element-wise loops that are done with vectors: every type, every length up to 67, several alignments.
#include "common.h"
#define N 240
#define X(T, W) \
  static NI void add_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)((W)x[i] + (W)y[i]); } } \
  static NI void subk_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)((W)k - (W)x[i]); } } \
  static NI void mul_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)((W)x[i] * (W)y[i]); } } \
  static NI void neg_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)-(W)x[i]; } } \
  static NI void logic_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)((x[i] & y[i]) | (~x[i] ^ k)); } } \
  static NI void shr_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)(x[i] >> 3); } } \
  static NI void shl_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)((W)x[i] << 2); } } \
  static NI void shv_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)(x[i] >> (y[i] & 7)); } } \
  static NI void shu_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)(x[i] >> (n & 7)); } } \
  static NI void min_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i] < y[i] ? x[i] : y[i]; } } \
  static NI void max_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i] > y[i] ? x[i] : y[i]; } } \
  static NI void abs_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)(x[i] < 0 ? -(W)x[i] : (W)x[i]); } } \
  static NI void diff_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)(x[i] > y[i] ? (W)x[i] - (W)y[i] : (W)y[i] - (W)x[i]); } } \
  static NI void avg_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)(((W)x[i] + (W)y[i] + 1) >> 1); } } \
  static NI void clamp_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i] < 10 ? 10 : x[i] > 90 ? 90 : x[i]; } } \
  static NI void cond_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { if (x[i] < y[i]) r[i] = x[i]; } } \
  static NI void cond2_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { if (x[i] < y[i] && x[i] != k) r[i] = (T)((W)x[i] + 1); else r[i] = k; } } \
  static NI void eq_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i] == y[i]; } } \
  static NI void cmpk_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (x[i] > k) + (y[i] <= k); } } \
  static NI void copy_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i]; } } \
  static NI void fill_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = k; } } \
  static NI void iota_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)((W)i * 3 + (W)k); } } \
  static NI void rev_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[n - 1 - i]; } } \
  static NI void even_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[2 * i]; } } \
  static NI void odd_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)((W)x[2 * i] - (W)x[2 * i + 1]); } } \
  static NI void put2_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[2 * i] = x[i]; r[2 * i + 1] = y[i]; } } \
  static NI void stride_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = x[i * 3]; } } \
  static NI void sten_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)((W)x[i] + (W)x[i + 1] + (W)x[i + 2]); } } \
  static NI void div_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)(x[i] / 7); } } \
  static NI void rem_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)(x[i] % 10); } } \
  static NI void divs_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)(x[i] / 8); } } \
  static NI void inplace_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { r[i] = (T)((W)r[i] * 5 + 1); } } \
  static NI void three_##T(T* restrict r, const T* x, const T* y, int n, T k) { for (int i = 0; i < n; i++) { if (x[i] < 20) r[i] = 1; else if (y[i] < 40) r[i] = 2; else r[i] = x[i]; } } \
  static T a_##T[N], b_##T[N], c_##T[N]; static void set_##T(void) { for (int i = 0; i < N; i++) { a_##T[i] = (T)(i * 2654435761u >> 7); b_##T[i] = (T)(i * 91 % 127 * (i % 5 - 2)); c_##T[i] = (T)i; if (i % 11 == 3) b_##T[i] = a_##T[i]; if (i % 37 == 5) a_##T[i] = (T)((u64)1 << (sizeof(T) * 8 - 1)); if (i % 41 == 6) b_##T[i] = (T)-1; } } \
  static void run_##T(void) { \
    for (int n = 0; n <= 67; n++) { set_##T(); add_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " add"); \
    for (int n = 0; n <= 67; n++) { set_##T(); subk_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " subk"); \
    for (int n = 0; n <= 67; n++) { set_##T(); mul_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " mul"); \
    for (int n = 0; n <= 67; n++) { set_##T(); neg_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " neg"); \
    for (int n = 0; n <= 67; n++) { set_##T(); logic_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " logic"); \
    for (int n = 0; n <= 67; n++) { set_##T(); shr_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " shr"); \
    for (int n = 0; n <= 67; n++) { set_##T(); shl_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " shl"); \
    for (int n = 0; n <= 67; n++) { set_##T(); shv_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " shv"); \
    for (int n = 0; n <= 67; n++) { set_##T(); shu_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " shu"); \
    for (int n = 0; n <= 67; n++) { set_##T(); min_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " min"); \
    for (int n = 0; n <= 67; n++) { set_##T(); max_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " max"); \
    for (int n = 0; n <= 67; n++) { set_##T(); abs_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " abs"); \
    for (int n = 0; n <= 67; n++) { set_##T(); diff_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " diff"); \
    for (int n = 0; n <= 67; n++) { set_##T(); avg_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " avg"); \
    for (int n = 0; n <= 67; n++) { set_##T(); clamp_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " clamp"); \
    for (int n = 0; n <= 67; n++) { set_##T(); cond_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " cond"); \
    for (int n = 0; n <= 67; n++) { set_##T(); cond2_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " cond2"); \
    for (int n = 0; n <= 67; n++) { set_##T(); eq_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " eq"); \
    for (int n = 0; n <= 67; n++) { set_##T(); cmpk_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " cmpk"); \
    for (int n = 0; n <= 67; n++) { set_##T(); copy_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " copy"); \
    for (int n = 0; n <= 67; n++) { set_##T(); fill_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " fill"); \
    for (int n = 0; n <= 67; n++) { set_##T(); iota_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " iota"); \
    for (int n = 0; n <= 67; n++) { set_##T(); rev_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " rev"); \
    for (int n = 0; n <= 67; n++) { set_##T(); even_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " even"); \
    for (int n = 0; n <= 67; n++) { set_##T(); odd_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " odd"); \
    for (int n = 0; n <= 67; n++) { set_##T(); put2_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " put2"); \
    for (int n = 0; n <= 67; n++) { set_##T(); stride_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " stride"); \
    for (int n = 0; n <= 67; n++) { set_##T(); sten_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " sten"); \
    for (int n = 0; n <= 67; n++) { set_##T(); div_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " div"); \
    for (int n = 0; n <= 67; n++) { set_##T(); rem_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " rem"); \
    for (int n = 0; n <= 67; n++) { set_##T(); divs_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " divs"); \
    for (int n = 0; n <= 67; n++) { set_##T(); inplace_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " inplace"); \
    for (int n = 0; n <= 67; n++) { set_##T(); three_##T(c_##T + n % 5, a_##T + n % 3, b_##T + n % 7, n, (T)(n * 5 - 100)); for (int i = 0; i < N; i++) h((u64)c_##T[i]); } show(#T " three"); \
  }
X(i8,u32) X(u8,u32) X(i16,u32) X(u16,u32) X(i32,u32) X(u32,u32) X(i64,u64) X(u64,u64)
#undef X
#define X(T, W) run_##T();
int main(void) { X(i8,u32) X(u8,u32) X(i16,u32) X(u16,u32) X(i32,u32) X(u32,u32) X(i64,u64) X(u64,u64) return 0; }
