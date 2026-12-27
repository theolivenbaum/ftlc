#include <cstdio>
#include <vector>
#define INL inline __attribute__((always_inline))
template <class C, class... A> struct St { static constexpr int desc = 5; };
template <class C> struct Args { int d; constexpr INL Args(int d) : d(d) {}
  template <class... A> constexpr INL Args(
      const St<C, A...>& s)
      : Args(St<C, A...>::desc) {} };
struct Opt { static constexpr int bucket_max = 3; int f; };
template <int N> struct V { int v = N; };
template <class S> struct JP { S s; JP(S s) : s(s) {} JP(int a, int b); friend struct Js; };
namespace n { template <class T> class jptr; template <class S> struct bj { using json_pointer = ::n::jptr<S>; int m; json_pointer f() const; }; using js = bj<long>;
template <class T> class jptr { T t; public: explicit jptr(T t = 0) : t(t) {} T get() const { return t; } }; }
struct KV { int k; };
struct It { std::vector<KV>::const_iterator i; const KV* operator->() const { return i.operator->(); } const KV& operator*() const { return i.operator*(); } It& operator++() { i.operator++(); return *this; } };
int main() { St<int, char> s; Args<int> a(s); auto o = Opt{}; V<decltype(o)::bucket_max> v; V<decltype(o)::bucket_max + 1> w; printf("%d %d %d\n", a.d, v.v, w.v); printf("%ld\n", n::js::json_pointer(7).get()); std::vector<KV> k{{1}, {2}}; It i{k.begin()}; ++i; printf("%d %d\n", i->k, (*i).k); }
