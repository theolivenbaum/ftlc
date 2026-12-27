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
static NI void spilled(const float* p) {     // v waits in the frame during the calls
  __m128 v = _mm_loadu_ps(p), r[3]; float x[12];
  r[0] = _MM_PICK_OUT_PS(v, 1); show("spilled"); r[1] = _mm_insert_ps(v, v, 0xD0); show("spilled"); r[2] = _mm_insert_ps(_mm_setzero_ps(), v, 0x8E);
  memcpy(x, r, 48); for (int i = 0; i < 12; i++) h((u64)x[i]);
  float f; _MM_EXTRACT_FLOAT(f, v, 2); h((u64)f); show("spilled");
}
int main(void) { spilled(g + 1); f(g, _mm_set1_ps(55)); f(g + 3, _mm_loadu_ps(g + 4)); show("insertps"); return 0; }
