// using B::B where B is a template parameter, an alias or a pack: the constructors of the class it stands for.
#include <cstdio>
struct S { int k; S(int k = 7) : k(k) {} }; namespace n { struct Q { int q; Q(int a, int b) : q(a * b) {} }; template <class T> struct V { T v; V(T v) : v(v) {} V(T, T b) : v(b) {} }; }
template <class D, class B = S> struct C : B { using B::B; }; template <class B> struct E : n::V<B> { using n::V<B>::V; }; template <class B> struct F : n::V<B> { using Base = n::V<B>; using Base::Base; }; struct A : C<int> { using C::C; }; struct G : C<int, n::Q> { using C<int, n::Q>::C; }; using Al = n::Q; struct H : Al { using Al::Al; }; template <class... B> struct M : B... { using B::B...; };
int main() { A a(3); C<int> c(4); G g(2, 3); H h(4, 5); E<int> e(1, 2); F<char> f('x'); C<char> d; M<n::V<int>> m(8); printf("%d %d %d %d %d %c %d %d\n", a.k, c.k, g.q, h.q, e.v, f.v, d.k, m.v); }
