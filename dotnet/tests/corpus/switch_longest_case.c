// The compiler did not end on a switch with two ways out whose cases include the largest long.
#include <stdio.h>
#define NI __attribute__((noinline))
#define MAX 9223372036854775807l
NI static int f(long x) { switch (x) { case MAX: case MAX - 2: case MAX - 5: return 1; } return 0; }
NI static int g(long x) { switch (x) { case MAX - 9 ... MAX - 7: case MAX - 3 ... MAX: return 1; default: return 2; } }
NI static int h(long x) { switch (x) { case -MAX - 1: case -MAX: case -MAX + 4: return 1; } return 0; }
NI static int u(unsigned long x) { switch (x) { case ~0ul: case ~0ul - 3: case ~0ul - 4: return 1; } return 0; }
NI static int i(int x) { switch (x) { case 2147483647: case 2147483640: case 2147483642: return 1; } return 0; }
NI static int m(int x) { switch (x) { case 0x7fffffff: case -0x7fffffff - 1: case -1: return 1; } return 0; }
int main(void) {
    for (long k = 0; k < 12; k++) printf("%d%d%d%d%d%d ", f(MAX - k), g(MAX - k), h(-MAX - 1 + k), u(~0ul - (unsigned long)k), i((int)(2147483647 - k)), m((int)(-2147483648l + k)));
    printf("%d%d%d%d%d%d\n", f(0), g(5), h(-1), u(0), i(-1), m(-1));
}
