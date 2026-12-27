// A load that is the same in every iteration, at an offset from a pointer, may be overwritten by the loop: the vector loop
// read the wrong address for it, and with one byte.
#include "common.h"
#define F(T) \
  static NI void x_##T(T* a, const T* b, long n) { for (long i = 0; i < n; i++) a[i] ^= b[3]; } \
  static NI void r_##T(T* a, int n) { for (int i = n; i-- > 0;) a[100 - i] = a[7] | a[i + 4]; } \
  static NI long s_##T(const T* b, T* a, unsigned n) { long s = 0; for (unsigned i = 0; i < n; i++) { s += (long)b[i] * b[5]; a[i] = b[0]; } return s; } \
  static void t_##T(void) { T w[300]; \
    for (int o = 0; o < 40; o++) { for (int k = 0; k < 300; k++) w[k] = (T)(k * 7919 + 13); x_##T(w + 61, w + 40 + o, 24 + o); r_##T(w + 150, 40 + o); h((u64)s_##T(w + 20 + o, w + 40, 33 + o)); for (int k = 0; k < 300; k++) h((u64)w[k]); } show(#T); }
F(u8) F(i8) F(u16) F(i16) F(u32) F(i32) F(u64) F(i64)
int main(void) { t_u8(); t_i8(); t_u16(); t_i16(); t_u32(); t_i32(); t_u64(); t_i64(); return 0; }
