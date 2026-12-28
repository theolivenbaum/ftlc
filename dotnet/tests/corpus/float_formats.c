
#include <stdio.h>
#include <stdarg.h>
#include <float.h>
#include <math.h>
#include <string.h>
#include <stdlib.h>
_Float16 gh = 1.1f16, ha[3] = {1, 2.5, -0.1f16}; __bf16 gb = 3.14159; __float128 gq = 1.1q, qa[2] = {-3, 1e4000q};
struct S { char c; _Float16 h; __float128 q; } gs = {1, 2.5f16, 3.25q};
static void hx(const void *p, int n) { const unsigned char *b = p; while (n--) printf("%02x", b[n]); puts(""); }
#define H(...) do { __typeof__(__VA_ARGS__) t_ = (__VA_ARGS__); printf("%s %zu ", #__VA_ARGS__, sizeof t_); if (sizeof t_ == 16 && !_Generic(t_, long double: 1, default: 0)) hx(&t_, 16); else if (sizeof t_ == 2) hx(&t_, 2); else printf("%.20Lg\n", (long double)t_); } while (0)
_Float16 addh(_Float16 a, _Float16 b) { return a + b; }
__float128 mulq(__float128 a, double b, __float128 c) { return a * b + c; }
double va(int n, ...) { va_list ap; va_start(ap, n); double s = 0; while (n--) { s += (double)va_arg(ap, __float128); s += (double)va_arg(ap, double); } va_end(ap); return s; }
int main(void) {
  volatile _Float16 a = 1.3f16, b = 7; volatile __float128 q = 1, r = 3; volatile float f = 0.7f; volatile long l = 123456789012345L; volatile unsigned __int128 u = (unsigned __int128)12345 << 90;
  H(gh); H(ha[2]); H(a + b); H(a * b); H(a / b); H(a - b); H(-a); H(a + 1); H(a + f); H((_Float16)f); H((_Float16)l); H((_Float16)1e-7); H(addh(a, 65504)); a += 3; H(a); a++; H(a); H(a < b); H((int)a); H(a == a);
  H(gq); H(q / r); H(q + r); H(q * gq); H(q - gq); H(-q); H(q < r); H((__float128)f); H((__float128)l); H((__float128)u); H((double)(q / r)); H((float)(q / r)); H((long double)(q / r)); H((int)(gq * 10)); H((__float128)1.1L); H((unsigned __int128)(r * 1e20q) == (unsigned __int128)300000000000000000000.0L);
  H(mulq(q, 2.5, gq)); q += 2; H(q); q++; H(q); q /= 7; H(q); H(q ? 1 : 2); H(!q); H(gs.q); H(gs.h); H(1.0f); H(1.0); H(2.0 / 3); H((double)(2.0L / 3)); H(1.0f + 1.0); H((float)gb);
  printf("%g\n", va(2, q, 1.5, gq, 2.5)); H(__builtin_inff128());  H(__builtin_fabsf128(-q)); H(__builtin_copysignf128(q, -1));  H(__FLT16_MAX__); 
  H(__builtin_isnan(q)); H(__builtin_isinf(__builtin_inff128())); H(!!__builtin_signbit(-q)); H(__builtin_nanf128(""));  H(__builtin_nanf128("0x123")); 
  __float128 z = 0; z = -z; H(z); H(0x1.8p-3q); H(0x1.fffp3f16); H(3 > 2.5q ? 4.q : 5); switch ((int)q) { case 0: puts("zero"); } typedef _Complex float tc __attribute__((mode(TC))); tc cq = 1 + 2.i; cq = cq * cq / 3; H(__real__ cq); H(__imag__ cq);
}
