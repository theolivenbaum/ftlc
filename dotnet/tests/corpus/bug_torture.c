// What GCC's torture tests found: calls through cast pointers, a goto back before a variable-length array, side effects in the
// arguments of __builtin_expect and va_end, push_macro, [[gnu::packed]], alignment of functions, distinct enums.
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
static void nothing(void) {} static void add(int* p, long n) { *p += (int)n; }
static void* volatile keep;
static int back(void) { int n = 0; lab:; int x[n % 1000 + 1]; x[0] = 1; x[n % 1000] = 2; keep = x; if (++n < 300000) goto lab; return n; }
static int into(int k) { int n = 0; if (k) { inner:; int y[100 + n % 7]; y[99] = n; keep = y; n += y[99] - n + 1; if (n < 300000) goto inner; } for (int i = 0; i < 100000; i++) { { int z[200]; { int w[i % 300 + 1]; w[0] = i; keep = w; if (i % 3) goto next; z[0] = w[0]; n += z[0] & 1; } } next:; } return n; }
static int expect(int z) { if (__builtin_expect(keep ? z == 77 : 0, z++)) return 7; return z; }
static int ends(int n, ...) { va_list a[2], *p = a; va_start(*p, n); int s = va_arg(*p, int); va_end(*p++); va_start(*p, n); s += va_arg(*p, int); va_end(*p++); return s + (int)(p - a) * 100; }
#define M 2
#pragma push_macro("M")
#undef M
#define M 1
static int one = M;
#pragma pop_macro("M")
struct [[gnu::packed]] P { char c; int i; }; struct Q { char c; [[gnu::aligned(16)]] int i; }; enum A { A1 }; enum B { B1 };
__attribute__((aligned(256))) static int aligned(void) { return 5; }
int main(void) {
  ((long (*)(void))nothing)(); int v = 1; ((int (*)(int*, long))add)(&v, 4); printf("%d\n", v); printf("%d %d %d\n", back(), into(1), into(0)); printf("%d %d\n", expect(10), ends(1, 21, 5)); printf("%d %d\n", one, M);
  printf("%d %d %d\n", (int)sizeof(struct P), (int)sizeof(struct Q), (int)((unsigned long)aligned % 256) + aligned()); printf("%d %d\n", __builtin_types_compatible_p(enum A, enum B), __builtin_types_compatible_p(enum A, enum A)); return 0; }
