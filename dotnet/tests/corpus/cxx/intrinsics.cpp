// flags: -mavx2
// The vectors of <immintrin.h> in C++: distinct types to overload on, with operators.
#include <immintrin.h>
#include <cstdio>
#include <vector>

int kind(__m128i) { return 1; }
int kind(__m256i) { return 2; }
int kind(__m128) { return 3; }
int kind(__m256d) { return 4; }

template <class T> struct Name { static constexpr int n = 0; };
template <> struct Name<__m256i> { static constexpr int n = 1; };
template <> struct Name<__m256> { static constexpr int n = 2; };

int main() {
  __m256i a = _mm256_setr_epi32(1, 2, 3, 4, 5, 6, 7, 8), b = _mm256_set1_epi32(6);
  int out[8];
  _mm256_storeu_si256((__m256i*)out, (a & b) | _mm256_slli_epi32(a ^ b, 8));
  for (int x : out) std::printf("%d ", x);
  std::printf("\n%d %d %d %d\n", kind(_mm256_castsi256_si128(a)), kind(a), kind(_mm_set1_ps(1)), kind(_mm256_set1_pd(2)));
  std::printf("%d %d %d\n", Name<__m256i>::n, Name<__m256>::n, Name<int>::n);
  __m256 f = _mm256_set1_ps(1.5f), g = _mm256_cmp_ps(f, _mm256_set1_ps(2), _CMP_LT_OQ);
  std::printf("%d %g\n", _mm256_movemask_ps(g), _mm_cvtss_f32(_mm256_castps256_ps128(_mm256_add_ps(f, f))));
}
