#include <cstdio>
#include <cstring>
struct A { char c : 20; int d : 4; }; struct B { short s; bool b : 9; char k; }; struct C { int x : 100; char y; }; struct D { char c; unsigned long u : 70; int z : 3; };
template <class T> void dump(const T& t) { unsigned char b[sizeof t]; memcpy(b, &t, sizeof t); for (unsigned char c : b) printf("%02x", c); printf(" %zu %zu\n", sizeof t, alignof(T)); }
int main() { A a; memset(&a, 0, sizeof a); a.c = -3; a.d = 5; dump(a); B b; memset(&b, 0, sizeof b); b.b = true; b.k = 7; dump(b); C c; memset(&c, 0, sizeof c); c.x = -2; c.y = 9; dump(c); D d; memset(&d, 0, sizeof d); d.u = -1; d.z = 3; dump(d); }
