#include <cstdio>
struct B { int v; B(int x = 33) : v(x) { printf("B%d\n", x); } B(long, int = 4) : v(9) { puts("Bl"); } B(const char*) : v(1) { puts("Bs"); } virtual ~B() { printf("~B%d\n", v); } };
struct L : B { using B::B; int e = 5; };
struct M : B { using B::B; M(const char* s) : B(7) { puts(s); } M(int) : B(8) { puts("M"); } int e = 6; };
struct N : L { using L::L; N() : L(3l) { puts("N"); } };
int main() { L a; L b(1); L c(2l); L d{"x"}; M m(2); M n("own"); M o(1); M p(3l, 4); N q; N r(5); printf("%d %d %d\n", a.v + b.v + c.v, m.e + m.v, r.v); L t = L(); }
