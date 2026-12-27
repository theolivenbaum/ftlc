// A function of 8,192 ifs: the time and memory of the compiler must grow with the code, not with blocks times values.
#include <stdio.h>
#define A(k) if (x[(k) & 31] > ((k) * 37 & 255)) r += (k); else x[(k) * 7 & 31] ^= r & 255;
#define B(k) A(k) A(k + 1) A(k + 2) A(k + 3) A(k + 4) A(k + 5) A(k + 6) A(k + 7)
#define C(k) B(k) B(k + 8) B(k + 16) B(k + 24) B(k + 32) B(k + 40) B(k + 48) B(k + 56)
#define D(k) C(k) C(k + 64) C(k + 128) C(k + 192) C(k + 256) C(k + 320) C(k + 384) C(k + 448)
static __attribute__((noinline)) unsigned f(unsigned *x, unsigned r)
{
    D(0) D(512) D(1024) D(1536) D(2048) D(2560) D(3072) D(3584)
    D(4096) D(4608) D(5120) D(5632) D(6144) D(6656) D(7168) D(7680)
    return r;
}
int main(void)
{
    unsigned x[32];
    for (unsigned k = 0; k < 32; k++) x[k] = k * 11 & 255;
    for (unsigned r = 0; r < 4; r++) printf("%u\n", f(x, r));
}
