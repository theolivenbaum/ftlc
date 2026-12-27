#include <cstdio>
#include <initializer_list>
#include <string>
struct S { int v; S(int v) : v(v) {} ~S() { printf("~S%d\n", v); v = -1; } };
struct R { const S& s; const int& i; std::initializer_list<int> l; };
int n = 1; int next() { return n++; }
R g{S(next()), next(), {next(), next()}};
static const std::initializer_list<std::string> w = {"a" + std::to_string(next()), "b"};
int f(int x) { static int& r = x; static const int& q = x; r++; return x + q; }
int k() { int loc = next(); static R t{S(next()), loc, {next(), 7}}; static std::initializer_list<S> u = {next(), next()}; static thread_local std::initializer_list<int> z = {next(), next()}; char pad[200]; for (char& c : pad) c = 1;
 int r = t.s.v * 10000 + t.l.begin()[0] * 1000 + u.begin()[1].v * 100 + z.begin()[0]; return r + pad[3]; }
int main() { printf("%d %d %d %d\n", g.s.v, g.i, g.l.begin()[0], g.l.begin()[1]); printf("%s %s\n", w.begin()[0].c_str(), w.begin()[1].c_str()); printf("%d\n", f(5)); int a = k(); printf("%d %d\n", a, k()); }
