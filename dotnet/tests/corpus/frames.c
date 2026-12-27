// Large frames, over-aligned locals, arguments on the stack, structs by value, longjmp out of deep calls, many live values.
#include <stdio.h>
#include <string.h>
#include <setjmp.h>
#include <stdlib.h>
typedef struct { long a[3]; } S3; typedef struct { char c[5]; } S5; typedef struct { double x, y; } H2; typedef struct { char c[70000]; } Big;
__attribute__((noinline)) double many(int a, long b, float c, double d, S3 s, H2 h, char e, short f, int g, int i, int j, int k, long l, float m, float n, float o, float p, float q, float r, float t, S5 z, unsigned char u) {
  return a + b * 2 + c * 3 + d * 4 + s.a[2] * 5 + h.y * 6 + e * 7 + f * 8 + g * 9 + i * 10 + j * 11 + k * 12 + l * 13 + m * 14 + n * 15 + o * 16 + p * 17 + q * 18 + r * 19 + t * 20 + z.c[4] * 21 + u * 22; }
__attribute__((noinline)) Big mk(int k) { Big b; memset(&b, k, sizeof b); b.c[69999] = 7; return b; }
__attribute__((noinline)) long deep(int n, volatile char* q) { volatile char buf[200000]; buf[0] = n; buf[199999] = n + 1; buf[33000] = 3; if (n == 0) return q ? *q : 0; return deep(n - 1, buf) + buf[0] + buf[199999] + buf[33000]; }
__attribute__((noinline)) long al(int n) { _Alignas(64) char x[100]; _Alignas(256) int y[3]; char v[n]; memset(v, n, n); memset(x, 1, 100); y[1] = 5; return ((long)x % 64) + ((long)y % 256) + v[n - 1] + x[99] + y[1]; }
static jmp_buf jb; __attribute__((noinline)) void thrower(int k, double d) { if (k == 0) longjmp(jb, 42); thrower(k - 1, d + 1); }
__attribute__((noinline)) long jumps(int n, double a, double b, double c) { long x = n * 3; double y = a * b; int r = setjmp(jb); if (r) return r + x + (long)(y + a + b + c); thrower(5, y); return 0; }
__attribute__((noinline)) long regs(long a, long b, long c, long d, long e, long f, long g, long h) { long s = 0; long p = a * b, q = c * d, r = e * f, t = g * h, u = a ^ h, v = b + g, w = c - f, x = d | e, y = a & g, z = b ^ c, k = d * h, l = e + a, m = f - b; for (int i = 0; i < 5; i++) { s += p ^ q; p += r; q -= t; r ^= u; t += v; u -= w; v ^= x; w += y; x -= z; y ^= k; z += l; k -= m; l ^= a; m += b; } return s + p + q + r + t + u + v + w + x + y + z + k + l + m; }
int main(void) {
  S3 s = {{1, 2, 3}}; H2 h = {1.5, 2.5}; S5 z = {{1, 2, 3, 4, 5}};
  printf("%.3f\n", many(1, 2, 3, 4, s, h, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, z, 200));
  Big b = mk(3); printf("%d %d %ld\n", b.c[0], b.c[69999], deep(8, 0)); printf("%ld %ld\n", al(17), al(33)); printf("%ld\n", jumps(4, 1.5, 2.5, 3.5));
  printf("%ld\n", regs(1, 2, 3, 4, 5, 6, 7, 8)); return 0; }
