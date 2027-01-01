#include "units_constraints.h"
int other() { V<char> c('a'), d = c; V<int> a(1), b = a; return d.how + 10 * b.how + 100 * (c.f() + a.f()) + 10000 * (a.g(1) + 10 * a.g('a')) + 1000000 * (h(1) + 10 * h('a')); }
