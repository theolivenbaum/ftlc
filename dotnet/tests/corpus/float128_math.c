#include <stdio.h>
#include <stdlib.h>
#include <stdarg.h>
typedef __float128 Q;
Q sinf128(Q); Q expf128(Q); Q logf128(Q); Q powf128(Q, Q); Q fmaf128(Q, Q, Q); Q floorf128(Q); Q atan2f128(Q, Q); Q hypotf128(Q, Q); Q fmodf128(Q, Q); Q cbrtf128(Q);
int strfromf128(char *, size_t, const char *, Q);
static void show(Q x) { char s[80]; strfromf128(s, 80, "%.33g", x); puts(s); }
static Q sum(int n, ...) { va_list a; va_start(a, n); Q s = 0; while (n--) s += va_arg(a, Q); va_end(a); return s; }
volatile Q v = 2;
int main(void) {
  show(sinf128(v)); show(expf128(v)); show(logf128(v)); show(powf128(v, 0.5q)); show(fmaf128(v, v, 1)); show(floorf128(v * 1.3q)); show(atan2f128(v, 3)); show(hypotf128(v, 3)); show(fmodf128(7, v)); show(cbrtf128(v));
  show(sum(3, v, (Q)0.1q, v / 3)); show((Q)3.5L); show((Q)12345678901234567890ull); show(-v); show(__builtin_copysignf128(3, -v)); show(__builtin_fabsf128(-v));
  printf("%d %d %d %d\n", __builtin_isnan(v / 0 - v / 0), v == 2, v / 0 > 1e4000q, 1 / (-v * 0) < 0);
}
