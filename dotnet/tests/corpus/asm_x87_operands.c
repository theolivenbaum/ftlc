// Operands on the x87 stack: loaded in order, and what the assembly leaves there is popped (the loop would overflow it).
#include <stdio.h>
static long double fsinx(long double x) { long double r; asm("fsqrt" : "=t"(r) : "0"(x)); return r; }
static double fpr(double y, double x) { double r; asm("fpatan" : "=t"(r) : "0"(x), "u"(y) : "st(1)"); return r; }
static void sc(float x, float *s, double *c) { double cc; asm("fsincos" : "=t"(cc), "=u"(*s) : "0"(x)); *c = cc; }
static double add2(double a, double b) { double r; asm("fadd %2, %0" : "=t"(r) : "0"(a), "u"(b)); return r; }
static void st(long double *p, double x) { asm("fstpt %0" : "=m"(*p) : "t"(x) : "st"); }
static long lr(long double x) { long r; asm("fistl %0" : "=m"(*(int*)&r) : "t"(x)); return (int)r; }
static double rem(double x, double y) { unsigned short sw; do asm("fprem; fnstsw %%ax" : "+t"(x), "=a"(sw) : "u"(y) : "cc"); while (sw & 0x400); return x; }
int main(void) {
  float s; double c; long double l; for (int i = 0; i < 20; i++) { sc(0.5f, &s, &c); st(&l, i); l += add2(i, 1) + rem(i, 3) + lr(i) + fsinx(i) + fpr(i, 2); printf("%.4Lf\n", l); }
  printf("%.6f %.6f\n", s, c); }
