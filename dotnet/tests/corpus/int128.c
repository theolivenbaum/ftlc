// 128-bit integers.
#include "common.h"
static NI i128 mul(i128 a, i128 b) { return (i128)((u128)a * (u128)b); } static NI i128 dv(i128 a, i128 b) { return a / b; } static NI i128 rm(i128 a, i128 b) { return a % b; }
static NI u128 udv(u128 a, u128 b) { return a / b; } static NI u128 urm(u128 a, u128 b) { return a % b; } static NI i128 sar(i128 a, int n) { return a >> n; } static NI u128 shr(u128 a, int n) { return a >> n; }
static NI u128 shl(u128 a, int n) { return a << n; } static NI int cmp(i128 a, i128 b) { return (a < b) | (a <= b) << 1 | (a > b) << 2 | (a >= b) << 3 | (a == b) << 4 | (a != b) << 5; }
static NI int ucmp(u128 a, u128 b) { return (a < b) | (a <= b) << 1 | (a > b) << 2 | (a >= b) << 3; } static NI u64 mulhi(u64 a, u64 b) { return (u64)((u128)a * b >> 64); } static NI i64 mulhis(i64 a, i64 b) { return (i64)((i128)a * b >> 64); }
static NI u128 k10(u128 a) { return a / 10; } static NI u128 r10(u128 a) { return a % 1000000007; } static NI u128 sh7(u128 a) { return a << 7 ^ a >> 65 ^ a >> 64 ^ a << 64; }
static NI u128 pass(int a, u128 b, int c, i128 d, u64 e, u128 f, u64 g, u128 i) { return (u128)a + b * 3 + (u128)c + (u128)d + e + f + g + i; }
static void print(u128 v) { char b[48]; int n = 47; b[n] = 0; do b[--n] = (char)('0' + (int)(v % 10)); while (v /= 10); puts(b + n); }
int main(void) {
  u64 W[] = {0, 1, 2, 3, 10, 0xffffffff, 0x100000000, 0x7fffffffffffffff, 0x8000000000000000, 0xffffffffffffffff, 0x123456789abcdef0};
  for (int i = 0; i < LEN(W); i++) for (int j = 0; j < LEN(W); j++) for (int k = 0; k < LEN(W); k += 2) for (int l = 0; l < LEN(W); l++) {
    i128 a = (i128)((u128)W[i] << 64 | W[j]), b = (i128)((u128)W[k] << 64 | W[l]);
    hq((u128)mul(a, b)); hq((u128)a + (u128)b); hq((u128)a - (u128)b); hq((u128)a & (u128)b); hq((u128)a | (u128)b); hq((u128)a ^ (u128)b); h((u64)cmp(a, b)); h((u64)ucmp((u128)a, (u128)b));
    if (b != 0) { hq(udv((u128)a, (u128)b)); hq(urm((u128)a, (u128)b)); if (b != -1) { hq((u128)dv(a, b)); hq((u128)rm(a, b)); } }
    int n = (int)((W[l] ^ (u64)i * 13) & 127); hq((u128)sar(a, n)); hq(shr((u128)a, n)); hq(shl((u128)a, n)); hq(-(u128)a); hq(~(u128)a); hq(k10((u128)a)); hq(r10((u128)a)); hq(sh7((u128)a)); h(mulhi(W[i], W[l])); h((u64)mulhis((i64)W[j], (i64)W[l]));
    hq(pass(i, (u128)a, j, b, W[i], (u128)b, W[j], (u128)a)); }
  show("int128");
  u128 f = 1; for (int i = 1; i <= 34; i++) { f *= (u128)i; print(f); }
  i128 x = -5; x *= 1000000007; x += 3; x <<= 0; x -= 1; x++; --x; x /= 3; x %= 1000003; printf("%ld\n", (long)x); return 0;
}
