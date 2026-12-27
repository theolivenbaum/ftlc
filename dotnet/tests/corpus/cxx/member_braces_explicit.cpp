// T m{x} as a member's own initializer may use explicit constructors, also in aggregates.
#include <memory>
struct S { int v = 3; }; struct A { std::unique_ptr<S[]> s{new S[8]}; }; struct B { std::unique_ptr<S> s{new S}; int k = 1; }; struct X { explicit X(int); int v; }; X::X(int k) : v(k) {} struct C { X x{4}; X y[2]{X{1}, X{2}}; C() = default; }; struct D { X x{5}; };
int g(); int run() { A a; B b; C c; D d; return a.s[2].v + b.s->v + c.x.v + d.x.v + g(); }
struct Ag { int a; X x{6}; std::unique_ptr<S> p{new S}; }; int g() { Ag q{1}; Ag r = {.a = 2, .x = X(7)}; return q.x.v + r.x.v + r.p->v + q.a; }
#include <cstdio>
int main() { printf("%d\n", run()); }
