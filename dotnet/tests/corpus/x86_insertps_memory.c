// flags: -march=haswell
// The element that insertps takes is one of a register's; from memory it reads the first.
#include <immintrin.h>
#include "common.h"
static float g[8] = {1, 2, 3, 4, 5, 6, 7, 8};
static NI void f(const float* p, __m128 a) {
  float r[4];
#define T(n) _mm_storeu_ps(r, _mm_insert_ps(a, _mm_loadu_ps(p), n)); for (int i = 0; i < 4; i++) h((u64)r[i]);
  T(0x00) T(0x41) T(0x90) T(0xE9) T(0x70) T(0xFC)
}
int main(void) { f(g, _mm_set1_ps(55)); f(g + 3, _mm_loadu_ps(g + 4)); show("insertps"); return 0; }
