// The conditional operator on A and const A gives const A, also when A is copied by a constructor of its own.
#include <cstdio>
#include <string>
#include <type_traits>
#include <utility>
struct A { int v = 0; A() = default; A(int v) : v(v) {} A(const A& o) : v(o.v + 10) {} A(A&& o) : v(o.v + 100) {} int f() { return 1; } int f() const { return 2; } };
static int gone;
struct D { int v; D(int v) : v(v) {} ~D() { gone++; } int f() { return 1; } int f() const { return 2; } };
struct P { int v; int f() { return 1; } int f() const { return 2; } };
template <class T> const T cmake() { return T(5); }
template <class T> T pmake() { return T(6); }
int which(A&&) { return 1; } int which(const A&) { return 2; } int which(const A&&) { return 3; }
template <class T> void all(int c) {
  const T k(7); T m(8); const T ck[1] = {T(9)};
  printf("%d%d%d%d ", (c ? pmake<T>() : cmake<T>()).f(), (c ? cmake<T>() : pmake<T>()).f(), (c ? pmake<T>() : pmake<T>()).f(), (c ? cmake<T>() : cmake<T>()).f());
  printf("%d%d%d%d%d\n", (c ? m : k).f(), (c ? k : pmake<T>()).f(), (c ? m : pmake<T>()).f(), (c ? cmake<T>() : m).f(), (c ? pmake<T>() : ck[0]).f());
  static_assert(std::is_same_v<decltype(c ? pmake<T>() : cmake<T>()), const T> && std::is_same_v<decltype(c ? pmake<T>() : m), T>);
}
int main(int c, char**) {
  all<A>(c); all<A>(0); all<D>(c); printf("%d\n", gone); all<P>(c);
  A x = c ? pmake<A>() : cmake<A>(), y = !c ? pmake<A>() : cmake<A>(); const A z = c ? pmake<A>() : pmake<A>();
  printf("%d %d %d\n", x.v, y.v, z.v); printf("%d%d%d\n", which(c ? pmake<A>() : cmake<A>()), which(c ? pmake<A>() : pmake<A>()), which(c ? cmake<A>() : cmake<A>()));
  const std::string s = "ab"; std::string t = "cd"; std::string u = (c ? std::string("x") : s) + (c ? s : std::string("y")); printf("%s\n", u.c_str());
}
