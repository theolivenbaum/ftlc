// Long sums and products, in another order: what a loop carries comes last, constants once, sums of compares stay.
#include <stdio.h>
#include <stdint.h>
#define NI __attribute__((noinline))
NI uint32_t md(uint32_t a, const uint32_t *x, int n) { uint32_t b = 1, c = 2, d = 3; for (int i = 0; i < n; i++) { uint32_t t = d ^ x[i & 7]; d = c; c = b; b = a + (b & c) + x[i & 15] + t + 0x5a827999u; a = t; } return a + b * 3 + c * 5 + d * 7; }
NI uint64_t prod(const uint64_t *x, int n) { uint64_t p = 1; for (int i = 0; i + 4 <= n; i += 4) p = p * x[i] * x[i + 1] * x[i + 2] * x[i + 3]; return p; }
NI uint64_t hash(const uint8_t *s, int n) { uint64_t h = 7; for (int i = 0; i < n; i++) h = h + s[i] + (uint64_t)i * 31 + (h ^ 5); return h; }
NI int cnt(const int *x, int n) { int c = 0; for (int i = 0; i < n; i++) c = c + (x[i] > 3) + (x[i] == 5) + i; return c; }
NI long poly(long x, long y, long z, long w) { return x * y * z * w * (x + 1) * (y - 1) + x + y + z + w + 17; }
NI unsigned xs(unsigned a, unsigned b, const unsigned *p) { return p[0] * p[1] ^ a ^ b ^ p[2] ^ p[3] ^ 99u; }
NI long two(const long *x, int n) { long a = 1, b = 2; for (int i = 0; i < n; i++) { long t = a + b + x[i & 7] + x[i & 3]; a = b + t + i + 3; b = t; } return a ^ b; }
int main(void) {
  uint32_t x[16]; uint64_t y[16]; uint8_t s[16]; int k[16]; long l[16];
  for (int i = 0; i < 16; i++) x[i] = i * 0x1234567u, y[i] = i * 977 + 1 | 1, s[i] = i * 17, k[i] = i % 7, l[i] = i * i - 50;
  uint64_t h = 0; for (int r = 0; r < 2000; r += 16) h += md(r, x, 16) + prod(y, 16) + hash(s, 16) + cnt(k, 16) + two(l, 16);
  printf("%lx %ld %u %x %lx %lx %d %ld\n", h, poly(3, 4, 5, 6), xs(1, 2, x + 2), md(1, x, 100), prod(y, 16), hash(s, 16), cnt(k, 16), two(l, 16));
}
