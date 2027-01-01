// A body that is made late, by what another file's function needs, asks for functions of that file.
#include "units_late_body.h"
#include <cstdio>
static void test();
static int reg(void (*f)()) { f(); return 1; }
static const int r = reg(test);
static void test() { Builder b(1, "x"); puts(b.in.get()); }
int main() { printf("%d\n", r); }
