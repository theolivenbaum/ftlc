#include "units_inline.h"
int side() { return 77; }
thread_local T tl(9); thread_local int ti = side(); static Auto<5> s5b; static Auto<6> s6; static int helper() { return 2; }
void b() { priv++; printf("b %d %d %d %d\n", both(), two(), local().g(), helper()); puts(nm<Anon>()); puts(nm<int>()); printf("%d\n", ++Holder<int>::get()); }
Base::~Base() { puts("~Base"); } namespace { struct Impl : Base { int k; Impl(int k):k(k){} int id() const override { return k; } }; }
Base* Base::make(int k) { return new Impl(k); }
std::function<int(int)> adder(int a) { return [a](int b) { return a + b; }; }
const char* cname(Col c) { return c == Col::G ? "G" : "R"; } extern const int EK = 12;
template<class T> int exp1(T t) { return t * 2; } template int exp1<int>(int);
