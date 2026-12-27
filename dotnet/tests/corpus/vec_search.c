// Loops that search: what they return for every start and place of the hit, and that they touch no page after it.
#include <sys/mman.h>
#include "common.h"
#define F(T, cmp) \
  static NI long find_##T(const T* a, int n, T v) { for (int i = 0; i < n; i++) if (a[i] == v) return i; return -1; } \
  static NI const T* end_##T(const T* p, const T* e, T v) { while (p != e && *p != v) p++; return p; } \
  static NI long zero_##T(const T* s) { long n = 0; while (s[n]) n++; return n; } \
  static NI unsigned over_##T(const T* s, unsigned n, T v) { unsigned i = 0; for (; i < n; i++) if (s[i] cmp v) break; return i; } \
  static NI long same_##T(const T* a, const T* b, long n) { for (long i = 0; i < n; i++) if (a[i] != b[i]) return i; return n; } \
  static NI long either_##T(const T* p, T x, T y) { const T* s = p; while (*p && *p != x && *p != y) ++p; return p - s; } \
  static NI long steps_##T(const T* a, long n, T v, long* at) { long k = 100, i; for (i = 2; i <= n; i++, k += 3) if (a[i - 2] == v) { *at = i; return k; } *at = i; return -k; } \
  static void t_##T(char* page) { T w[300]; \
    for (int o = 0; o < 34; o++) for (int d = 0; d < 150; d += 1 + (o * 7 + d) % 5) { \
      for (int k = 0; k < 300; k++) w[k] = 1; \
      w[o + d] = 5; long at; h((u64)find_##T(w + o, 200, 5)); h((u64)find_##T(w + o, d, 5)); h((u64)(end_##T(w + o, w + o + d + 9, 5) - w)); h((u64)(end_##T(w + o, w + o + d, 5) - w)); \
      h(over_##T(w + o, 160, 1)); h((u64)either_##T(w + o, 3, 5)); h((u64)steps_##T(w + o, d + o, 5, &at)); h((u64)at); \
      h((u64)same_##T(w + o, w + 299 - 250, 250 - o)); w[o + d] = 0; h((u64)zero_##T(w + o)); h((u64)either_##T(w + o, 3, 5)); } \
    /* up to the last byte of the page */ \
    T* e = (T*)(page + 4096); for (T* p = (T*)page; p < e; p++) *p = 1; T* b = e - 300; e[-1] = 0; \
    for (int o = 0; o < 290; o += 3) { h((u64)zero_##T(b + o)); h((u64)either_##T(b + o, 9, 7)); h((u64)find_##T(b + o, 1000, 0)); for (int k = 0; k < 300; k++) w[k] = 1; h((u64)same_##T(w + o % 9, b + o, 999)); h((u64)same_##T(b + o, w + o % 9, 999)); } \
    show(#T); }
F(u8, >) F(i8, >) F(u16, >) F(i16, >) F(i32, >) F(u32, >) F(i64, >) F(u64, >) F(float, >) F(double, >)
static NI long digits(const char* s) { const char* p = s; while (*p >= '0' && *p <= '9') p++; return p - s; }
static NI long space(const u8* s) { long i = 0; for (; s[i]; i++) if (s[i] <= 32) break; return i; }
static NI long bit(const u32* s, u32 m) { long i = 0; while (!(s[i] & 64)) i++; return i + m; }
static NI int upto(const float* f, int n) { int i; for (i = 0; i < n; i++) if (!(f[i] < 3)) break; return i; }
static NI u32 wraps(const u8* s, u32 from) { u32 i = from; while (s[(u8)i] != 9) i++; return i; }
int main(void) {
#ifdef __APPLE__   // larger pages
  static char mem[4096]; char* page = mem;
#else
  char* page = mmap(0, 8192, PROT_READ | PROT_WRITE, MAP_PRIVATE | MAP_ANONYMOUS, -1, 0); mprotect(page + 4096, 4096, PROT_NONE);
#endif
  t_u8(page); t_i8(page); t_u16(page); t_i16(page); t_i32(page); t_u32(page); t_i64(page); t_u64(page); t_float(page); t_double(page);
  static char s[400]; static u32 u[400]; static float f[400];
  for (int o = 0; o < 40; o++) for (int d = 0; d < 200; d += 7) {
    for (int k = 0; k < 400; k++) s[k] = (char)('0' + k % 10), u[k] = (u32)k & 63, f[k] = -1;
    s[o + d] = (char)(d * 3 + o); if (s[o + d] >= '0' && s[o + d] <= '9') s[o + d] = '/'; u[o + d] = 65; f[o + d] = d & 1 ? 3 : __builtin_nanf("");
    h((u64)digits(s + o)); h((u64)space((u8*)s + o)); h((u64)bit(u + o, 3)); h((u64)upto(f + o, 300)); h((u64)upto(f + o, d)); }
  show("conditions"); u8 b[256] = {0}; b[7] = 9; h(wraps(b, 8)); h(wraps(b, 4294967290u)); show("wraps");
  return 0;
}
