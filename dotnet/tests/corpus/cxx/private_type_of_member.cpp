// The type before the declarator of a member defined outside its class may be a private one of the class; declarations
// without a name may be the whole body of an if or a for.
#include <cstdio>
class A { struct P { int v; }; static P* p; static P q; public: static P* get(); static P make(); static int n(); };
A::P* A::p = nullptr; A::P A::q = {4}; A::P* A::get() { return p ? p : &q; } auto A::make() -> P { return {2}; }
template <class T> class B { struct P { T v; }; static P* p; static P q; using U = T; public: static P* get(); static U two(P* = nullptr); };
template <class T> typename B<T>::P* B<T>::p = nullptr; template <class T> typename B<T>::P B<T>::q = {5};
template <class T> typename B<T>::P* B<T>::get() { return p ? p : &q; } template <class T> typename B<T>::U B<T>::two(P* x) { return x ? x->v : 2; }
template <> typename B<char>::U B<char>::two(P*) { return 'c'; }
template <> typename B<long>::P* B<long>::p = nullptr;
int main() { printf("%d %d %d %d %c %ld\n", A::get()->v, A::make().v, B<int>::get()->v, B<int>::two(), B<char>::two(), B<long>::get()->v); if (A::get()) static_assert(sizeof(int) == 4); else using namespace std; for (int i = 0; i < 2; i++) static_assert(true, "x"); }
