#include <cstdio>
struct Q { int k = 5; template <class T> int (operator*)(const T& t) const { return k * t; } int (operator+)(int t) const { return k + t; } template <class T> int (foo)(T t) { return t; } int (bar)(int t) { return t; } };
int main() { Q q; printf("%d %d %d %d\n", q + 2, q.foo(3), q.bar(4), q * 2); }
