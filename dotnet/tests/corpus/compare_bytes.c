// Bytes and shorts compared where they are in memory: signed and unsigned, constants at the ends of their ranges and
// outside, tests of bits, stores between the load and the comparison, two operands from memory, volatile ones.
#include <stdio.h>
#include <string.h>

struct S { unsigned char u; signed char s; unsigned short w; short h; int i; long l; _Bool b; };
#define F __attribute__((noinline))
#define CMP(n, m, op, c) F int n(struct S *p, int *q) { if (p->m op c) { *q += 3; return 7; } *q ^= 5; return 1; }
CMP(u0, u, <, 200) CMP(u1, u, >, 127) CMP(u2, u, >=, 255) CMP(u3, u, ==, 128) CMP(u4, u, !=, 256) CMP(u5, u, >, -1) CMP(u6, u, <, 128u)
CMP(s0, s, <, 0) CMP(s1, s, >, -128) CMP(s2, s, <=, 127) CMP(s3, s, ==, 200) CMP(s4, s, <, 5u) CMP(s5, s, >, -2) CMP(s6, s, >, 4294967290u)
CMP(w0, w, <, 100) CMP(w1, w, >, 200) CMP(w2, w, ==, 65535) CMP(w3, w, >=, 127) CMP(h0, h, <, -5) CMP(h1, h, ==, -1) CMP(h2, h, >, 1000) CMP(h3, h, <, 100u)
CMP(t0, u, & 0x81 &&, 1) CMP(t1, s, & 0x80 &&, 1) CMP(t2, s, & 0x180 &&, 1) CMP(t3, w, & 0x100 &&, 1) CMP(t4, h, & 0x40 &&, 1) CMP(t5, i, & 0x10000 &&, 1)
CMP(t6, l, & 0x100000000 &&, 1) CMP(t7, l, & 0x7fffffff &&, 1) CMP(t8, i, & 0x80000000 &&, 1) CMP(b0, b, , ) CMP(b1, b, ==, 0) CMP(l0, i, , ) CMP(l1, l, , )
F int two(struct S *p, struct S *q) { return (p->u < q->u) + 2 * (p->s < q->s) + 4 * (p->w <= q->w) + 8 * (p->h > q->h) + 16 * (p->u == q->u) + 32 * (p->u < q->s) + 64 * (p->w == q->h); }
F int two2(struct S *p, struct S *q) { int r = 0; if (p->u < q->u) r++; if (p->s > q->s) r += 2; if (p->h <= q->h) r += 4; if (p->w > q->w) r += 8; if (p->i & q->i) r += 16; if (p->l & q->l) r += 32; return r; }
F int between(struct S *p, unsigned char *a) { unsigned char o = p->u; *a = 9; if (o == 200) return 1; return p->u == 9 ? 2 : 3; }
F int vol(volatile unsigned char *p) { int n = 0; if (*p) n++; if (*p > 3) n += 2; if (*p & 8) n += 4; return n; }
F int same(unsigned char *p) { return *p < *p; }
F size_t len(const char *s) { const char *p = s; while (*p) p++; return p - s; }
F int cmp(const char *a, const char *b) { while (*a && *a == *b) a++, b++; return *(unsigned char *)a - *(unsigned char *)b; }

int main(void) {
    static int (*const all[])(struct S *, int *) = { u0, u1, u2, u3, u4, u5, u6, s0, s1, s2, s3, s4, s5, s6, w0, w1, w2, w3, h0, h1, h2, h3,
        t0, t1, t2, t3, t4, t5, t6, t7, t8, b0, b1, l0, l1 };
    static const int v[] = { 0, 1, 5, 99, 126, 127, 128, 129, 200, 255, 256, 1000, 32767, 32768, 65535, -2, -5, 65536, 0x7fffffff, -0x7fffffff - 1 };
    struct S x[20];
    for (int k = 0; k < 20; k++) x[k] = (struct S){ v[k], v[k], v[k], v[k], v[k], v[k] * (k & 1 ? 1L << 32 : 1L), v[k] & 1 };
    for (unsigned f = 0; f < sizeof all / sizeof *all; f++) {
        int q = 0; unsigned long bits = 0;
        for (int k = 0; k < 20; k++) bits = bits * 3 + all[f](x + k, &q);
        printf("%d %lx %d\n", f, bits, q);
    }
    for (int k = 0; k < 20; k++) printf("%d %d %d;", two(x + k, x + (k * 7 + 3) % 20), two2(x + k, x + (k * 3 + 1) % 20), vol(&x[k].u));
    struct S y = { 200 }, z = { 3 };
    int r1 = between(&y, &y.u), r2 = between(&z, &z.u);
    printf("\n%d %d", r1, y.u);
    printf(" %d %d %d %zu %d %d %d\n", r2, z.u, same(&z.u), len("hello"), cmp("abc", "abd"), cmp("\xff", "a"), cmp("", ""));
}
