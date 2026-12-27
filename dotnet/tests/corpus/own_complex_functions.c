// A program's own cexpl, and the stack pointer as a register variable.
#include <complex.h>
#include <stdio.h>
__attribute__((noinline)) long double complex cexpl(long double complex z) { return z + 5; }
__attribute__((noinline)) double complex csin(double complex z) { return z * 2; }
__attribute__((noinline)) float complex ccosf(float complex z) { return z - 1; }
volatile int one = 1;
#ifdef __x86_64__
register char *stack asm("rsp");
#elif defined(__aarch64__)
register char *stack asm("sp");
#else
#define stack ((char *)__builtin_frame_address(0))
#endif
__attribute__((noinline)) int near(char *p) { return p - stack < 4096 && p >= stack; }
int main(void) {
  long double complex a = cexpl(one + 2 * I); double complex b = csin(3 * one + I); float complex c = ccosf(4 * I * one);
  printf("%g %g %g %g %g %g\n", (double)creall(a), (double)cimagl(a), creal(b), cimag(b), crealf(c), cimagf(c));
  char x[8]; x[0] = one; printf("%d\n", near(x));
}
