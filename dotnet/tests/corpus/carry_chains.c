#include <stdio.h>
#include <stdint.h>
typedef unsigned __int128 W; typedef __int128 S; typedef uint64_t u;
#define NI __attribute__((noinline))
NI W add(W a, W b) { return a + b; }
NI W sub(W a, W b) { return a - b; }
NI W mac(W s, u a, u b, u c, u d) { return s + (W)a * b + (W)c * d; }
NI W mul(W a, W b) { return a * b; }
NI W inc(W a) { return a + 1; }
NI W dec(W a) { return a - 1; }
NI W low(W a, u b) { return a + b; }
NI W slow(W a, u b) { return a - b; }
NI W chain(W a, W b, W c, W d) { return a + b - c + d; }
NI u self(u a, u b) { u l = a + b; return l + l + (l < a); }
NI u carry(u *r, const u *a, const u *b, int n) { u c = 0; for (int i = 0; i < n; i++) { u s = a[i] + c; c = s < c; s += b[i]; c += s < b[i]; r[i] = s; } return c; }
NI u borrow(u *r, const u *a, const u *b, int n) { S c = 0; for (int i = 0; i < n; i++) { c += (S)a[i] - b[i]; r[i] = (u)c; c >>= 64; } return (u)c; }
NI u both(u a, u b, u *h) { W p = (W)a * b; *h = (u)(p >> 64); return (u)p ^ (u)(p >> 64); }
NI u kept(u a, u b, u c, u *k) { u l = a + b; *k = l; u t = c * l; return t + (l < a); }
NI u shl3(u a, u b, u c) { u l = a + (b << 3); return c + (l < a); }
NI void mem(W *p, const W *q) { *p += *q; p[1] -= q[1]; p[2] = p[0] * (u)q[2] + p[1]; }
NI void fe(u *r, const u *a, const u *b) {
  W t0 = (W)a[0] * b[0] + (W)a[1] * b[2] * 19 + (W)a[2] * (b[1] * 19), t1 = (W)a[0] * b[1] + (W)a[1] * b[0] + (W)a[2] * (b[2] * 19), t2 = (W)a[0] * b[2] + (W)a[1] * b[1] + (W)a[2] * b[0];
  u m = (1ull << 51) - 1; t1 += (u)(t0 >> 51); t2 += (u)(t1 >> 51); r[0] = ((u)t0 & m) + (u)(t2 >> 51) * 19; r[1] = (u)t1 & m; r[2] = (u)t2 & m;
}
static void p(W x) { printf("%016lx%016lx\n", (u)(x >> 64), (u)x); }
int main(void) {
  u v[] = {0, 1, 2, ~0ull, ~0ull - 1, 1ull << 63, (1ull << 63) - 1, 0x123456789abcdefull, 19, 1ull << 51};
  for (int i = 0; i < 10; i++) for (int j = 0; j < 10; j++) {
    W a = (W)v[i] << 64 | v[j], b = (W)v[j] << 64 | v[(i + 3) % 10], c = (W)v[(i * 3 + j) % 10] << 64 | v[(j + 5) % 10];
    p(add(a, b)); p(sub(a, b)); p(mac(a, v[i], v[j], v[(i + j) % 10], ~0ull)); p(mul(a, b)); p(inc(a)); p(dec(a)); p(low(a, v[i])); p(slow(a, v[i])); p(chain(a, b, c, a ^ c));
    u x[4] = {v[i], v[j], v[(i + 1) % 10], ~0ull}, y[4] = {v[j], ~v[i], v[(j + 4) % 10], 7}, r[4], h;
    printf("%lx %lx ", self(v[i], v[j]), carry(r, x, y, 4)); printf("%lx %lx %lx %lx\n", r[0], r[1], r[2], r[3]);
    printf("%lx ", borrow(r, x, y, 4)); printf("%lx %lx %lx %lx\n", r[0], r[1], r[2], r[3]);
    u z = both(v[i], v[j], &h); printf("%lx %lx ", z, h); z = kept(v[i], v[j], 5, &h); printf("%lx %lx %lx\n", z, h, shl3(v[i], v[j], 3));
    W q[6] = {a, b, c, c, a, b}; mem(q, q + 3); p(q[0]); p(q[1]); p(q[2]); fe(r, x, y); printf("%lx %lx %lx\n", r[0], r[1], r[2]);
  }
}
