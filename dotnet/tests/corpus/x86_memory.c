// flags: -march=haswell
// Intrinsics that take addresses: unaligned and partial loads and stores, masks, gathers, streams; and loops over them.
#include <immintrin.h>
#include "common.h"
static unsigned char src[256] __attribute__((aligned(32))), dst[256] __attribute__((aligned(32)));
static NI void out(const char* n) { for (int k = 0; k < 256; k += 8) { u64 x; memcpy(&x, dst + k, 8); h(x); } show(n); memset(dst, 0x5A, sizeof dst); }
static NI void loads(void) {
  for (int o = 0; o < 9; o++) {
    __m128i a = _mm_loadl_epi64((const __m128i*)(src + o)), b = _mm_lddqu_si128((const __m128i*)(src + 2 * o));
    _mm_storeu_si128((__m128i*)(dst + 1), _mm_add_epi8(a, b));
    _mm_storel_epi64((__m128i*)(dst + 33), b);
    __m128d d = _mm_loadh_pd(_mm_load_sd((const double*)(src + 8 * o)), (const double*)(src + 64));
    _mm_storeu_pd((double*)(dst + 64), _mm_loadl_pd(d, (const double*)(src + 40)));
    _mm_storeh_pd((double*)(dst + 88), d); _mm_storel_pd((double*)(dst + 96), d);
    __m128 f = _mm_load_ss((const float*)(src + 4 * o)); f = _mm_loadh_pi(f, (const __m64*)(src + 8)); f = _mm_loadl_pi(f, (const __m64*)(src + 16));
    _mm_storeu_ps((float*)(dst + 104), f); _mm_storeh_pi((__m64*)(dst + 121), f); _mm_storel_pi((__m64*)(dst + 129), f); _mm_store_ss((float*)(dst + 141), f);
    _mm256_storeu_si256((__m256i*)(dst + 160), _mm256_broadcastsi128_si256(_mm_load_si128((const __m128i*)(src + 16 * o))));
    _mm256_storeu_ps((float*)(dst + 200), _mm256_broadcast_ss((const float*)(src + 4 * o)));
    out("loads");
    _mm_store_si128((__m128i*)dst, _mm_loadu_si128((const __m128i*)(src + o)));
    _mm_stream_si128((__m128i*)(dst + 16), a); _mm256_stream_si256((__m256i*)(dst + 32), _mm256_load_si256((const __m256i*)(src + 32)));
    _mm256_storeu2_m128i((__m128i*)(dst + 70), (__m128i*)(dst + 90), _mm256_loadu2_m128i((const __m128i*)(src + o), (const __m128i*)(src + 3)));
    _mm_store_ps1((float*)(dst + 112), _mm_load_ps1((const float*)(src + o * 4))); _mm_storer_ps((float*)(dst + 128), _mm_loadr_ps((const float*)(src + 16)));
    _mm_stream_si32((int*)(dst + 148), o * 77); _mm_sfence();
    out("aligned");
  }
}
static NI void masks(void) {
  for (int m = 0; m < 256; m++) {
    __m256i bits = _mm256_setr_epi32(1, 2, 4, 8, 16, 32, 64, 128), mask = _mm256_cmpeq_epi32(_mm256_and_si256(_mm256_set1_epi32(m), bits), bits);
    __m256i v = _mm256_maskload_epi32((const int*)(src + m % 9), mask);
    _mm256_maskstore_epi32((int*)(dst + m % 7), _mm256_slli_epi32(mask, 1), v);
    _mm256_maskstore_ps((float*)(dst + 64), mask, _mm256_maskload_ps((const float*)(src + 64), mask));
    __m256i q = _mm256_cvtepi32_epi64(_mm256_castsi256_si128(mask));
    _mm256_maskstore_epi64((long long*)(dst + 100), q, _mm256_maskload_epi64((const long long*)(src + 32), q));
    _mm_maskstore_pd((double*)(dst + 140), _mm256_castsi256_si128(q), _mm_maskload_pd((const double*)(src + 48), _mm256_castsi256_si128(q)));
    _mm_maskmoveu_si128(_mm256_castsi256_si128(v), _mm256_castsi256_si128(mask), (char*)(dst + 180));
    if (m % 32 == 31) out("masks");
  }
}
static NI void gathers(const int* t, const long long* q) {
  for (int o = 0; o < 6; o++) {
    __m256i i8 = _mm256_setr_epi32(o, 7, 3, 1 + o, 0, 9, 11, o * 2), i4 = _mm256_setr_epi64x(o, 5, 2, 7 - o);
    __m128i x = _mm256_castsi256_si128(i8), y = _mm256_castsi256_si128(i4);
    __m256i m = _mm256_setr_epi32(-1, 0, -1, -1, 0, 0, -1, o - 3);
    _mm256_storeu_si256((__m256i*)dst, _mm256_i32gather_epi32(t, i8, 4));
    _mm256_storeu_si256((__m256i*)(dst + 32), _mm256_mask_i32gather_epi32(i8, t, i8, m, 4));
    _mm256_storeu_si256((__m256i*)(dst + 64), _mm256_i32gather_epi64(q, x, 8));
    _mm256_storeu_si256((__m256i*)(dst + 96), _mm256_i64gather_epi64(q, i4, 8));
    _mm_storeu_si128((__m128i*)(dst + 128), _mm256_i64gather_epi32(t, i4, 4));
    _mm_storeu_si128((__m128i*)(dst + 144), _mm_i64gather_epi32(t, y, 2));
    _mm_storeu_si128((__m128i*)(dst + 160), _mm_i32gather_epi64(q, x, 1));
    _mm_storeu_si128((__m128i*)(dst + 176), _mm_i32gather_epi32(t, x, 4));
    _mm256_storeu_pd((double*)(dst + 192), _mm256_mask_i32gather_pd(_mm256_set1_pd(1.5), (const double*)q, x, _mm256_castsi256_pd(_mm256_setr_epi64x(-1, 0, o - 2, -1)), 8));
    _mm256_storeu_ps((float*)(dst + 224), _mm256_i32gather_ps((const float*)t, i8, 4));
    out("gathers");
  }
}
static NI u64 crc(const unsigned char* p, int n) {
  u64 c = 0xffffffff; int k = 0;
  for (; k + 8 <= n; k += 8) { u64 x; memcpy(&x, p + k, 8); c = _mm_crc32_u64(c, x); }
  for (; k < n; k++) c = _mm_crc32_u8((unsigned)c, p[k]);
  return ~c & 0xffffffff;
}
static NI int find(const unsigned char* p, int n, unsigned char c) {
  __m256i w = _mm256_set1_epi8((char)c); int k = 0;
  for (; k + 32 <= n; k += 32) { unsigned m = (unsigned)_mm256_movemask_epi8(_mm256_cmpeq_epi8(_mm256_loadu_si256((const __m256i*)(p + k)), w)); if (m) return k + (int)_tzcnt_u32(m); }
  for (; k < n; k++) if (p[k] == c) return k;
  return -1;
}
static NI double dot(const double* a, const double* b, int n) {
  __m256d s = _mm256_setzero_pd(); int k = 0;
  for (; k + 4 <= n; k += 4) s = _mm256_fmadd_pd(_mm256_loadu_pd(a + k), _mm256_loadu_pd(b + k), s);
  __m128d l = _mm_add_pd(_mm256_castpd256_pd128(s), _mm256_extractf128_pd(s, 1));
  double r = _mm_cvtsd_f64(_mm_hadd_pd(l, l)); for (; k < n; k++) r += a[k] * b[k];
  return r;
}
// Many vectors live at once, a call in between, and each kind of operand spilled.
static NI __m256i mix(__m256i a, __m128i b, int n) {
  __m256i v[20]; for (int k = 0; k < 20; k++) v[k] = _mm256_add_epi32(a, _mm256_set1_epi32(k * n));
  __m256i r = a; for (int k = 0; k < n; k++) { h((u64)_mm256_extract_epi64(r, 2)); r = _mm256_xor_si256(_mm256_shuffle_epi8(r, v[k % 20]), _mm256_sll_epi32(v[(k + 7) % 20], b)); r = _mm256_blendv_epi8(r, v[(k * 3) % 20], v[(k + 1) % 20]); }
  return r;
}
int main(void) {
  static int t[64]; static long long q[64]; static double a[70], b[70];
  for (int k = 0; k < 256; k++) src[k] = (unsigned char)(k * 73 ^ k >> 2); memset(dst, 0x5A, 256);
  for (int k = 0; k < 64; k++) { t[k] = k * 0x01234567; q[k] = k * 0x0123456789abcdefll; }
  for (int k = 0; k < 70; k++) { a[k] = k - 11; b[k] = 3 * k % 17; }
  loads(); masks(); gathers(t, q);
  for (int k = 0; k < 60; k++) { h(crc(src + k, k * 3)); h((u64)find(src + k, 190 - k, src[k * 4])); hd(dot(a + k % 3, b, k)); } show("loops");
  _mm256_storeu_si256((__m256i*)dst, mix(_mm256_loadu_si256((const __m256i*)src), _mm_cvtsi32_si128(3), 30)); out("mix");
  unsigned save = _mm_getcsr(); _MM_SET_ROUNDING_MODE(_MM_ROUND_UP); volatile float x = 1.25f; int up = _mm_cvtss_si32(_mm_set_ss(x)); _mm_setcsr(save);
  printf("%d %d\n", up, _mm_cvtss_si32(_mm_set_ss(x)));
  unsigned long long hi, lo = _mulx_u64(0x123456789abcdef1, 0xfedcba9876543210, &hi); printf("%llx %llx\n", hi, lo);
  unsigned char c = _addcarry_u64(1, ~0ul, 0, &lo); printf("%d %llx\n", c, lo);
  return 0;
}
