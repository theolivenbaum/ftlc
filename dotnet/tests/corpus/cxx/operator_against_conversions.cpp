// An operator of one operand's class, though both convert to pointers.
#include <cstdio>
struct N { int v; typedef void (*ub)(N***); operator ub() const; bool operator!() const { return !v; } bool operator==(const N& r) const { return v==r.v; } bool operator!=(const N& r) const { return v!=r.v; } };
static void un(N***) {} N::operator ub() const { return v ? un : 0; }
struct X { N n; int a; typedef void (*ub)(X***); X():a(0){} X(const N& m):n(m),a(1){} X(const int& q, const N& m):n(m),a(q){} operator ub() const; bool operator==(const X& r) const { return n.v==r.n.v; } bool operator!=(const X& r) const { return !(*this==r); } };
static void ux(X***) {} X::operator ub() const { return n.v ? ux : 0; }
int main(){ N n{3}, m{4}; X x(n); N z{0}; printf("%d %d %d %d\n", x==n, x==m, x!=n, x!=m); printf("%d %d\n", x==x, n==m); if (x==n && x) puts("y"); printf("%d %d\n", x==0, z==0); }
