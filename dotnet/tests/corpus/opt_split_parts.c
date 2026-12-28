// Locals read and written as wholes and in parts: the parts become values. Signs, floats, holes, unions, partial overlaps
// (which stay in memory), copies between two of them, small structs as arguments and results.
#include <stdio.h>
#include <string.h>
#define N __attribute__((noinline))
struct P { int a, b; }; struct Q { short a, b; int c; }; struct R { void *p; int n; }; struct B { signed char a, b, c, d, e, f, g, h; };
struct F { float x, y; }; struct M { int i; float f; }; struct U3 { unsigned char a; unsigned short b; int c; };
N struct P swap(struct P x) { struct P y = { x.b, x.a }; return y; }
N struct P addp(struct P x, struct P y) { x.a += y.a; x.b -= y.b; return x; }
N struct Q shorts(struct Q x) { x.a++; x.b = -x.b; x.c ^= x.a; return x; }
N struct B bytes(struct B x) { signed char t = x.a; x.a = x.h; x.h = t; x.d += x.e; return x; }
N struct F floats(struct F x) { struct F r = { x.y * 2, x.x + 1 }; return r; }
N struct M mixed(struct M m, int n) { while (n-- > 0) { m.i += 3; m.f *= 0.5f; } return m; }
N struct U3 holes(struct U3 x) { x.b += x.a; x.c -= x.b; return x; }
N long whole(int a, int b) { struct P p = { a, b }; long l; memcpy(&l, &p, 8); return l; }
N double todouble(unsigned a, unsigned b) { unsigned w[2] = { a, b }; double d; memcpy(&d, w, 8); return d; }
N int parts(double d) { int w[2]; memcpy(w, &d, 8); return w[0] ^ w[1]; }
N int signs(long l) { union { long l; int i[2]; short s[4]; signed char c[8]; } u; u.l = l; return u.i[1] / 3 + u.s[1] + u.s[3]; }
N int schars(int l) { union { int l; short s[2]; signed char c[4]; } u; u.l = l; return u.c[3] * 2 + u.c[0] + u.s[1]; }
N long over(long l, int k) { char m[16] = { 0 }; memcpy(m, &l, 8); memcpy(m + 2, &k, 4); memcpy(&l, m, 8); long h; memcpy(&h, m + 4, 8); return l ^ h; }
N long loop(int n) { struct P p = { 0, 1 }; long s = 0; for (int i = 0; i < n; i++) { long l; memcpy(&l, &p, 8); s = s * 3 + l; p.a = p.b; p.b = (int)s; } return s; }
N void keep(struct R *to, void *p, int n) { struct R r = { p, n }; unsigned long w[2]; memcpy(w, &r, 12); memcpy(to, w, 12); }
N short narrow(short a, signed char c) { union { short s; signed char c[2]; } u; u.s = a; u.c[1] = c; return u.s; }
N long assign(long l, int c) { union { long l; int i[2]; } u; u.l = l; if (c & 1) u.i[0] = c; if (c & 2) u.i[1] = c; if (c & 4) u.l += 0xffffffff; return u.l; }
N long both(int c) { union { long l; int i[2]; } u, v; u.i[0] = c; u.i[1] = -c; v = u; v.l *= 3; u = v; return u.i[1] + v.i[0]; }

int main(void) {
    struct P p = swap((struct P){ -1, 2 }), q = addp(p, swap(p)); printf("%d %d %d %d\n", p.a, p.b, q.a, q.b);
    struct Q s = shorts((struct Q){ 32766, -32768, -1 }); s = shorts(s); printf("%d %d %d\n", s.a, s.b, s.c);
    struct B b = bytes((struct B){ 1, 2, 3, 4, -5, 6, 7, -8 }); printf("%d %d %d %d\n", b.a, b.d, b.e, b.h);
    struct F f = floats((struct F){ 1.5f, -0.0f }); printf("%g %g\n", f.x, f.y);
    struct M m = mixed((struct M){ 7, 3 }, 5); printf("%d %g\n", m.i, m.f);
    struct U3 h = holes((struct U3){ 255, 65535, 5 }); printf("%d %d %d\n", h.a, h.b, h.c);
    printf("%lx %lx %g %x %x\n", whole(-1, 2), whole(3, -4), todouble(0, 0x3ff80000), parts(-1.1), parts(1e300));
    for (long l = -0x1234567890abcdef, k = 0; k < 6; k++, l = l * 5 + 0x80008080) printf("%d %d %lx %lx;", signs(l), schars((int)l), over(l, (int)k - 3), assign(l, (int)k));
    printf("\n%ld %ld %d %d %ld %ld\n", loop(0), loop(20), narrow(-2, 5), narrow(256, -1), both(7), both(-0x7fffffff));
    struct R r; keep(&r, &r, -9); printf("%d %d\n", r.p == &r, r.n);
}
