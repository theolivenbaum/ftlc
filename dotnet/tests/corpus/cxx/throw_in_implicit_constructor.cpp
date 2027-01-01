// A base class throws in an implicit constructor: the virtual base that is already there is destroyed.
#include <cstdio>
static int live;
struct V { V(int) { live++; } ~V() { live--; } };
struct M { M() { live++; } ~M() { live--; } };
struct B : virtual V { M m; B(int x = 7) : V(x) { if (x == 7) throw x; } };
struct N { N(int x = 7) { live++; if (x == 7) { live--; throw x; } } ~N() { live--; } };
struct L1 : B { using B::B; L1() : V(1) {} };
struct L2 : B { L2() : V(1), B(7) {} };
struct L3 : B { L3(int x) : V(1), B(x) {} };
struct W { W() { live++; } ~W() { live--; } };
struct B2 : virtual W { M m; B2(int x = 7) { if (x == 7) throw x; } };
struct L4 : B2 { };
struct L5 : B2 { using B2::B2; };
struct L6 : B2 { M k; N n; };
struct L7 : virtual W { M k; N n; };
struct L8 : M { N n; };
template <class T, class... A> void go(const char* s, A... a) { try { T t(a...); } catch (int) { } printf("%s %d\n", s, live); live = 0; }
int main() { go<L1>("user"); go<L2>("init"); go<L3>("arg", 7); go<L4>("implicit"); go<L5>("inherit default"); go<L5>("inherit", 7); go<L6>("members"); go<L7>("virtual only"); go<L8>("plain"); }
