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

cat > warn.cpp <<'EOF'
#include <cstdio>
#include <string>
#include <vector>
struct Base { virtual ~Base() = default; virtual int f(int) const; virtual void g(); };
struct D : Base {
    int a, b;
    D() : b(1), a(b) { h(); }
    int f(long) const;
    void g();
    virtual void h();
    ~D() override;
};
struct D2 : D { void h() override; };
struct NoVirt { virtual void g(); };
struct [[nodiscard]] Status { int v; };
Status check();
int& local() { int l = 1; return l; }
std::string_view view() { return std::string("abc"); }
double third(int a) { return a / 3; }
void all(NoVirt* p, const std::vector<int>& v) {
    delete p;
    check();
    v.empty();
    for (int i = 0; i < v.size(); i++) printf("%s\n", v[i]);
    auto k = [](int q) { int w; return q; };
    try { k(1); } catch (D d) { }
}
template <class T> T instance(T t) { if (t < 0) return 1; return t; }
unsigned ok = instance(3u);
int main() { D d; }
EOF
try -Wall -c warn.cpp -o warn.o
try -Wall -Werror=reorder -Wno-missing-override -c warn.cpp -o warn.o
try -w -c warn.cpp -o warn.o
