// The count of uncaught exceptions while a handler's parameter is copied; destructors that throw in arrays;
// a delegating constructor that throws; objects through '...'.
#include <cstdarg>
#include <cstdio>
#include <exception>
struct A {
  int i;
  A(int i) : i(i) { printf("A%d\n", i); }
  A(const A& o) : i(o.i + 10) { printf("copy %d %d\n", i, std::uncaught_exceptions()); }
  ~A() { printf("~A%d %d\n", i, std::uncaught_exceptions()); }
};
struct Thrower { int n; Thrower(); ~Thrower() noexcept(false) { printf("~Thrower %d\n", n); if (n == 1) throw 5; } };
int made;
Thrower::Thrower() : n(made++) {}
struct Del { A a; Del(int x) : a(x) {} Del() : Del(7) { throw 1; } ~Del() { puts("~Del"); } };
struct X { int v; X(int v) : v(v) {} X(const X& o) : v(o.v + 1) {} ~X() { printf("~X%d\n", v); } };
int main() {
  try { throw A(1); } catch (A a) { printf("in %d\n", a.i); }
  try { throw A(2); } catch (const A& a) { printf("in %d\n", a.i); }
  try { Thrower t[3]; } catch (int e) { printf("caught %d\n", e); }
  try { Del d; } catch (int e) { printf("caught %d\n", e); }
}
