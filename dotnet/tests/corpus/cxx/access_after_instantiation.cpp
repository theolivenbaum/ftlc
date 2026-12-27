#include <cstdio>
#include <type_traits>
template <class T> concept trait = requires { typename T::type; };
template <trait T> using _t = typename T::type;
template <class T> struct bm { T t; bm() = default; explicit bm(T t) : t(t) {} };
struct ra {
 private:
  template <class T> static bm<T> m2(long); template <class T> static typename T::mixin m2(int);
  template <class C> struct mb { using type = decltype(ra::m2<C>(42)); };
 public:
  template <class C> using mbt = _t<mb<C>>;
  template <class R> static auto bc(R& r) -> decltype(r.begin_cursor()) { return r.begin_cursor(); }
};
template <class F> class iv { friend ra; struct cursor; F f; struct cursor { int i; struct mixin : bm<cursor> { mixin() = default; using bm<cursor>::bm; int z() const { return this->t.i; } }; }; cursor begin_cursor() const { return {f}; } public: iv(F f) : f(f) {} };
int main() { iv<int> v(3); using C = decltype(ra::bc(v)); ra::mbt<C> m(ra::bc(v)); printf("%d\n", m.z()); }
