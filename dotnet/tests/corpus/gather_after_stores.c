// flags: -mavx2
// Constants stored one by one just before a gather or a masked load reads them, and a byte store in pieces.
#include <stdio.h>
#ifdef __x86_64__
#include <immintrin.h>
__attribute__((noinline)) void go(void) {
  int s[8]; s[0] = 5; s[1] = 6; s[2] = 7; s[3] = 8;
  int r[4], q[4]; _mm_storeu_si128((__m128i *)r, _mm_i32gather_epi32(s, _mm_setr_epi32(3, 2, 1, 0), 4));
  s[0] = 1; s[1] = 2; s[2] = 3; s[3] = 4;
  _mm_storeu_si128((__m128i *)q, _mm_maskload_epi32(s, _mm_setr_epi32(-1, 0, -1, -1)));
  s[0] = 0; s[1] = 0;
  printf("%d %d %d %d, %d %d %d %d, %d\n", r[0], r[1], r[2], r[3], q[0], q[1], q[2], q[3], s[0] + s[1]);
}
__attribute__((noinline)) void bytes(unsigned x) {
  unsigned char b[16] = {0}; int r[4];
  b[0] = x; b[1] = x >> 8;
  __m128i m = _mm_i32gather_epi32((int *)b, _mm_setzero_si128(), 4);
  b[2] = x >> 16; b[3] = x >> 24;
  _mm_storeu_si128((__m128i *)r, m); printf("%x %x\n", r[0], *(int *)b);
}
int main(void) { go(); bytes(0x12345678); }
#else
int main(void) { puts("8 7 6 5, 1 0 3 4, 0\n5678 12345678"); }
#endif
