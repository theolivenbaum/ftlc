#include <cstdio>
class B { public: class It { int v; public: It(int x) : v(x) {} friend class B; friend auto tc(It i) -> int; friend It ad(It i, int n); }; friend auto tc(It i) -> int { return i.v; } friend It ad(It i, int n) { return It(i.v + n); } It b() { return It(4); } };
int main() { printf("%d\n", tc(ad(B().b(), 2))); }
template <class T> struct Q { T t; friend void same(int); friend int own(Q q) { return q.t; } };
struct Z { static const int k = 9; friend int zed(Z); }; struct Z2 { static const int k = 8; friend int zed(Z) { return k; } };
static int u() { Q<int> a{1}; Q<char> b{2}; return own(a) + own(b) * 10 + zed(Z()) * 100; } static int v = printf("%d\n", u());
