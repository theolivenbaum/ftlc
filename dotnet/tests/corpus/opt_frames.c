/* Functions that return early, before they have a frame; more values than registers, in loops and across calls. */
#include "common.h"
volatile int zero; static int sum;
struct N { struct N *l, *r; int k; };
static NI void note(long x) { sum = (int)((unsigned)sum * 31 + (unsigned)x); h(sum); }
static NI int depth(struct N* n) { if (!n) return 0; int a = depth(n->l), b = depth(n->r); return (a > b ? a : b) + n->k; }
static NI int count(struct N* n, int k) { if (!n) return zero; if (n->k == k) return 1; note(n->k); int c = count(n->l, k); note(c); return c + count(n->r, k) + k; }
static NI double half(double x, int n, double y) { if (n == 0) return x; if (x < y) return y; note((long)x); return half(x / 2, n - 1, y) + y * n; }
static NI long many(long a, long b, long c, long d, long e, long f, long g, long i) { if (a == 0) return i; if (b == g) return a + g; note(a + c); note(d + e); return a * b + c * d + e * f + g * i; }
static NI unsigned mixed(int a, float x, unsigned char b, double y, long c, short s) { if (a < 0) return b; if (x == y) return s; if (c == 3) return a; note(b); note((long)(x * 8)); note((long)y); return a + b + (unsigned)c + s; }
static NI int only(int a) { if (a > 3) return a; note(a); return 5; }
static NI long swap(long a, long b) { if (a == b) return b; if (!b) return b; return swap(b, a - b > 0 ? a - b : 0) + a; }
static NI const char* text(const char* s, int c) { if (!s) return "none"; for (; *s; s++) if (*s == c) return s; note(c); return s; }
static NI long pressure(const long* p, int n) {
    long a = p[0], b = p[1], c = p[2], d = p[3], e = p[4], f = p[5], g = p[6], i = p[7], j = p[8], k = p[9], l = p[10], m = p[11], o = p[12], q = p[13], r = p[14], s = p[15], t = 0;
    for (int x = 0; x < n; x++) { t += a * x + b; for (int y = 0; y < 3; y++) { t ^= c + d * y; t += e & f; if (t & 1) t -= g * i; } note(t); for (int y = 0; y < x; y++) t += j ^ k ^ y ^ j * k; a += l; b ^= m; if (x & 2) { t += o * o + o * q; } e += r; f -= s; }
    return t + a + b + c + d + e + f + g + i + j + k + l + m + o + q + r + s; }
static NI double fpressure(const double* p, int n) {
    double a = p[0], b = p[1], c = p[2], d = p[3], e = p[4], f = p[5], g = p[6], i = p[7], j = p[8], k = p[9], l = p[10], m = p[11], o = p[12], q = p[13], r = p[14], s = p[15], t = 0;
    for (int x = 0; x < n; x++) { t += a * x + b; for (int y = 0; y < 5; y++) { t = t * 0.5 + c * y + d; if (t > e) t -= f * g; } note((long)t); a += i; b -= j; c += k * k + k * l; d -= m; e += o; f = f * 0.5 + q; g += r; i -= s; }
    return t + a + b + c + d + e + f + g + i + j + k + l + m + o + q + r + s; }
static NI int rotate(int n) { int a = 1, b = 2, c = 3, d = 4, e = 5, f = 6, g = 7, i = 8, j = 9, k = 10, l = 11, m = 12, o = 13, p = 14, q = 15, r = 16; while (n-- > 0) { int t = a; a = b; b = c; c = d; d = e; e = f; f = g; g = i; i = j; j = k; k = l; l = m; m = o; o = p; p = q; q = r; r = t ^ a; } return a + 3 * b + 5 * c + 7 * d + e + f + g + i * 9 + j + k + l + m * 11 + o + p + q + 13 * r; }
int main(void)
{
    struct N n[9] = { { 0 } }; for (int i = 0; i < 9; i++) { n[i].k = i + 1; if (2 * i + 2 < 9) n[i].l = n + 2 * i + 1, n[i].r = n + 2 * i + 2; }
    printf("%d ", depth(n)); printf("%d ", depth(0)); printf("%d ", count(n, 5)); printf("%d\n", count(n, 100));
    printf("%g ", half(100, 5, 1.5)); printf("%g ", half(1, 3, 2)); printf("%g\n", half(7, 0, 0));
    printf("%ld ", many(0, 1, 2, 3, 4, 5, 6, 7)); printf("%ld ", many(1, 6, 2, 3, 4, 5, 6, 7)); printf("%ld\n", many(1, 2, 3, 4, 5, 6, 7, 8));
    printf("%u ", mixed(-1, 1, 200, 2, 3, 4)); printf("%u ", mixed(1, 2, 3, 2, 4, -5)); printf("%u ", mixed(9, 1, 2, 3, 3, 4)); printf("%u\n", mixed(1, 2.5f, 3, 4.5, 5, -6));
    printf("%d ", only(4)); printf("%d ", only(3)); printf("%ld ", swap(5, 5)); printf("%ld ", swap(17, 5)); printf("%ld\n", swap(3, 0));
    printf("%s ", text(0, 1)); printf("%s ", text("hello", 'l')); printf("%s\n", text("hello", 'z'));
    long p[16]; double d[16]; for (int i = 0; i < 16; i++) p[i] = i * 77773 - 400000, d[i] = i * 1.25 - 7;
    printf("%ld ", pressure(p, 0)); printf("%ld ", pressure(p, 9)); printf("%.10g ", fpressure(d, 0)); printf("%.10g\n", fpressure(d, 9));
    printf("%d ", rotate(0)); printf("%d ", rotate(1)); printf("%d\n", rotate(1000 + zero));
    show("end"); return 0;
}
