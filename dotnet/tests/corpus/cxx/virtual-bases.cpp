// Virtual bases: the order of construction, the table during construction, casts and handlers through them, covariance.
#include <cstdio>
#include <typeinfo>
struct V { int v; V(int v = 0) : v(v) { printf("V%d ", v); } virtual ~V() { printf("~V "); } virtual int id() { return 1; } };
struct A : virtual V { A() : V(1) { printf("A(%d) ", id()); } ~A() { printf("~A(%d) ", id()); } int id() override { return 2; } int a = 5; };
struct B : virtual V { B() : V(2) { printf("B(%d) ", id()); } ~B() { printf("~B(%d) ", id()); } int id() override { return 3; } int b = 6; };
struct C : A, B { C() : V(3) { printf("C(%d) ", id()); } ~C() { printf("~C "); } int id() override { return 4; } int c = 7; };
struct X { virtual ~X() = default; int x = 1; };
struct Y { virtual ~Y() = default; int y = 2; virtual Y* self() { return this; } };
struct Z : X, Y { int z = 3; Z* self() override { return this; } };
struct W : Z { W* self() override { return this; } int w = 4; };
int main() {
  { C c; puts(""); V& v = c; A* a = dynamic_cast<A*>(&v); B* b = dynamic_cast<B*>(a);
    printf("%d %d %d %d %d\n", v.v, a->a, b->b, dynamic_cast<C*>(b)->c, typeid(v) == typeid(C)); }
  puts("");
  try { throw C(); } catch (V& v) { printf("caught %d ", v.id()); }
  puts("");
  try { C c; throw &c; } catch (B* b) { printf("caught pointer "); }
  puts("");
  W w; Y* y = &w; printf("%d %d %d\n", y->self()->y, static_cast<Z&>(w).self()->z, w.self()->w);
}
