#include <cstdio>
#include <type_traits>
#include <utility>
// A function that returns a const class type gives a const object: it picks the const overloads, and it is copied, not moved.
struct A {
    int k = 1;
    A() = default;
    A(const A& o) : k(o.k + 10) {}
    A(A&& o) : k(o.k + 100) {}
    A& operator=(const A& o) { k = o.k + 1000; return *this; }
    A& operator=(A&& o) { k = o.k + 2000; return *this; }
    int f() { return 1; }
    int f() const { return 2; }
};
template <class T> struct traits { typedef const T L; static inline L get(const A& a) { return L(a); } };
template <class T> struct W {
    A a;
    typename traits<T>::L m() const { return traits<T>::get(a); }
    const A n() const { return a; }
    typename traits<T>::L o();
    int run() { return m().f() * 100 + n().f() * 10 + o().f(); }
};
template <class T> typename traits<T>::L W<T>::o() { return a; }
const A make() { return A(); }
A plain() { return A(); }
template <class T> int kind(T&&) { return std::is_const_v<T>; }
template <class T> int byvalue(T t) { return std::is_const_v<T> * 10 + t.f(); }
int g(A&&) { return 1; }
int g(const A&) { return 2; }
struct M { A a; M() : a(make()) {} };
int main(int c, char**) {
    typedef const A CA;
    W<A> w;
    printf("%d %d %d %d\n", w.run(), w.m().f(), traits<A>::L().f(), CA{}.f());
    A x = make(), y(make());
    auto z = make();
    A* p = new A(make());
    M m;
    printf("%d %d %d %d %d %d\n", x.k, y.k, z.k, p->k, m.a.k, z.f());
    x = make();
    y = plain();
    printf("%d %d\n", x.k, y.k);
    printf("%d %d %d %d %d\n", kind(make()), kind(plain()), byvalue(make()), g(make()), g(plain()));
    printf("%d %d\n", (c ? make() : make()).f(), (c ? plain() : plain()).f() + (c ? plain() : make()).f() * 10);
    A q[2] = {make(), plain()};
    std::pair<A, int> r{make(), 3};
    printf("%d %d %d\n", q[0].k, q[1].f(), r.first.k);
    static_assert(std::is_same_v<decltype(make()), const A>);
    delete p;
}
