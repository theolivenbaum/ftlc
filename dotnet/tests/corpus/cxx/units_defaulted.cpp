// Special members defaulted outside the class, in another file than those that use them.
#include <cstdio>
#include <utility>
#include "units_defaulted.h"
struct U : T { ~U() override = default; int b = 2; };
int main() { U u, v(u); v.a = 5; u = v; T t(u); M m, n(std::move(m)); m = std::move(n); printf("%d %d %d\n", u.a, t.a, *m.p); }
