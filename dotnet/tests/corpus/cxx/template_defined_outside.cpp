// Function templates declared in a namespace, defined outside it, seeing the namespace's names.
#include <cstdio>
namespace lib
{
int help(int x) { return x + 1; }
template <class T> struct Box { T v; };
template <class T> int g(T);
template <class T, int N> int g(T, Box<T> (&)[N]);
template <class T> Box<T> make(const T&);
namespace deep { template <class... A> int count(A...); }
}
template <class T> int lib::g(T t) { return help(t); }
template <class T, int N> int lib::g(T t, Box<T> (&b)[N]) { return help(t) * N + b[0].v; }
template <class T> lib::Box<T> lib::make(const T& t) { return Box<T>{t}; }
template <class... A> int lib::deep::count(A... a) { return help(sizeof...(a)); }
int main()
{
    lib::Box<int> b[3]{{4}, {5}, {6}};
    printf("%d %d %d %d\n", lib::g(1), lib::g(2, b), lib::make(7).v, lib::deep::count(1, 'c', 2.0));
}
