// After a local 'using std::swap;' the class's own swap is still found; a function declared in the block hides it.
#include <utility>
#include <vector>
#include <cstdio>
#include <iterator>
namespace S { template <class T> void sw(T&, T&) { puts("generic"); } }
namespace N {
struct R { int v; friend void sw(R a, R b) { printf("own %d %d\n", a.v, b.v); } };
struct Q { int v; Q(int x) : v(x) {} Q(const Q&) = delete; Q& operator=(const Q&) = delete; };
void swap(Q& a, Q& b) { puts("Q's"); int t = a.v; a.v = b.v; b.v = t; }
struct P { int v; friend void swap(P& a, P& b) noexcept { puts("P's"); std::swap(a.v, b.v); } };
struct Range { int a[3]; }; int* begin(Range& r) { return r.a + 1; } int* end(Range& r) { return r.a + 3; }
}
template <class T> void exchange(T& a, T& b) { using std::swap; swap(a, b); }
template <class C> int total(C& c) { using std::begin; using std::end; int n = 0; for (auto i = begin(c); i != end(c); ++i) n += *i; return n; }
struct Box { N::P p; int k; void swap(Box& o) { using std::swap; swap(p, o.p); swap(k, o.k); } };
void hidden(int) { puts("global"); }
int main() {
  N::R r{1}, s{2}; { using S::sw; sw(r, s); sw(N::R{3}, N::R{4}); int a = 1, b = 2; sw(a, b); }
  N::Q q(1), w(2); exchange(q, w); printf("%d\n", q.v);
  N::P p{1}, t{2}; exchange(p, t); printf("%d\n", p.v);
  Box x{{1}, 2}, y{{3}, 4}; x.swap(y); printf("%d %d\n", x.p.v, x.k);
  N::Range g{{1, 2, 3}}; int h[] = {4, 5}; printf("%d %d\n", total(g), total(h));
  std::vector<bool> c{true, false, false}; { using std::swap; swap(c[0], c[1]); swap(c[1], c[2]); } printf("%d%d%d\n", (int)c[0], (int)c[1], (int)c[2]);
  void sw(N::R, int); { void hidden(int); hidden(1); }
}
