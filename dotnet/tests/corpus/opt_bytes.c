/* Numbers put together from bytes, small calls of the C library, sets of constants, loops copied for a branch. */
#include "common.h"
#include <string.h>
static void hb(const void* p, int n) { for (int i = 0; i < n; i++) h(((const u8*)p)[i]); }
volatile int zero; volatile unsigned char vb[8] = { 1, 2, 3, 4, 5, 6, 7, 8 };
static NI u32 le32(const u8* p) { return p[0] | p[1] << 8 | p[2] << 16 | (u32)p[3] << 24; }
static NI u32 be32(const u8* p) { return (u32)p[0] << 24 | p[1] << 16 | p[2] << 8 | p[3]; }
static NI u64 le64(const u8* p) { u64 r = 0; for (int i = 7; i >= 0; i--) r = r << 8 | p[i]; return r; }
static NI u64 be64(const u8* p) { u64 r = 0; for (int i = 0; i < 8; i++) r = r << 8 | p[i]; return r; }
static NI u64 split(const u8* p) { return (u64)le32(p) | (u64)be32(p + 4) << 32; }
static NI unsigned le16(const u8* p) { return p[0] | p[1] << 8; } static NI unsigned be16(const u8* p) { return p[0] << 8 | p[1]; } static NI int sbe16(const u8* p) { return (short)(p[0] << 8 | p[1]); }
static NI u32 mixed(const u8* p) { return p[0] | p[1] << 8 | p[3] << 16 | (u32)p[2] << 24; }
static NI u32 sgn(const signed char* p) { return p[0] | p[1] << 8 | p[2] << 16 | (u32)p[3] << 24; }
static NI u32 vol(void) { return vb[0] | vb[1] << 8 | vb[2] << 16 | (u32)vb[3] << 24; }
static NI u32 between(u8* p, u8* q) { u32 r = p[0]; *q = 99; return r | p[1] << 8 | p[2] << 16 | (u32)p[3] << 24; }
static NI u64 lost(const u8* p) { return (u64)((u32)p[4] << 28 << 4) << 0 | le32(p); }
static NI void ple32(u8* p, u32 x) { p[0] = x; p[1] = x >> 8; p[2] = x >> 16; p[3] = x >> 24; }
static NI void pbe32(u8* p, u32 x) { p[0] = x >> 24; p[1] = x >> 16; p[2] = x >> 8; p[3] = x; }
static NI void pbe64(u8* p, u64 x) { for (int i = 0; i < 8; i++) p[i] = x >> (56 - 8 * i); }
static NI void ple64(u8* p, u64 x) { for (int i = 0; i < 8; i++) p[i] = x >> 8 * i; }
static NI void pbe16(u8* p, int x) { p[0] = x >> 8; p[1] = x; } static NI void odd(u8* p, u32 x) { p[0] = x; p[1] = x >> 8; p[1] = x >> 16; p[2] = x; p[3] = x >> 24; }
static NI void self(u8* p, u32 x) { p[0] = x; p[1] = x >> 8; x += p[0]; p[2] = x >> 16; p[3] = x >> 24; }
static NI int vowel(int c) { return c == 'a' || c == 'e' || c == 'i' || c == 'o' || c == 'u'; }
static NI int blank(char c) { if (c != ' ' && c != '\t' && c != '\n' && c != '\r') return 5; return c + 1; }
static NI int far(long c) { return c == -3 || c == 0 || c == 60 || c == 1 ? 4 : 7; }
static NI int wide(u32 c) { switch (c) { case 0xfffffff0u: case 0xfffffff3u: case 0xfffffff9u ... 0xfffffffbu: return 1; default: return 2; } }
static NI int swi(int c) { switch (c) { case -5 ... -2: case 0: case 7: return 1; } return 0; }
static NI int phi(int c) { int r = 3; if (c == 1) r = 9; else if (c == 2) r = 9; else if (c == 4) r = 9; return r * c; }
static NI long loop(const int* a, int n, int abs, int* out) { long s = 0; for (int i = 0; i < n; i++) { int x = a[i]; if (abs) x = x < 0 ? -x : x; else out[i] = x; if (n > 5) s += x; s ^= i; } return s; }
static NI int twice(int n, int a, int b) { int r = 0; for (int i = 0; i < n; i++) { if (a > 3) r += i; else r -= i * 2; if (b) { if (r > 10) break; r++; } } return r; }
static inline int again(void* p, int x) { if (p == (void*)1) return 0; if (!p) p = x ? (void*)2 : (void*)1; return p == (void*)1 ? 0 : 1; }
struct S { int a; char b[13]; short c; };
int main(void)
{
    u8 b[32]; for (int i = 0; i < 32; i++) b[i] = 0xf0 + i * 5;
    for (int i = 0; i < 9; i++) { h(le32(b + i)); h(be32(b + i)); h(le64(b + i)); h(be64(b + i)); h(split(b + i)); h(le16(b + i)); h(be16(b + i)); h(sbe16(b + i)); h(mixed(b + i)); h(sgn((signed char*)b + i)); h(lost(b + i)); }
    h(vol()); h(between(b, b + 1)); h(between(b, b)); h(between(b + 3, b + 6)); show("load");
    ple32(b, 0x12345678); pbe32(b + 5, 0x9abcdef0); pbe64(b + 9, 0x123456789abcdef0); ple64(b + 18, 0xfedcba9876543210); pbe16(b + 27, -2); hb(b, 32); odd(b + 1, 0x11223344); self(b + 6, 0xfffefdfc); hb(b, 32); show("store");
    int n = 0; for (int c = -300; c < 300; c++) { n += vowel(c) + blank(c) * 2 + swi(c) * 3 + phi(c); h(far(c)); h(wide(c)); h(vowel(c * 256 + 'a')); } printf("%d %d %d\n", n, far(1L << 32), far((1L << 32) + 60)); show("sets");
    int a[10], o[10] = { 0 }; for (int i = 0; i < 10; i++) a[i] = i % 3 ? -i * 1000 : i;
    for (int m = 0; m <= 10; m += 5) { printf("%ld ", loop(a, m, 1, o)); printf("%ld ", loop(a, m, 0, o)); printf("%d %d %d %d\n", twice(m, 4, 1), twice(m, 1, 1), twice(m, 4, 0), twice(m, 0, 0)); } hb(o, sizeof o);
    char t[80]; memset(t, 0, 80); memset(t + 1, 0x5a, 11); memset(t + 20, zero + 7, 3); memset(t + 30, -1, 8); memcpy(t + 40, "0123456789", 11); memcpy(t + 60, t + 40, 3); memmove(t + 41, t + 40, 8); memmove(t + 43, t + 40, 16); memmove(t + 2, t, 4); hb(t, 80);
    struct S s, u; memset(&s, 0, sizeof s); s.a = 5; memcpy(&u, &s, sizeof u); u.b[12] = 3; hb(&u, sizeof u); hb(&s, sizeof s); float f = -1.5f; int fi; memcpy(&fi, &f, 4); double d; long l = 0x3ff8000000000000; memcpy(&d, &l, 8); printf("%x %g ", fi, d); show("mem");
    char x[20] = "abcdefgh"; char y[20] = "abcdefgh";
    for (int k = 0; k < 12; k++) { x[k] ^= 1; printf("%d%d%d%d%d%d%d%d ", !memcmp(x, y, 1), !memcmp(x, y, 2), memcmp(x, y, 4) != 0, memcmp(x, y, 5) == 0, !memcmp(x, y, 7), !memcmp(x, y, 8), !memcmp(x, y, 11), !memcmp(x, y, 16)); x[k] ^= 1; }
    y[2] = 'x'; printf("%d %d %d\n", memcmp(x, y, 8) < 0, memcmp(y, x, 3) > 0, memcmp(x + 1, x, 1) > 0);
    static const char str[8] = "abc\0de"; printf("%d %d %d %d %d\n", (int)strlen("hello" + 1), (int)strlen(str), (int)strlen(str + 4), strlen(x + zero) == 0, !strlen(x + 9));
    int ag = 0; for (int k = 0; k < 2; k++) ag = ag * 2 + again(0, k), ag = ag * 2 + again((void*)1, k), ag = ag * 2 + again((void*)2, k), ag = ag * 2 + again(y, k); printf("%d\n", ag);
    return 0;
}
