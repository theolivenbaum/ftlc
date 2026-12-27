// Constant arrays are of each file that has them, as other constants are; volatile ones are not.
#include "const_arrays_in_header.h"
#include <cstdio>
extern const volatile int v;
int main() { std::printf("%d %d\n", other() == tab[1] + ctab[0] + names[1][0] + ps[1].y + cp.x, v); }
