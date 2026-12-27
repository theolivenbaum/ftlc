#include "units_const.h"
const int& lr = next(); const S& ls = S(next()); const int* const pp = new int(next());
static const std::initializer_list<int> il = {next(), 5}; static const int arr[3] = {next(), 2, next()};
const struct { int x; const char* s; } anon = {next(), "q"};
int f() { static const int k = next(); static const S s(next()); static const int& r = next(); static const int t[2] = {next(), 3}; static const std::initializer_list<S> q = {S(next()), 4}; return (k > 0) + (s.v > 0) + (r > 0) + (t[0] > 0) + (q.begin()->v > 0) + (q.begin()[1].v == 4); }
int main() { em.b++; bool ok = ea > 0 && es.v > 0 && er > 0 && et > 0 && ia > 0 && is.v > 0 && H<int>::a > 0 && H<int>::s.v > 0 && H<int>::b > 0 && H<char>::s.v > 0 && tv<int> > 0;
 printf("%d %d %d %d %d %d %d %s %d\n", ok, em.b, lr > 0, ls.v > 0, *pp > 0, *il.begin() > 0, (arr[0] > 0) + (arr[2] > 0), anon.x > 0 ? anon.s : "bad", f() + f()); printf("%d\n", other()); }
