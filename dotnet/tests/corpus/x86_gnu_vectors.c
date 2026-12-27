// The vectors of the intrinsics are GNU vectors: operators, subscripts, casts and initializers.
#include <immintrin.h>
#include <stdio.h>
typedef int v4si __attribute__((vector_size(16)));
typedef float v4sf __attribute__((vector_size(16)));
static __m128i table[2] = {{1, 2}, {3, 4}};
static __m128 scale = {1, 2, 3, 4};
__attribute__((noinline)) __m128 mad(__m128 a, __m128 b, __m128 c) { return a * b + c; }
__attribute__((noinline)) __m128i twice(__m128i a) { return a + a; }
__attribute__((noinline)) float sum(__m128 a) { return a[0] + a[1] + a[2] + a[3]; }
__attribute__((noinline)) v4si less(__m128 a, __m128 b) { return a < b; }
__attribute__((noinline)) __m128 blend(__m128 a, __m128 b) { v4si m = (v4si)_mm_cmplt_ps(a, b); return (__m128)((m & (v4si)a) | (~m & (v4si)b)); }
int main(void) {
  __m128 a = _mm_setr_ps(1, 5, 3, 7), b = _mm_set1_ps(4), c = mad(a, b, scale);
  printf("%g %g %g %g %g\n", c[0], c[1], c[2], c[3], sum(c));
  c += (__m128){1}; c[2] = -1; c = -c; printf("%g %g %g %g\n", c[0], c[1], c[2], c[3]);
  __m128i i = twice(table[1]) ^ table[0]; i[1] -= 1; printf("%lld %lld\n", (long long)i[0], (long long)_mm_unpackhi_epi64(i, i)[0]);
  v4si l = less(a, b); printf("%d %d %d %d %d\n", l[0], l[1], l[2], l[3], _mm_movemask_ps((__m128)l));
  __m128 m = blend(a, b); printf("%g %g %g %g\n", m[0], m[1], m[2], m[3]);
  v4sf f = _mm_add_ps((v4sf){1, 2, 3, 4}, a); v4si k = (v4si)_mm_add_epi32((__m128i)l, _mm_set1_epi32(3)); printf("%g %g %d %d\n", f[0], f[3], k[0], k[1]);
  __m128d d = _mm_set1_pd(2) / (__m128d){4, 8}; printf("%g %g %zu\n", d[0], d[1], sizeof d);
  long long u[3] = {7, 8, 9}; __m128i w = _mm_loadu_si128((__m128i_u *)(u + 1)); w >>= 1; printf("%lld %lld\n", (long long)w[0], (long long)w[1]);
}
