// Both arms of an if store to the same place: one store where they meet, and vectors from the loop.
#include "common.h"
#define F(T) static NI void f_##T(T* d, const T* a, int n) { for (int i = 0; i < n; i++) if (a[i] > 9) d[i] = 1; else d[i] = a[i] + 1; } \
  static NI void g_##T(T* d, const T* a, T* e, int n) { for (int i = 0; i < n; i++) { if (a[i] & 1) { d[i] = a[i]; e[i + 1] = 3; } else { e[i + 1] = d[i]; d[i] = 0; } } } \
  static NI void k_##T(T* d, T* o, int n) { for (int i = 0; i < n; i++) { if (d[i] < 5) { d[i] = 2; *o = d[i + 1]; } else { d[i] = *o; *o = d[i + 2]; } } } \
  static NI void l_##T(T* d, int n) { int i = 0; d[i] = 7; while (++i < n) { d[i - 1] += 3; d[i] = d[i - 1] ^ i; } } \
  static void t_##T(void) { for (int n = 0; n < 70; n++) { T w[300]; for (int k = 0; k < 300; k++) w[k] = (T)(k * 37 % 23); \
    f_##T(w + n, w + 20, n); g_##T(w + 100, w + 90 + n % 20, w + 80 + n, n); k_##T(w + 150, w + 150 + n / 2, n); l_##T(w + 220, n + 1); for (int k = 0; k < 300; k++) h((u64)w[k]); } show(#T); }
F(u8) F(i8) F(i16) F(u16) F(i32) F(u64)
int main(void) { t_u8(); t_i8(); t_i16(); t_u16(); t_i32(); t_u64(); return 0; }
