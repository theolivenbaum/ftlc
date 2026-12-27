// A global register variable for the stack pointer reads the register, also outside asm, and as an operand leaves it alone.
#include <stdio.h>
register unsigned long current_sp asm("rsp");
static __attribute__((noinline)) long f(long x) { long r; asm volatile("leaq 1(%2), %0" : "=r"(r), "+r"(current_sp) : "r"(x) : "cc"); return r; }
static __attribute__((noinline)) int depth(int n) { char b[100]; asm("" :: "m"(b)); return n ? depth(n - 1) : (int)(current_sp >> 40 != 0); }
int main(void) { unsigned long a = current_sp; unsigned long r; asm("movq %1, %0" : "=r"(r) : "r"(current_sp)); printf("%ld %d %d %d\n", f(4), depth(3), a == current_sp, r == a); }
