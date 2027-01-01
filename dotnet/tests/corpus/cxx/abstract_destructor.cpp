// A class derived from one whose only pure function is the destructor is concrete: its implicit destructor overrides it.
#include <cstdio>
#include <type_traits>
struct B { explicit B(int* p) : q(p) {} virtual ~B() = 0; int* q; };
inline B::~B() { puts("~B"); }
struct D : B { D() : B(nullptr) {} D(const D&) = delete; };
struct E : B { E() : B(nullptr) {} virtual void f() = 0; };
int main() { D d; B* b = new D; delete b; printf("%d %d\n", std::is_abstract_v<D>, std::is_abstract_v<E>); }
