// += and ++ of a class that converts to a reference to a number work on what the reference names.
#include <cstdio>
struct M { int v; operator int&() { return v; } };
struct K { int v; operator const int&() const { return v; } };
struct D { double d; operator double&() { return d; } };
enum E { A = 3 };
int main() { M z{5}; K k{4}; z += k; printf("%d\n", z.v); z += 1; z -= A; z <<= 2; printf("%d\n", z.v); z++; --z; ++z; printf("%d\n", z.v); D d{1.5}; d *= z; d += 1; printf("%g\n", d.d); int n = 1; n += z; printf("%d\n", n); }
