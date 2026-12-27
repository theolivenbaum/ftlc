# The original's C++ warnings about lifetimes, copies, classes and what is never used; every line that has none is part of the test.
cat > life.cpp <<'EOF'
#include <string>
#include <vector>
#include <memory>
#include <string_view>
#include <span>
#include <optional>
#include <expected>
#include <system_error>
#include <mutex>
#include <cstdio>
#include <cstdlib>
#include <map>
#include <unistd.h>
void take(std::string&&) { }
void look(std::string&& s) { std::printf("%s", s.c_str()); }
void val(std::string s) { std::printf("%s", s.c_str()); }
void lookc(const std::string&) { }
std::string a1() { std::string s = "a"; std::string t = std::move(s); return s + t; }
std::string a2() { std::string s = "a"; take(std::move(s)); return s; }
std::string a3() { std::string s = "a"; look(std::move(s)); return s; }
std::string a4() { std::string s = "a"; val(std::move(s)); std::printf("%s", s.c_str()); return "x"; }
std::string a5() { std::string s = "a"; lookc(std::move(s)); return s; }
std::string a6() { std::string s = "a"; val(std::move(s)); s = "b"; return s; }
std::string a7(std::string p, bool b) { if (b) val(std::move(p)); return p; }
std::string a8(std::string p) { std::vector<std::string> v; v.push_back(std::move(p)); v.push_back(p); return p; }
struct M { M(); M(M&&); M(const M&); int x; };
struct D { D(); D(D&&) = default; int x; };
int a9() { M m; M n = std::move(m); return m.x + n.x; }
int a10() { D m; D n = std::move(m); return m.x + n.x; }
int a11() { std::unique_ptr<int> p; auto q = std::move(p); return *p + *q; }
int a12() { std::vector<int> v{1}; auto w = std::move(v); return v[0] + w[0]; }
int a13() { std::vector<int> v{1}; auto w = std::move(v); return v.size() + w[0]; }
template<class T> int a14(T t) { T u = std::move(t); int unused; return t.size() + u[0] + t[0]; }
int i1() { std::vector<int> v{1,2}; auto it = v.begin(); v.push_back(3); return *it; }
int i2() { std::vector<int> v{1,2}; int& r = v[0]; v.push_back(3); return r; }
int i3() { std::vector<int> v{1,2}; int* p = &v[0]; v.clear(); return *p; }
int i4() { std::vector<int> v{1,2}; for (int x : v) if (x) v.push_back(x); return 0; }
int i5() { std::vector<int> v{1,2}; for (auto it = v.begin(); it != v.end(); ++it) v.push_back(*it); return 0; }
int i6() { std::vector<int> v{1,2}; for (auto it = v.begin(); it != v.end(); ) it = v.erase(it); return 0; }
int i7() { std::vector<int> v{1,2}; int r = v[0]; v.push_back(3); return r; }
int i8() { std::vector<int> v; v.reserve(9); int& r = v[0]; v.push_back(3); return r; }
int d1() { std::string_view v = std::string("x"); return v.size(); }
int d2() { std::string s; std::string_view v = s + "x"; std::string_view w(s + "y"); return v.size() + w.size(); }
int d3() { std::string s; std::string_view v = s; return v.size(); }
int d4() { std::span<const int> v = std::vector<int>{1}; return v.size(); }
struct R { const long& r; R(int x) : r(x) { } };
struct R2 { const std::string& r; R2(const char* x) : r(x) { } R2(const std::string& s) : r(s) { } };
std::optional<int> o() { return 1; }
std::expected<int, int> ex() { return 1; }
std::error_code ec() { return {}; }
struct Mem { std::optional<int> f() { return 1; } };
void u1() { o(); ex(); ec(); (void)o(); Mem m; m.f(); }
std::mutex mx;
void g1() { std::lock_guard<std::mutex>{mx}; std::lock_guard{mx}; }
void g2() { std::unique_lock<std::mutex> (mx); }
struct G { int& c; G(int& x) : c(x) { ++c; } ~G() { --c; } };
int g3() { int n = 0; G{n}; { G g{n}; } return n; }
struct Own { int* p; Own() : p(new int) { } ~Own() { delete p; } };
struct Fd { int fd; ~Fd() { close(fd); } };
struct Fr { void* m; ~Fr() { std::free(m); } Fr(const Fr&) = delete; };
void own(Own o) { }
void r1() { Own a; Own b = a; own(a); Own c; c = a; Fd f{1}; Fd g = f; }
int main() { a14(std::vector<int>{1}); R r(1); R2 q("x"); return 0; }
EOF
cat > classes.cpp <<'EOF'
#include <vector>
#include <string>
#include <cstring>
struct P1 { char a; long b; char c; };
struct P2 { long b; char a; char c; };
struct P3 { char a; void* p; int i; char x[3]; double d; };
class PV { public: int a; private: char q; long l; char z; public: int s() { return a + q + l + z; } };
typedef struct { char a; long b; char c; } PT;
template<class T> struct PX { char a; T b; char c; };
struct Outer { struct In { char a; long b; char c; }; };
PX<long> px; PT pt; P1 p1 = { 1, 2, 3 };
struct E1 { int x; ~E1() {} };
struct E2 { std::string x; ~E2() {} };
struct E3 { int x; ~E3() { x = 0; } };
struct N1 { int* p; N1() : p(0) { } N1(const N1& o) : p(new int(*o.p)) { } N1(N1&& o) : p(o.p) { o.p = nullptr; } };
struct N2 { std::string s; N2() { } N2(const N2& o) : s(o.s) { } N2(N2&& o) : s(std::move(o.s)) { } };
struct N3 { int* p; N3() : p(0) { } N3(const N3& o) : p(new int(*o.p)) { } N3(N3&& o) noexcept : p(o.p) { o.p = nullptr; } };
struct N4 { int* p; N4() : p(0) { } N4(const N4& o) : p(new int(*o.p)) { } N4(N4&& o) : p(new int) { } };
std::vector<N1> n1; std::vector<N2> n2; std::vector<N3> n3; std::vector<N4> n4;
class F1 { int unused1; int w; int r; int unused_x; int _u; public: F1() : w(1), r(2) { w = 3; } int g() { return r; } };
class F2 { int zz; public: int k; };
class F3 { int aa; int bb; public: void s() { std::memset(this, 0, sizeof(F3)); } };
class F4 { int only; };
class F5 { static int st; std::string str; int* ptr; bool flag = false; int arr[4]; };
struct F6 { int pub1; int pub2; int pub3; };
int main() { F1 f; n1.push_back({}); n2.push_back({}); n3.push_back({}); n4.push_back({}); F6 g; g.pub1 = 1; return f.g() + g.pub2; }
EOF
cat > uses.cpp <<'EOF'
#include <vector>
#include <string>
#include <map>
#include <iostream>
#include <algorithm>
#include <set>
#include <list>
#include <unordered_map>
struct Big { int a[40]; };
struct Pt { int x, y; Pt(int a, int b) : x(a), y(b) { } };
int c1(std::vector<std::string>& v) { int n = 0; for (auto s : v) n += s.size(); return n; }
int c2(std::vector<Big>& v) { int n = 0; for (const auto s : v) n += s.a[0]; for (auto s : v) { s.a[0] = 1; n += s.a[0]; } return n; }
int c3(std::map<std::string, int>& m) { int n = 0; for (const std::pair<std::string, int>& p : m) n += p.second; for (const auto& p : m) n += p.second; return n; }
int c4(std::vector<const char*>& m) { int n = 0; for (const std::string& p : m) n += p.size(); return n; }
std::string r1() { std::string s = "a"; s += "b"; return std::move(s); }
std::string r2(std::string s) { s += "b"; return std::move(s); }
int p1(std::string s) { return s.size(); }
int p2(std::vector<int> s, Big b) { return s.size() + b.a[1]; }
int p3(std::string s) { s += "x"; return s.size(); }
void e1() { for (int i = 0; i < 3; i++) std::cout << i << std::endl; }
void e2() { int i = 3; while (i--) { std::cout << i << std::endl; } }
std::string k1(std::vector<std::string>& v) { std::string s; for (auto& x : v) s = s + x; for (auto& x : v) { s = s + x + ","; } return s; }
std::string k2(std::vector<std::string>& v) { std::string s; for (auto& x : v) { s = s + x + s; } s = s + "a"; return s; }
void q1() { std::vector<Pt> v; v.push_back(Pt(1, 2)); v.emplace_back(Pt(1, 2)); v.push_back(Pt{1, 2}); v.push_back({1, 2}); std::vector<std::string> w; w.push_back(std::string("a")); }
int l1(std::map<int, int>& m, int k) { if (m.count(k)) return m[k]; return 0; }
int l2(std::map<int, int>& m, int k) { if (m.find(k) != m.end()) { return m.at(k); } if (m.contains(k)) { m[k]++; } return 0; }
int l3(std::unordered_map<std::string, int>& m, std::string k) { if (m.count(k) > 0) { k += "a"; return m[k]; } return 0; }
void mv(const std::string& a, int b) { std::string t = std::move(a); std::vector<std::string> v; v.push_back(std::move(a)); int c = std::move(b); (void)c; }
int cs(std::vector<int>& v, std::string& s, std::list<int>* l) { if (v.size() == 0) return 1; if (s.length() > 0) return 2; if (!l->size()) return 3; if (v.size()) return 4; if (0 < v.size()) return 5; if (v.size() >= 1) return 7; return v.size() == 1; }
int uc(std::set<int>& s, std::string& t, std::map<int, int>& m) { if (s.find(3) != s.end()) return 1; if (s.count(3)) return 2; if (t.find("ab") == std::string::npos) return 3; if (m.end() == m.find(2)) return 4; return s.count(1) == 0; }
struct Cz { int n; int size() const { return n; } bool empty() const { return size() == 0; } };
int cz(Cz& c) { if (c.size() == 0) return 1; auto f = [&](std::vector<int>& z) { return z.size() == 0; }; std::vector<int> z; return f(z); }
struct Bc { int x; bool operator<(const Bc& o) const { return x <= o.x; } };
bool operator>(const Pt& a, const Pt& b) { return a.x >= b.x; }
void bc(std::vector<int>& v) { std::sort(v.begin(), v.end(), [](int a, int b) { return a <= b; }); auto lt = [](int a, int b) { return !(a < b); }; std::stable_sort(v.begin(), v.end(), lt); std::sort(v.begin(), v.end(), [](int a, int b) { return a < b; }); }
int main() { }
EOF
cat > unused.cpp <<'EOF'
#include <cstdio>
#include <vector>
int a1() { return 1; }
static int a2() { return a1(); }
inline int a3() { return a2(); }
struct S { int m() { return 1; } int n() { return m(); } void used() { } virtual void v() { } int b, c; char d; static void st() { } };
namespace N { int f() { return 2; } namespace { int g() { return 2; } } }
template<class T> int t(T) { return 1; }
constexpr int ce() { return 1; }
[[maybe_unused]] int mu() { return 1; }
int rec(int n) { return n ? rec(n - 1) : 0; }
int cnd() { return 1; }
int un() { return 1; }
int over(int) { return 1; }
int over(long) { return 1; }
struct [[deprecated]] Old { int x; Old* next; Old() { } Old(int) { } Old f(Old); };
struct [[deprecated("use New")]] Old2 { int x; };
class [[deprecated]] Old3;
Old glob;
void g(Old2 o, Old2* p) { }
struct D : Old { };
struct H { Old2 m; };
template<class T> struct TT { Old2 o; T t; };
std::vector<Old2> vo;
using A = Old2; typedef Old2 B;
int main() { S s; s.used(); if (0) cnd(); (void)sizeof(un()); over(1); Old o(1); auto q = Old(2); Old2 r{1}; auto r2 = Old2{1}; s.b = 1; Old2 *np = new Old2; A aa; TT<int> tt; return (int)sizeof(Old2); }
EOF
cat > instances.cpp <<'EOF'
#include <vector>
#include <string>
template<class T> int f(T t) { int unused = 1; T c; std::vector<int> v{1}; int& r = v[0]; v.push_back(1); return r + t; }
template<class T> struct S { int g() { int un2 = 0; std::string s = "a"; std::string t = std::move(s); return s.size() + s[0]; } T x; };
int main() { auto l = [](auto x) { int vv = 1; return x; }; l(1); l(2l); f(1); f(2l); S<int>().g(); S<long>().g(); auto m = [] { int ww = 1; std::vector<int> v; if (v.size() == 0) return 1; return 2; }; m(); }
EOF
cat > strings.cpp <<'EOF'
void take(char*);
int pick(char*) { return 1; }
int pick(const char*) { return 2; }
char* a = "abc";
int main() { char* p = "abc"; const char* q = "abc"; char b[] = "abc"; take("x"); return pick("abc") + p[0] + q[0] + b[0]; }
EOF
try -Wall -c life.cpp -o life.o
try -Wall -c classes.cpp -o classes.o
try -std=c++23 -Wall -Wextra -Wperf -c uses.cpp -o uses.o
try -std=c++17 -Wall -c uses.cpp -o uses.o
try -Wall unused.cpp -o unused
try -Wall -c instances.cpp -o instances.o
try -c strings.cpp -o strings.o
