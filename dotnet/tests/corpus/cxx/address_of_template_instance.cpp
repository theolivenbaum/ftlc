// The address of a function template's instance deduces a pointer; an object before a static member runs.
#include <cstdio>
#include <typeinfo>
template <typename T> const char* pt(const T&) { return typeid(T).name(); }
template <typename T> const char* pf(T&&) { return typeid(T).name(); }
template <typename T> const char* pv(T) { return typeid(T).name(); }
void pp1(int) {}
template <class X> void pp2(X) {}
template <typename> struct A { A& active() { flag++; static A a; return a; } static void foo() {} static void bar() {} static void bar(int) {} int m; static inline int flag; };
void (*baz())() { A<int> a; return &a.active().foo; }
int main() {
  puts(pt(&pp1)); puts(pt(&pp2<int>)); puts(pt(pp2<int>)); puts(pf(&pp2<int>)); puts(pf(pp2<int>)); puts(pv(pp2<int>)); puts(pv(&pp2<int>)); printf("%d\n", pt(&pp1) == pt(&pp2<int>));
  baz(); printf("%d\n", A<int>::flag);
}
