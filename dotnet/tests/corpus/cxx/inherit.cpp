#include <cstdio>
#include <typeinfo>
struct Shape { const char* name; Shape(const char* n) : name(n) { printf("S(%s) ", n); } virtual ~Shape() { printf("~S(%s) ", name); } virtual double area() const = 0; virtual void who() { printf("shape "); } void call() { who(); } };
struct Sq : Shape { double s; Sq(double d) : Shape("sq"), s(d) {} double area() const override { return s * s; } void who() override { printf("square "); } ~Sq() override { printf("~Sq "); } };
struct Ci final : Shape { double r; Ci(double d) : Shape("ci"), r(d) {} double area() const override { return 3 * r * r; } };
struct A { int a = 1; virtual int f() { return a; } virtual ~A() {} }; struct B { int b = 2; virtual int g() { return b; } virtual ~B() {} }; struct C : A, B { int c = 3; int f() override { return 10 + a; } int g() override { return 20 + b + c; } };
struct VB { int v; VB(int x = 7) : v(x) { printf("VB%d ", x); } virtual void hi() { printf("VB::hi "); } virtual ~VB() { printf("~VB "); } }; struct L : virtual VB { int l = 1; L() : VB(1) {} void hi() override { printf("L::hi%d ", v); } }; struct R : virtual VB { int r = 2; R() : VB(2) {} }; struct D : L, R { D() : VB(42) {} };
struct Base { int x = 5; protected: int p = 6; int calc() { return p; } }; struct Der : private Base { using Base::x; int get() { return calc() + x; } }; struct Cov { virtual Cov* clone() { return new Cov(*this); } virtual ~Cov() {} virtual int id() { return 1; } }; struct Cov2 : Cov { Cov2* clone() override { return new Cov2(*this); } int id() override { return 2; } int only() { return 3; } };
struct Hide { void f(int) { printf("Hide::f(int) "); } }; struct Hide2 : Hide { using Hide::f; void f(double) { printf("Hide2::f(double) "); } }; struct Ctors : Shape { using Shape::Shape; double area() const { return 0; } };
int main() {
  Shape* s[] = {new Sq(2), new Ci(1)}; for (Shape* p : s) { printf("%g ", p->area()); p->who(); p->call(); delete p; } printf("\n");
  C c; A* a = &c; B* b = &c; printf("%d %d %d %d\n", a->f(), b->g(), static_cast<C*>(b)->c, (void*)a != (void*)b); printf("%d %d\n", dynamic_cast<C*>(b) == &c, dynamic_cast<A*>(b) == a); printf("%d\n", b->B::g());
  { D d; d.hi(); printf("%d %d %d ", d.v, d.l, d.r); VB* v = &d; v->hi(); D* back = dynamic_cast<D*>(v); printf("%d ", back == &d); R& r = d; r.hi(); } printf("\n");
  Der d; printf("%d %d\n", d.get(), d.x); Cov* k = new Cov2; Cov* k2 = k->clone(); printf("%d %d\n", k2->id(), Cov2().clone()->only()); delete k; delete k2;
  Hide2 h; h.f(1); h.f(1.5); Ctors t("inh"); printf("%s\n", t.name); const std::type_info& ti = typeid(*a); printf("%d %d %s\n", ti == typeid(C), ti == typeid(A), ti.name()); Shape* n = nullptr; printf("%d\n", dynamic_cast<Sq*>(n) == nullptr);
  int C::*pm = &C::c; printf("%d ", c.*pm); int (A::*pf)() = &A::f; printf("%d %d\n", (c.*pf)(), (a->*pf)()); try { (void)dynamic_cast<Sq&>(t); } catch (std::bad_cast& e) { printf("bad_cast %s\n", e.what()); }
}
