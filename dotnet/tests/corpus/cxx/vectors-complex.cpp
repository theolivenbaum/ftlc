// Vector types and complex numbers in C++: attributes on types, lists, operators, bindings, constants, templates over them.
#include <cstdio>
typedef int v4si __attribute__((vector_size(16)));
using v4f [[gnu::vector_size(16)]] = float;
static v4si table = {1, 2, 3, 4};
constexpr _Complex int ci{1, 2};
static_assert(__real__ ci == 1 && __imag__ ci == 2);

template <class V> auto sum(const V& v) { auto s = v[0]; for (unsigned i = 1; i < sizeof(V) / sizeof(v[0]); i++) s += v[i]; return s; }
struct Holder { v4si v; int n; Holder(int a, int b) : v{a, b}, n(a) {} };
struct Pt { v4f at; Pt operator+(const Pt& o) const { return {at + o.at}; } };

void show(v4si v) { printf("%d %d %d %d\n", v[0], v[1], v[2], v[3]); }

int main() {
    v4si a = {4, 3, 2, 1}, b = table + a;
    show(b);
    show(a > table);
    show(a > table ? a : -table);
    show(~a);
    show(!(a - a[1]));
    a[2] = 7;
    a += 1;
    show(a * table % 5);
    printf("%d\n", sum(a));
    Holder h(5, 6);
    show(h.v);
    Pt p{{1, 2, 3, 4}}, q = p + p;
    printf("%g %g\n", sum(q.at), q.at[3]);
    auto [x, y, z, w] = b;
    x = 9;
    printf("%d %d %d\n", x, w, b[0]);
    auto& [r0, r1, r2, r3] = b;
    r1 = 8;
    printf("%d %d\n", b[1], r3);
    __complex__ double c = {1.0, 2.0}, d = c * c;
    auto [re, im] = d;
    printf("%g %g %d\n", re, im, c != d);
    c /= 2;
    __real__ c = 10;
    printf("%g %g %d\n", __real__ c, __imag__ ~c, !c);
    v4f f = __builtin_convertvector(b, v4f);
    printf("%g\n", sum(f));
}
