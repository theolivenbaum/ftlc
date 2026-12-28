// Switches: dense, sparse, ranges, fall through, nested, 64-bit, negative, in loops, without default.
#include "common.h"
static NI int dense(int x) { switch (x) { case 0: return 10; case 1: return 21; case 2: return 5; case 3: return 99; case 4: return -4; case 5: return 7; case 7: return 70; case 8: return 1; default: return -1; } }
static NI int sparse(int x) { switch (x) { case -2147483647 - 1: return 1; case -1000: return 2; case -1: return 3; case 0: return 4; case 17: return 5; case 1000: return 6; case 1001: return 7; case 65536: return 8; case 2147483647: return 9; } return 0; }
static NI int range(unsigned char c) { switch (c) { case 'a' ... 'z': return 1; case 'A' ... 'Z': return 2; case '0' ... '9': return 3; case ' ': case '\t': case '\n': return 4; case 200 ... 255: return 5; default: return 0; } }
static NI long wide(long x) { switch (x) { case 1L << 40: return 1; case (1L << 40) + 1: return 2; case -(1L << 50): return 3; case 5: return 4; case 0x7fffffffffffffffL: return 5; } return x & 1; }
static NI int uns(unsigned x) { switch (x) { case 0xffffffffu: return 1; case 0xfffffffeu: return 2; case 0x80000000u: return 3; case 0: return 4; case 1: return 5; case 0x7fffffffu: return 6; default: return 7; } }
static NI int fall(int x) { int r = 0; switch (x) { case 5: r += 1; case 4: r += 10; case 3: r += 100; break; case 2: r = 7; default: r += 1000; case 9: r += 5; } return r; }
static NI int duff(const char* s, int n) { int r = 0, k = (n + 7) / 8; if (!n) return 0; switch (n % 8) { case 0: do { r = r * 31 + *s++; case 7: r = r * 31 + *s++; case 6: r = r * 31 + *s++; case 5: r = r * 31 + *s++; case 4: r = r * 31 + *s++; case 3: r = r * 31 + *s++; case 2: r = r * 31 + *s++; case 1: r = r * 31 + *s++; } while (--k > 0); } return r; }
static NI int vm(const u8* p) { int a = 0, b = 1, n = 0; for (;;) { if (++n > 1000) return -1; switch (*p++) { case 0: return a * 1000 + b; case 1: a++; break; case 2: b += a; break; case 3: { int t = a; a = b; b = t; } continue; case 4: if (a < 50) p -= *p; else p++; break; case 5: a -= b; break; case 6: switch (a & 3) { case 0: b++; break; case 1: b--; break; default: a ^= 1; } break; default: a = 7; } } }
enum E { X = -3, Y, Z, W = 40 }; static NI const char* name(enum E e) { switch (e) { case X: return "X"; case Y: return "Y"; case Z: return "Z"; case W: return "W"; } return "?"; }
static NI int same(int x) { int r = 1; switch (x) { case 1: case 3: case 5: case 7: r = 2; break; case 2: case 4: case 6: r = 3; break; case 100 ... 200: r = 4; break; case 201: r = 4; } return r; } static NI int none(int x) { switch (x) { } switch (x) { default: x++; } switch (x) { case 3: x = 9; } return x; }
static NI int i8sw(i8 x) { switch (x) { case -128: return 1; case -1: return 2; case 0: return 3; case 127: return 4; default: return 5; } }
int main(void) {
  for (int i = -5; i < 300; i++) { h((u64)dense(i)); h((u64)sparse(i)); h((u64)range((u8)i)); h((u64)wide(i)); h((u64)uns((u32)i)); h((u64)fall(i)); h((u64)same(i)); h((u64)none(i)); h((u64)i8sw((i8)i)); } show("small");
  int V[] = {-2147483647 - 1, -2147483647, -1000, -999, 1000, 1001, 1002, 65535, 65536, 65537, 2147483646, 2147483647}; for (int i = 0; i < LEN(V); i++) { h((u64)sparse(V[i])); h((u64)uns((u32)V[i])); h((u64)dense(V[i])); } show("edges");
  long L[] = {1L << 40, (1L << 40) + 1, (1L << 40) + 2, -(1L << 50), 5, 5 + (1L << 32), 0x7fffffffffffffffL}; for (int i = 0; i < LEN(L); i++) h((u64)wide(L[i])); show("wide");
  for (int n = 0; n < 40; n++) h((u64)duff("The quick brown fox jumps over the lazy dog", n)); show("duff"); u8 c[] = {1, 1, 2, 3, 2, 4, 5, 6, 6, 5, 3, 1, 9, 2, 6, 0}; printf("%d %s%s%s%s%s\n", vm(c), name(X), name(Y), name(Z), name(W), name((enum E)9)); return 0;
}
