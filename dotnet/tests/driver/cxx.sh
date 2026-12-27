cat > e.cpp <<'E'
#include <string>
#include <vector>
namespace n { foo bar; int good() { return bar + 1; } }
template <class T> T twice(T t) { return t * 2; }
struct V { virtual void a() = 0; };
int f1() { V v; return 1; }
void f2() { twice(std::string("a")); std::vector<int> v; v.push_bak(1); }
int f3( { return 1; }
struct C { int p; C(int); }; C::C(int) : nomem(3) { qq(); }
int main() {
  auto w = unknown(3);
  w.foo();
  int k = 3
  k++;
  try { int q = "s"; } catch (int) { zork(); }
  return k + kk;
}
E
try -c e.cpp
printf 'int f(int x) pre(x > 0) post(r: r > 3); int main() { return f(0); }' > a.cpp
printf 'int f(int x) pre(x > 0) post(r: r > 3) { return x + 3; }' > b.cpp
printf '#include <contracts>\n#include <cstdio>\nvoid handle_contract_violation(const std::contracts::contract_violation& v) { puts(v.comment()); }' > c.cpp
for f in a b c; do try -std=c++26 -fcontract-evaluation-semantic=observe -c $f.cpp; done
try a.o b.o c.o -o p
launch ./p
try -std=c++23 b.cpp
try -std=c++26 -fcontract-evaluation-semantic=maybe b.cpp
printf 'import foo;\n' > m.cpp
try m.cpp
