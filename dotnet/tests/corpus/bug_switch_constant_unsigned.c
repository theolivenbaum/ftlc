// Fuzzer: a switch on a constant above INT_MAX took the default.
#include <stdio.h>
static inline int f(unsigned x) { switch (x) { case 0: return 1; case 4294967295u: return 2; case 0x80000000u ... 0x80000010u: return 3; default: return 4; } }
int main(void) { printf("%d %d %d %d\n", f(4294967295u), f(0), f(0x80000005u), f(0x80000011u)); return 0; }
