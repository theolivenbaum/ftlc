// Thirty classes, each the base of the next: the table of virtual functions must not grow with each of them.
#include <cstdio>
#include <typeinfo>
int dead;
struct C0 { virtual ~C0() { dead++; } virtual int id() const { return 0; } virtual int depth() const { return 0; } };
struct C1 : C0 { };
struct C2 : C1 { };
struct C3 : C2 { };
struct C4 : C3 { int id() const override { return 4; } };
struct C5 : C4 { };
struct C6 : C5 { };
struct C7 : C6 { ~C7() { dead += 7; } };
struct C8 : C7 { int id() const override { return 8; } };
struct C9 : C8 { };
struct C10 : C9 { virtual int only10() { return 30; } };
struct C11 : C10 { };
struct C12 : C11 { int id() const override { return 12; } };
struct C13 : C12 { };
struct C14 : C13 { ~C14() { dead += 14; } };
struct C15 : C14 { };
struct C16 : C15 { int id() const override { return 16; } };
struct C17 : C16 { };
struct C18 : C17 { };
struct C19 : C18 { };
struct C20 : C19 { int id() const override { return 20; } virtual int only20() { return 60; } };
struct C21 : C20 { ~C21() { dead += 21; } };
struct C22 : C21 { };
struct C23 : C22 { };
struct C24 : C23 { int id() const override { return 24; } };
struct C25 : C24 { };
struct C26 : C25 { };
struct C27 : C26 { };
struct C28 : C27 { ~C28() { dead += 28; } int id() const override { return 28; } };
struct C29 : C28 { };
struct C30 : C29 { virtual int only30() { return 90; } };
int main() {
    C0* p = new C30;
    printf("%d %d %d\n", p->id(), p->depth(), dynamic_cast<C10*>(p)->only10() + static_cast<C30*>(p)->only20() + static_cast<C30*>(p)->only30());
    printf("%d\n", typeid(*p) == typeid(C30));
    delete p;
    printf("%d\n", dead);
    C13 c;
    C0& r = c;
    printf("%d %d\n", r.id(), dynamic_cast<C14*>(&r) == nullptr);
}
