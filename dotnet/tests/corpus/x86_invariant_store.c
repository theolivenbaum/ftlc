// flags: -march=haswell
// Loops that store one vector again and again, or parts of it; a gather whose base is a sum.
#include <immintrin.h>
#include "common.h"
static u8 buf[4096] __attribute__((aligned(32)));
static NI void out(const char* n) { for (int k = 0; k < 4096; k += 8) { u64 x; memcpy(&x, buf + k, 8); h(x); } show(n); memset(buf, 0, sizeof buf); }
static NI void fill(__m128i* d, __m128i v, int n) { for (int i = 0; i < n; i++) d[i] = v; }
static NI void fill256(__m256i* d, __m256i v, int n) { for (int i = 0; i < n; i++) _mm256_storeu_si256(d + i, v); }
static NI void low(u64* d, __m128i v, int n) { for (int i = 0; i < n; i++) _mm_storel_epi64((__m128i*)(d + i), v); }
static NI void four(u64* d, __m128i v) { _mm_storel_epi64((__m128i*)d, v); _mm_storel_epi64((__m128i*)(d + 1), v); _mm_storel_epi64((__m128i*)(d + 2), v); _mm_storel_epi64((__m128i*)(d + 3), v); }
static NI void lane(int* d, __m128i v, int n) { for (int i = 0; i < n; i++) d[i] = _mm_cvtsi128_si32(v) + _mm_extract_epi32(v, 2); }
static NI long until(const int* d, __m128i v, int n) { for (int i = 0; i < n; i++) if (d[i] == _mm_extract_epi32(v, 1)) return i; return -1; }
static NI void gather(__m256d* d, const double* p, __m128i x, int n) { for (int i = 0; i < n; i++) d[i] = _mm256_i32gather_pd(p + i * 4, x, 8); }
int main(void) {
  __m128i v = _mm_setr_epi32(0x01020304, 0x11121314, 0x21222324, 0x31323334);
  fill((__m128i*)buf, v, 77); out("16 bytes"); fill256((__m256i*)(buf + 3), _mm256_setr_epi64x(1, 2, 3, 4), 33); out("32 bytes");
  low((u64*)buf, v, 99); out("low halves"); four((u64*)(buf + 8), v); out("four"); lane((int*)buf, v, 99); ((int*)buf)[99] = 0x11121314; h((u64)until((int*)buf, v, 300)); out("lanes");
  static double g[200]; for (int i = 0; i < 200; i++) g[i] = i * 1.5;
  gather((__m256d*)buf, g, _mm_setr_epi32(3, 0, 7, 1), 40); out("gather");
  return 0;
}
