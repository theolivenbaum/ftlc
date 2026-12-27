// T x(args...) with an empty pack of values is an object with the value zero, with an empty pack of types a function.
#include <cstdio>
struct A { int n; A() : n(42) {} A(int a, int b) : n(a * b) {} };
template <int... N> int numbers() { A a(N...); static A s(N...); int one(int(sizeof...(N))); return a.n + s.n + one; }
template <class... T> int values(T... args) { int y(args...); return y; }
template <class... T> int types(T... args) { int later(T...); return later(args...); }
int later() { return 7; }
int later(int a, int b) { return a - b; }
int main() { std::printf("%d %d %d %d %d %d\n", numbers<>(), numbers<2, 3>(), values(), values(5), types(), types(9, 4)); }
