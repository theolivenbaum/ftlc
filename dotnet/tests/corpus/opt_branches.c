/* Branches decided by earlier ones, ways that skip a branch, switches in loops. */
#include "common.h"
volatile int zero;
static NI int ranges(int x, unsigned u) { int r = 0; if (x > 10) { if (x > 5) r |= 1; if (x < 0) r |= 2; if (x == 10) r |= 4; if ((unsigned)x > 10) r |= 8; if (x != 11) { if (x >= 12) r |= 16; } } else if (x >= 10) { r += x; } else { if (x < 10) r |= 32; } if (u < 5) { if ((int)u < 0) r |= 64; if (u <= 4) r |= 128; if ((int)u < 5) r |= 256; } else if (u == 4) r |= 512; if (u > 0x80000000u) { if ((int)u < 0) r |= 1024; if ((int)u == INT_MIN) r |= 2048; } return r; }
static NI int orders(int a, int b, unsigned c, unsigned d) { int r = 0; if (a < b) { if (a <= b) r |= 1; if (a == b) r |= 2; if (b > a) r |= 4; if (b <= a) r |= 8; if ((unsigned)a < (unsigned)b) r |= 16; } else if (a > b) { if (a != b) r |= 32; } else { if (a == b) r |= 64; if ((unsigned)a >= (unsigned)b) r |= 128; } if (c <= d) { if (c > d) r |= 256; if (c == d) r |= 512; if ((int)c <= (int)d) r |= 1024; } return r; }
static NI long limits(long x) { int r = 0; if (x < LONG_MIN + 1) r |= 1; if (x > LONG_MAX - 1) r |= 2; if (x <= LONG_MIN) r |= 4; else if (x > LONG_MIN) r |= 8; if ((unsigned long)x > ULONG_MAX - 1) { r |= 16; if (x == -1) r |= 32; } if ((unsigned long)x < 1) { if (x) r |= 64; } if (x != LONG_MIN) if (x - 1 < x) r |= 128; return r; }
static NI int counter(int n) { int bad = 0; for (int i = 0; i < n; i++) { if (i < 0) bad++; if (i >= n) bad++; if (i >= 0 && i < n) bad += 2; } for (int i = n; i > 0; i--) if (i > n) bad += 100; for (unsigned i = n; i-- > 0;) if (i > (unsigned)n) bad += 1000; return bad; }
static NI int state(const char* s) { int st = 0, n = 0; for (; *s; s++) { switch (st) { case 0: if (*s == 'a') st = 1; else st = 2; break; case 1: n++; if (*s == 'b') st = 3; break; case 2: n += 10; st = *s == 'a' ? 1 : 0; break; default: n += 100; st = 0; } } return n * 10 + st; }
static NI int flag(int a, int b, int* p) { int ok = 0; if (a > 3) { ok = 1; *p += a; } if (b > 3) *p += b; else ok = 0; if (ok) *p *= 2; int e = ok ? b : a; if (!ok && a == 2) e++; if (a == 7) e += a; return e; }
static NI int andor(int a, int b, int c) { if ((a && b) || (b && c) || (a == 5 && c == 6)) return a + 1; if (a || (b != 0) != (c != 0)) return b + 2; return c + 3; }
static NI unsigned long vm(const u8* p, int n) { unsigned long a = 1, b = 2, t[4] = { 5, 6, 7, 8 }; int i = 0, sp = 0; while (n-- > 0) { switch (p[i++]) { case 0: a += b; break; case 1: b ^= a >> 3; break; case 2: a *= 5; break; case 3: b -= a; if (b & 1) break; a++; break; case 4: { unsigned long x = a; a = b; b = x; break; } case 5: t[sp++ & 3] = a; break; case 6: a ^= t[--sp & 3]; break; case 7: i = 0; if (a & 4) return b; break; default: return a ^ b; } } return a * 3 + b; }
static NI unsigned long vm2(const u8* p) { unsigned long a = 1, b = 2; for (;;) { switch (*p++) { case 1: a += b; continue; case 2: b ^= a; continue; case 3: a *= 5; continue; case 4: b -= a; continue; case 5: a = a << 7 | a >> 57; continue; case 6: b += 11; continue; default: break; } break; } return a ^ b; }
static NI int fp(double x, double y) { int r = 0; if (x < y) { if (x >= y) r |= 1; if (y > x) r |= 2; } else { if (x >= y) r |= 4; if (x != x || y != y) r |= 8; } if (!(x == y)) { if (x != y) r |= 16; } else if (x == y) r |= 32; return r; }
static NI int uswitch(unsigned x) { switch (x) { case 0x80000001u ... 0x80000005u: return (int)x < 0 ? 1 : 2; case 7: return x == 7 ? 3 : 4; case 9: case 12: return x > 8 ? x < 13 ? 5 : 6 : 7; default: return x == 7 ? 8 : 9; } }
static NI int nested(int* a, int n, int* found) { *found = 0; for (int i = 0; i < n && !*found; i++) for (int j = i + 1; j < n; j++) if (a[i] == a[j]) { *found = 1; return i * 100 + j; } return -1; }
int main(void)
{
    int v[] = { INT_MIN, INT_MIN + 1, -7, -1, 0, 1, 2, 3, 4, 5, 6, 7, 9, 10, 11, 12, 13, INT_MAX - 1, INT_MAX, (int)0x80000003 };
    int acc = 0;
    for (int i = 0; i < LEN(v); i++) { h(uswitch(v[i])); for (int j = 0; j < LEN(v); j++) { h(ranges(v[i], v[j])); h(orders(v[i], v[j], v[j], v[i])); h(flag(v[i] & 7, v[j] & 7, &acc)); acc &= 0xffff; h(andor(v[i] & 7, v[j] & 1, (i + j) & 7)); } }
    show("ints");
    long w[] = { LONG_MIN, LONG_MIN + 1, -1, 0, 1, LONG_MAX - 1, LONG_MAX };
    for (int i = 0; i < LEN(w); i++) printf("%ld ", limits(w[i]));
    printf("\n%d %d %d\n", counter(zero), counter(5), counter(zero - 3));
    printf("%d %d %d %d\n", state(""), state("abab"), state("xxaabbccab"), state("aaaaabx"));
    u8 code[] = { 0, 1, 2, 5, 3, 4, 0, 6, 5, 5, 2, 6, 1, 7 };
    for (int n = 0; n < 60; n++) h(vm(code, n));
    code[13] = 9; h(vm(code, 100)); show("vm");
    u8 c2[] = { 1, 2, 3, 4, 1, 5, 2, 6, 6, 6, 5, 4, 3, 2, 1, 0 }; for (int i = 0; i < 16; i++) h(vm2(c2 + i)); show("vm2");
    double d[] = { 0.0, -0.0, 1, -1, __builtin_nan(""), __builtin_inf() };
    for (int i = 0; i < 6; i++) for (int j = 0; j < 6; j++) h(fp(d[i], d[j])); show("floats");
    int f; printf("%d ", nested(v, LEN(v), &f)); printf("%d ", f); v[4] = 13; printf("%d ", nested(v, LEN(v), &f)); printf("%d\n", f);
    return 0;
}
