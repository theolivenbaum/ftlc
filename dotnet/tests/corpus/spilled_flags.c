// The flags of a value that was spilled right away are not those of the next one read into the same scratch register.
#include <stdio.h>
#define NI __attribute__((noinline))
#define R16(X) X(0) X(1) X(2) X(3) X(4) X(5) X(6) X(7) X(8) X(9) X(10) X(11) X(12) X(13) X(14) X(15)
static volatile unsigned sink;
NI static unsigned f(unsigned *p, unsigned a, unsigned b, int n) {
    unsigned x = a - b, y = p[1], r = 0;
    if (y) r = 100;
#define DECL(k) unsigned v##k = p[k] + k;
    R16(DECL)
    for (int i = 0; i < n; i++) {
#define STEP(k) v##k = v##k * 5 + r + (unsigned)i; r ^= v##k;
        R16(STEP)
    }
    return r + x * 3 + y;
}
NI static unsigned g(unsigned *p, unsigned a, unsigned b, int n) {
    unsigned x = a - b, y = p[1], r = 0;
    if (!y) { sink = 1; r = 100; }
    R16(DECL)
    for (int i = 0; i < n; i++) { R16(STEP) }
    return r + x * 3 + y;
}
int main(void) {
    unsigned p[16] = { 9 };
    for (int k = 0; k < 4; k++) {
        p[1] = k & 1 ? 0 : 77;
        printf("%x %x\n", f(p, 5 + (k & 2), 5, 3), g(p, 5 + (k & 2), 5, 3));
    }
}
