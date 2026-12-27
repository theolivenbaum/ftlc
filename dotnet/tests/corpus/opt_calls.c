/* Calls of functions without effects: done once, or not at all; those with effects stay. */
#include "common.h"
#include <math.h>
#include <setjmp.h>
volatile int zero; static int global, count; static jmp_buf env;
static NI int pure(int a, int b) { return a * 31 + b % 7; }
static NI int reads(int a) { return a + global; }
static NI int writes(int a) { count++; return a * 2; }
static NI int param(int* p) { *p += 3; return 5; }
static NI int looping(int a) { int r = 0; while (a) { r += a & 1; a = (unsigned)a >> 1; } return r; }
static NI int jumps(int a) { if (a == 3) longjmp(env, 9); return a; }
static NI int divides(int a, int b) { return a / b; }
static NI double fpure(double x) { return x * x + 1; }
static NI const int* where(void) { return &global; }
static NI int uses(int a, int b) { int r = pure(a, b); pure(b, a); looping(a); if (a > b) r += pure(a, b); else r ^= pure(b, a); r += looping(a) + looping(a); return r + pure(a, b); }
static NI int memory(int a) { int r = reads(a); global += 5; r = r * 100 + reads(a); r = r * 100 + reads(a); r += writes(a) + writes(a); writes(r); int x = 1; r += param(&x); param(&x); return r + x; }
static NI int guarded(int a, int b) { int r = 0; if (b) r = divides(a, b); for (int i = 0; i < 3; i++) if (b) r += divides(a, b); return r; }
int main(void)
{
    for (int i = -3; i < 6; i++) for (int j = -3; j < 6; j++) { h(uses(i, j)); h(guarded(i * 100, j)); }
    show("pure"); printf("%d ", memory(4)); printf("%d ", count); printf("%d\n", global);
    if (setjmp(env) == 0) { jumps(3); puts("not here"); } else puts("back");
    double s = 0; for (int i = 0; i < 5; i++) s += fpure(2) + fpure(i) - fpure(i); printf("%g ", s);
    printf("%g ", sin(1) - sin(1 + zero)); printf("%.6f ", cos(0.5) + cos(0.5)); printf("%d %d %d\n", fabs(-0.0 + zero) < 0, fabs(-1.0) < 1e-3, *where() == global);
    return 0;
}
