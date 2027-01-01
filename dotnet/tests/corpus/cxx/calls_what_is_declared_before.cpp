// A function calls what is declared before it, whatever better match comes later; members of a class too.
#include <cstdio>
int f(long) { return 1; }
int g() { return f(1); }
struct T { int m() { return f(1); } int o(); };
int T::o() { return f(1) + [] { return f(1); }(); }
int q() { return f('a'); }
int f(int) { return 2; }
int h() { return f(1); }
template <class X> int f(X) { return 5; }
int i() { return f('a') + f(1); }
namespace n {
int f(char) { return 3; }
inline int k() { return f(1); }
struct U { int m() const { return f(1); } struct V { int w() { return f(1); } }; };
int f(int) { return 4; }
}
template <class P> int call(P p) { return p(1); }
static int one(int) { return 6; }
int c() { return call(one); }
static int one(double) { return 7; }
int v = f(1);
int main() { printf("%d %d %d %d %d %d %d %d %d %d %d %d\n", g(), T().m(), T().o(), q(), h(), i(), n::k(), n::U().m(), n::U::V().w(), c(), v, one(1.0)); }
