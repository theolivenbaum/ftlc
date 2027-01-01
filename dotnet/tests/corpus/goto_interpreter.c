#include <stdio.h>
#include <stdlib.h>
enum { ADD, MUL, SUB2, DEC, JNZ, FADD, HALT };
/* An interpreter: several values live across every jump, cases that fall into each other, labels also reached by goto. */
__attribute__((noinline)) static long run(const unsigned char *pc, long n, double *out) {
    static void *const to[] = {&&add, &&mul, &&sub2, &&dec, &&jnz, &&fadd, &&halt};
    const unsigned char *start = pc; long acc = 1, k = 3, seen = 0, last = 0, steps = 0; double f = 0.5, g = 1.25; float h = 2;
#define NEXT do { steps++; goto *to[*pc++]; } while (0)
    if (n < 0) goto dec;
    NEXT;
add: last = acc; acc += k * n; NEXT;
mul: acc = acc * 7 ^ last; if (acc & 1) { k++; goto add; } NEXT;
sub2: acc -= 2; seen ^= acc;
dec: n--; h += n; NEXT;
jnz: if (n > 0) { pc = start; if (n % 5 == 0) goto fadd; } NEXT;
fadd: { double t = f; f = g + n; g = t * 0.75; } if (n % 3 == 0) goto sub2; NEXT;
halt: *out = f + g + h; return acc ^ seen ^ k << 8 ^ last ^ steps;
}
int main(void) {
    unsigned char p[] = {ADD, MUL, SUB2, FADD, DEC, JNZ, HALT}, q[] = {DEC, MUL, MUL, SUB2, JNZ, FADD, HALT};
    for (long n = -2; n < 40; n += 7) { double a, b; long x = run(p, n, &a), y = run(q, n, &b); printf("%ld %ld %g %g\n", x, y, a, b); }
}
