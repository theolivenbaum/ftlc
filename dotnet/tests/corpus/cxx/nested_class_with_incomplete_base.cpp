#include <cstdio>
// A class in a template's instance is defined when something needs it, not with the instance.
template <class D> struct facade {
    struct cursor : D { cursor() = default; explicit cursor(const D* d) : D(*d) {} int twice() const { return this->value() * 2; } };
    int run() const { return cursor(static_cast<const D*>(this)).twice(); }
};
template <class T> struct iota : facade<iota<T>> { T v{}; int value() const { return v; } };
struct plain : facade<plain> { int value() const { return 7; } };
int main() { iota<int> i; i.v = 4; printf("%d %d\n", i.run(), plain().run()); }
