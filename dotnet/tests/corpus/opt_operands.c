/* Instructions with operands in memory, flags of the instruction before, extensions that cost nothing. */
#include "common.h"
volatile int one = 1, m1 = -1; volatile long big = 0x123456789abcdef0;
static u8 b8[4]; static u16 b16[4]; static int b32[4]; static long b64[4];
static NI void upd(int i, int x) { b8[i] += x; b8[i + 1] &= x; b16[i] |= x; b16[i + 1] ^= 0x1234; b32[i] -= x; b32[i + 1] = -b32[i + 1]; b64[i] = ~b64[i]; b64[i + 1] += 0x12345678; b32[2] <<= 3; b8[3] = -b8[3]; b16[3] -= 300; b64[3] += x; }
static NI int flags(int a, int b) { int r = 0; int s = a + b; if (s < 0) r |= 1; int d = (int)((unsigned)a - b); if (d < 0) r |= 2; if (d > 0) r |= 4; int n = a & b; if (n < 0) r |= 8; if (n > 0) r |= 16; int x = a ^ b; if (x <= 0) r |= 32; unsigned t = (unsigned)a << 1; if ((int)t >= 0) r |= 64; if ((int)-(unsigned)a > 0) r |= 128; return r; }
static NI int wraps(unsigned a, unsigned b) { int d = (int)(a + b); if (d > 0) return 1; if (d < 0) return 2; return 3; }
static NI int wraps2(unsigned a, unsigned b) { int d = (int)(a - b); return d >= 0 ? 5 : 6; }
static NI long bits(long x, long y) { return (x & -x) + (x & (x - 1)) * 3 + (~x & y) * 5 + (x & ~y) * 7; }
static NI unsigned bits32(unsigned x, unsigned y) { return (x & -x) + (x & (x - 1)) * 3 + (~x & y) * 5 + (y & ~x) * 7; }
static NI int count(unsigned long x) { int n = 0; while (x) { x &= x - 1; n++; } return n; }
static NI unsigned long ext(unsigned a, unsigned b) { unsigned long r = a + b; r = r * 3 + (a - b); return r + (unsigned)(r >> 7); }
static NI unsigned long arg(unsigned long x) { unsigned a = x; unsigned long y = a; return y + 1; }
static unsigned long wide(unsigned long x) { return x; }
static NI unsigned long call(int k) { unsigned a = wide(big); unsigned v = 0; for (int i = 0; i < k; i++) v = i & 1 ? a : v + 1; return (unsigned long)v + a; }
static NI int trunc(long x, long *p) { int a = x; long b = x >> 8; *p = b; return a + (int)b + (int)(x * 3); }
static NI int tests(int a, const int *p) { int r = 0; if (a & 0x80) r |= 1; if (a & 0x8000) r |= 2; if (!(a & *p)) r |= 4; if (*p & 1) r |= 8; if ((a & 0x80000000) == 0) r |= 16; if ((a & *p) < 0) r |= 32; if ((a & 0xF0) > 0) r |= 64; return r; }
static NI int sel(int a, int b) { int z = a & b; return (z ? 0 : a) + (z < 0 ? 0 : b) + (a - b == 0 ? 0 : 9); }
static NI int press(int a, int b, int c, int d, int e, int f) { int g = a, i = b, j = c, k = d, l = e, m = f, n = a ^ b, o = b ^ c, p = c ^ d, q = d ^ e, r = e ^ f, s = a + f; for (int t = 0; t < 50; t++) { g += i; i ^= j; j -= k; k |= l; l += m & 7; m ^= n; n += o; o ^= p; p -= q; q ^= r; r += s & 15; s ^= g; g &= 0xffff; i &= 0xffff; j &= 0xffff; n &= 0xffff; p &= 0xffff; } return g + i + j + k + l + m + n + o + p + q + r + s; }
int main(void)
{
    for (int i = 0; i < 4; i++) b8[i] = 200 + i, b16[i] = 65000 + i, b32[i] = i * 77777 + 1, b64[i] = i * 0x100000001l;
    for (int k = 0; k < 3; k++) { upd(k & 1, k * 1000 - 700); for (int i = 0; i < 4; i++) h(b8[i]), h(b16[i]), h(b32[i]), h(b64[i]); show("update"); }
    int v[] = { 0, 1, -1, INT_MAX / 2, INT_MIN / 2, 5, -7, 0x8080, 1 << 30 };
    for (int i = 0; i < LEN(v); i++) for (int j = 0; j < LEN(v); j++) { h(flags(v[i], v[j])); h(wraps(v[i] * 3u, v[j] * 2u)); h(wraps2(v[i] * 2u, v[j] * 3u)); h(bits(v[i], v[j])); h(bits32(v[i], v[j])); h(ext(v[i], v[j])); h(tests(v[i], v + j)); h(sel(v[i], v[j] / 2)); h(press(i, j, 3, v[i] & 99, 5, 6)); }
    show("values");
    printf("%d %d %d\n", count(big), count(0), count(-1ul));
    printf("%lx %lx %lx %lx\n", arg(big), arg(-1ul), call(3), call(4));
    long w; int t = trunc(big, &w); printf("%x %lx %x\n", t, w, wraps(0x7fffffff, one));
    return 0;
}
