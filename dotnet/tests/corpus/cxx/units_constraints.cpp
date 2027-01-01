// Functions that differ only in their constraints, in a program of more files than one.
#include <cstdio>
#include "units_constraints.h"
int main() { V<int> a(1), b = a; V<char> c('a'), d = c; printf("%d %d %d %d %d %d %d %d %d\n", b.how, d.how, a.f(), c.f(), a.g('a'), a.g(1), h('a'), h(1), other()); }
