// Sequencing that C++17 fixes: assignment right to left; <<, [], braces and && left to right; and how long temporaries live.
#include <cstdio>
#include <vector>
int p(int x) { printf("%d ", x); return x; }
struct Loud { int v; Loud(int v) : v(v) { printf("+%d ", v); } ~Loud() { printf("-%d ", v); } };
struct Out { Out& operator<<(int x) { printf("[%d] ", x); return *this; } };
Out& operator<<(Out& o, const Loud& l) { printf("{%d} ", l.v); return o; }
struct Pair { int a, b; };
struct Holder { const Loud& l; int k; };
struct Assigned { Assigned& operator=(int x) { printf("=%d ", x); return *this; } };
Assigned& at(Assigned& a) { printf("at "); return a; }
int main() {
  int a[4] = {};
  a[p(1)] = p(2); a[p(1)] += p(3); puts("");
  Assigned s; at(s) = p(4); puts("");
  Out o; o << p(1) << p(2) << Loud(3) << p(4); puts("");
  Pair q{p(5), p(6)}; std::vector<int> v{p(7), p(8), p(9)}; printf("%d %d %zu\n", q.a, q.b, v.size());
  { Holder h{Loud(1), p(2)}; printf("in %d ", h.l.v); } puts("");
  { const Loud& r = Loud(4); printf("in %d ", r.v); } puts("");
  { int k = Loud(5).v + 1; printf("in %d ", k); } puts("");
  printf("%d\n", p(0) && p(1)); printf("%d\n", (p(3), p(4)));
}
