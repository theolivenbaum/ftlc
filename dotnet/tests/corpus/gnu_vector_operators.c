// GNU vectors of every element type and of 8 to 64 bytes: each operator, against GCC and Clang.
#include <stdio.h>
#include <string.h>
static unsigned long long h = 1469598103934665603ull, seed = 1;
static unsigned long long rnd(void) { seed = seed * 6364136223846793005ull + 1442695040888963407ull; return seed >> 11 ^ seed << 40; }
static void add(const void *p, int n) { const unsigned char *c = p; while (n--) h = (h ^ *c++) * 1099511628211ull; }
#define INTS(T, U, S, N) \
typedef T T##N __attribute__((vector_size(N))); \
__attribute__((noinline)) T##N T##N##ops(T##N a, T##N b, T##N c, T s, int k) { \
  T##N r = a + b; r ^= a - c; r += a * b; r ^= -b; r += ~c; r = (a & b) | (r ^ c); r -= s; r = s + r * (T##N){3, 5}; r = 7 ^ r; \
  __typeof__(a < b) m = a < b, q = a >= c; r += (T##N)(m & 5) + (T##N)(b == c) + (T##N)(a != b) + (T##N)(b > c) + (T##N)(b <= a); \
  T##N z = c & (S - 1); r += a << z; r ^= b >> z; r += a << k; r ^= b >> k; \
  r = r / (c | 1) + r % (b | 1); \
  return r; } \
static void T##N##run(void) { h = 1469598103934665603ull; for (int i = 0; i < 50; i++) { T##N a, b, c, v; T e[N / sizeof(T)]; for (int j = 0; j < N / (int)sizeof(T); j++) { \
    a[j] = rnd() >> (i & 7) >> 57 << (i & 3), b[j] = i % 5 == 0 ? a[j] : (T)rnd() >> 3, c[j] = i % 7 == 0 ? (T)0 : (T)(rnd() & 63); } \
  v = T##N##ops(a, b, c, (T)rnd() & 31, i % S); memcpy(e, &v, N); add(&v, N); e[N / sizeof(T) - 1] ^= v[0]; add(e, N); } printf(#T " " #N " %llx\n", h); }
#define FLOATS(T, I, N) \
typedef T T##N __attribute__((vector_size(N))); typedef I T##N##i __attribute__((vector_size(N))); \
__attribute__((noinline)) T##N T##N##ops(T##N a, T##N b, T##N c, T s, T##N##i *m) { \
  T##N r = a * b + c; r = r - s; r /= 2 + b * b; r = -r; r += a * (T)0.5; *m = (a < b) + 2 * (a <= b) - (b > c) + (a == c) + 3 * (b != a) - 5 * (a >= c); return r; } \
static void T##N##run(void) { h = 1469598103934665603ull; for (int i = 0; i < 50; i++) { T##N a, b, c, v; T##N##i m; for (int j = 0; j < N / (int)sizeof(T); j++) { \
    a[j] = (int)rnd() * (T)0.125, b[j] = i % 5 == 0 ? a[j] : (short)rnd(), c[j] = i % 7 == 0 ? -(T)0 : (T)(rnd() & 63); if (i % 11 == 3 && j == 1) a[j] = (T)__builtin_nan(""); } \
  v = T##N##ops(a, b, c, (T)(rnd() & 31), &m); for (int j = 0; j < N / (int)sizeof(T); j++) if (v[j] != v[j]) v[j] = 77; add(&v, N); add(&m, N); } printf(#T " " #N " %llx\n", h); }
typedef unsigned char uc; typedef signed char sc; typedef unsigned short us; typedef unsigned int ui; typedef unsigned long ul;
INTS(uc, uc, 8, 8)
INTS(sc, uc, 8, 8)
INTS(us, us, 16, 8)
INTS(short, us, 16, 8)
INTS(ui, ui, 32, 8)
INTS(int, ui, 32, 8)
INTS(ul, ul, 64, 8)
INTS(long, ul, 64, 8)
FLOATS(float, int, 8)
INTS(uc, uc, 8, 16)
INTS(sc, uc, 8, 16)
INTS(us, us, 16, 16)
INTS(short, us, 16, 16)
INTS(ui, ui, 32, 16)
INTS(int, ui, 32, 16)
INTS(ul, ul, 64, 16)
INTS(long, ul, 64, 16)
FLOATS(float, int, 16)
FLOATS(double, long, 16)
INTS(uc, uc, 8, 32)
INTS(sc, uc, 8, 32)
INTS(us, us, 16, 32)
INTS(short, us, 16, 32)
INTS(ui, ui, 32, 32)
INTS(int, ui, 32, 32)
INTS(ul, ul, 64, 32)
INTS(long, ul, 64, 32)
FLOATS(float, int, 32)
FLOATS(double, long, 32)
INTS(uc, uc, 8, 64)
INTS(sc, uc, 8, 64)
INTS(us, us, 16, 64)
INTS(short, us, 16, 64)
INTS(ui, ui, 32, 64)
INTS(int, ui, 32, 64)
INTS(ul, ul, 64, 64)
INTS(long, ul, 64, 64)
FLOATS(float, int, 64)
FLOATS(double, long, 64)
int main(void) {
  uc8run(); sc8run(); us8run(); short8run(); ui8run(); int8run();
  ul8run(); long8run(); float8run(); uc16run(); sc16run(); us16run();
  short16run(); ui16run(); int16run(); ul16run(); long16run(); float16run();
  double16run(); uc32run(); sc32run(); us32run(); short32run(); ui32run();
  int32run(); ul32run(); long32run(); float32run(); double32run(); uc64run();
  sc64run(); us64run(); short64run(); ui64run(); int64run(); ul64run();
  long64run(); float64run(); double64run();
}
