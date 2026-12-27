#include <cstdio>
#include <string>
typedef unsigned u32;
struct E { int v; } e{5};
struct C { int a; C(int a, int b = 0) : a(a + b) {} C(const std::string& s) : a((int)s.size()) {} };
int main() {
    int k = 3; int* p = &k; char buf[4] = "ab";
    C o(u32(u32(e.v) == 5)), q(u32(k) + 1), r(int(k), 4), s(int(int(k) + 1)), t(std::string(buf, 2)), u(std::string(std::string(buf) + "c"));
    C v(*p + 0), w(int(int(*p) + 2)), x(int(sizeof(int)));
    int f(int(int)), g(int(a), int b), h(int (*)(int), int());
    int y(int(e.v)), z(int(int(k))), zz((int(k)));
    printf("%d %d %d %d %d %d %d %d %d %d %d %d\n", o.a, q.a, r.a, s.a, t.a, u.a, v.a, w.a, x.a, y, zz, (int)(sizeof(&z) / sizeof(void*)));
}
