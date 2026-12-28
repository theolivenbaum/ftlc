// Operators written as such take the left operand first, also when the function is a free one.
#include <cstdio>
struct O {};
int p(int x) { printf("<%d>", x); return x; }
O& operator<<(O& o, int x) { printf("[%d]", x); return o; }
O& operator>>(O& o, int x) { printf("(%d)", x); return o; }
struct S { S(int a, int b) { printf("%d,%d ", a, b); } };
int main() { O o; o << p(1) << p(2) >> p(3); puts(""); S s{p(4), p(5)}; S t = {p(6), p(7)}; puts(""); }
