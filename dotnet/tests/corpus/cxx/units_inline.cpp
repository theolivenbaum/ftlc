#include "units_inline.h"
static Auto<5> s5; void b(); static int helper() { return 1; }
int cppfun(int x) { return x * 3; }
int main() { puts("main"); printf("%d %d\n", tl.v, ti); 
 printf("%d %d %d\n", both(), two(), local().g()); puts(nm<Anon>()); puts(nm<int>()); b();
 printf("%d %d %d\n", both(), two(), local().g()); puts(nm<Anon>()); puts(nm<int>()); printf("%d %d %d %d\n", priv, helper(), cppfun(4), 6);
 std::thread([]{ printf("th %d %d %d\n", tl.v, ti, 3); }).join();
 for (auto [k, v] : Reg::all()) printf("reg %d %d\n", k, v);
 Base* p = Base::make(2); printf("%d\n", p->id()); delete p; printf("%d\n", ++Holder<int>::get());
 printf("%d %s %d %d\n", adder(3)(4), cname(Col::G), EK, exp1(3)); }
