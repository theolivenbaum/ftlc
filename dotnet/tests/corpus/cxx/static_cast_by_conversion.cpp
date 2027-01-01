// static_cast to a reference goes through an explicit conversion function, a base's too.
#include <cstdio>
struct H { int v = 4; };
struct Holder { explicit operator const H&() const { return h; } explicit operator H&() { return h; } H h; };
struct D : Holder { int f() const { return static_cast<const H&>(*this).v; } };
int main() { D d; static_cast<H&>(d).v = 7; const Holder& c = d; printf("%d %d %d\n", d.f(), static_cast<const H&>(c).v, ((const H&)c).v); }
