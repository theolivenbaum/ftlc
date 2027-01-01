// Operators that the standard has as templates outside of their classes take no conversions: one candidate, not two.
#include <cstdio>
#include <list>
#include <map>
#include <string>
#include <type_traits>
#include <vector>
struct J { int k; J(const std::string& s) : k((int)s.size()) {} J(const std::list<int>& l) : k((int)l.size()) {} J(int k) : k(k) {}
  template <class T> requires(!std::is_same_v<T, J>) operator T() const { return T(); }
  bool operator==(const J& o) const { return k == o.k; } };
template <class A, class B> concept Eq = requires(const A& a, const B& b) { a == b; };
struct S { operator std::string() const { return "s"; } };
int main() { J j(1); const std::string s = "a"; std::list<int> l{1};
  printf("%d %d %d %d\n", j == s, s == j, j == l, l == j);
  printf("%d %d\n", Eq<S, std::string>, Eq<S, S>); }
