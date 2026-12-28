#include <cstdio>
#include <utility>
struct A { int v=3; int get(this const A& s, int k=2){ return s.v*k; } void set(this A& s, int x){ s.v=x; } int by(this A s){ s.v++; return s.v; } 
 template<class S> auto&& val(this S&& s){ return std::forward<S>(s).v; } };
struct B : A { };
int main(){ A a; a.set(5); B b; auto fib=[](this auto self, int n)->int{ return n<2?n:self(n-1)+self(n-2); };
 int (*p)(const A&, int)=&A::get;
 printf("%d %d %d %d %d %d %d\n", a.get(), a.get(3), a.by(), a.v, b.val(), fib(10), p(a,1)); }
