// j += 1 with a class that a number converts to, and that converts to any number: no built-in += for it.
#include <cstdio>
struct J { int k; J(int v) : k(v) {} template <class T> requires(__is_same(T, int) || __is_same(T, double)) operator T() const { return T(k); } J& operator+=(const J& o) { k += 10 * o.k; return *this; } J& operator+=(J&& o) { k += 100 * o.k; return *this; } };
struct R { int v; operator int&() { return v; } };
struct K { int k; K(int v) : k(v) {} operator int() const { return k; } K& operator-=(const K& o) { k -= 10 * o.k; return *this; } };
int main() { J a(1); a += 1; a += a; printf("%d\n", a.k); R r{4}; r += 2; printf("%d\n", r.v); K k(5); k -= 1; printf("%d\n", k.k); }
