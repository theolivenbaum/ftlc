// A wide constant made before a quick way out, and used in the loops behind it: its register belongs to the caller until the frame is there.
#include <stdio.h>
typedef unsigned long u64;
#define NI __attribute__((noinline))
NI static u64 g(u64 x) { __asm__("" : "+r"(x)); return x + 1; }
NI static u64 f(u64 x, int n) {
    u64 m = x * 0x9E3779B97F4A7C15ul;
    if (m == 0) return 7;
    u64 s = m;
    for (int i = 0; i < n; i++) s = g(s ^ s >> 29) * 0x9E3779B97F4A7C15ul + (s ^ 0x123456789abcdeful) / 7;
    return s;
}
NI static u64 h(int n) { u64 a = 3, b = 5, c = 7, d = 11, e = 13; for (int i = 0; i < n; i++) { a += f(b, i); b ^= f(c, 2); c += f(d - a, 1); d ^= e + f(e, 3); e += a; } return a ^ b * 3 ^ c * 5 ^ d * 7 ^ e * 11; }
int main(void) { printf("%lx %lx %lx\n", f(0, 3), f(9, 100), h(50)); }
