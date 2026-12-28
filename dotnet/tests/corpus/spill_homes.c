// More values than registers: those in slots get a register for some blocks. Loops, swaps by phis, calls that destroy
// registers, doubles, switches (no place on their edges for a load), setjmp and arguments that begin in a slot.
#include <setjmp.h>
#include <stdio.h>

__attribute__((noinline)) long clobber(long x) { static long n; return n += x; }
__attribute__((noinline)) double fclobber(double x) { return x * 0.5; }

__attribute__((noinline)) long many(long a, long b, long c, long d, long e, long f, long g, long h, int n) {
    long i = 1, j = 2, k = 3, l = 4, m = 5, o = 6, p = 7;
    for (int x = 0; x < n; x++) {
        for (int y = 0; y < 5; y++) { a += b * y; b ^= a >> 3; c += a & 15; }
        if (x & 1) { long t = a; a = d; d = t; t = i; i = j; j = k; k = t; }
        else e += clobber(c), f -= e;
        for (int y = 0; y < 3; y++) { l += m; m += o ^ y; o += p; p = l & 1023; }
        switch (x % 6) {
        case 0: g += h; break;
        case 1: h -= g; break;
        case 2: g ^= i; [[fallthrough]];
        case 3: i += h; break;
        case 4: j += f; k -= e; break;
        default: f += k * j;
        }
    }
    return a + 3 * b + 5 * c + 7 * d + 11 * e + 13 * f + 17 * g + 19 * h + 23 * i + 29 * j + 31 * k + l + m + o + p;
}

__attribute__((noinline)) double floats(double a, double b, double c, double d, double e, double f, double g, double h, double i, double j, int n) {
    double k = 1, l = 2, m = 3, o = 4, p = 5, q = 6, r = 7;
    for (int x = 0; x < n; x++) {
        for (int y = 0; y < 4; y++) { a += b * 0.25; b = b * 0.5 + a * 0.125; c -= a; }
        if (x % 3 == 0) { double t = d; d = e; e = f; f = t; }
        if (x % 5 == 0) g += fclobber(h), h -= g * 0.25;
        i += j * 0.5; j = i - j; k += l; l = m * 0.5; m = o - k * 0.125; o = p; p = q * 0.5; q = r; r = k * 0.25;
    }
    return a + b + c + d * 2 + e * 3 + f * 4 + g + h + i + j + k + l + m + o + p + q + r;
}

__attribute__((noinline)) unsigned narrow(unsigned char a, short b, unsigned c, int n) {
    unsigned s = 0; _Bool z = 0, y = 1; signed char w = -1; unsigned short v = 65535; int q = -5, r = 9, t = 3, u = 8;
    for (int i = 0; i < n; i++) {
        a += b; b -= a; c = c << 3 ^ a; w ^= b; v += w; q = q * 3 + v; r -= q >> 2; t ^= r; u += t < 0;
        if (z) { s += clobber(a & 1); y = !y; }
        z = (c & 4) != 0; s += z + 2 * y + (w < 0) + (v > 1000);
    }
    return s + a + b + c + w + v + q + r + t + u + z + y;
}

static jmp_buf env;
__attribute__((noinline)) int jumps(int n) {
    volatile int a = n; int b = n * 2;
    if (setjmp(env)) return a + b;
    a++;
    if (n > 3) longjmp(env, 1);
    return -a;
}

int main(void) {
    for (int n = 0; n < 14; n += n < 3 ? 1 : 5) {
        printf("%ld ", many(1, 2, 3, 4, 5, 6, 7, 8, n));
        printf("%.10g ", floats(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, n));
        printf("%u %d\n", narrow(200, -7, 99, n), jumps(n));
    }
}
