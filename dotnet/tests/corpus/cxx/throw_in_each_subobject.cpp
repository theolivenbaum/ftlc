#include <cstdio>
#include <new>
// Every construction counts down; the one that reaches 0 throws. A log shows the order.
static int fuse, live, copies_only;
static char logb[4000]; static int lp;
static void put(char c, int k) { lp += sprintf(logb + lp, "%c%d", c, k); }
static void step() { if (fuse && --fuse == 0) throw 1; }
template <int K> struct P {
    int v = K;
    P() { step(); ++live; put('+', K); }
    P(const P& o) : v(o.v) { step(); ++live; put('c', K); }
    P(P&& o) : v(o.v) { step(); ++live; put('m', K); }
    P& operator=(const P&) { step(); put('=', K); return *this; }
    P& operator=(P&&) { step(); put('~', K); return *this; }
    ~P() { --live; put('-', K); }
};
struct A1 : virtual P<1> {};
struct A2 : virtual P<1>, virtual P<2> {};
struct A3 : virtual P<1>, P<3> {};
struct A4 : virtual P<1>, virtual P<2>, P<3> { P<4> m; P<5> a[3]; };
struct A5 : A3 { P<6> m; };
struct A6 : virtual A3 { P<6> m; };              // virtual base with a virtual base
struct A7 : virtual A4, virtual P<7> { P<8> m; };
struct A8 : A6, P<9> { P<8> a[2][2]; };
struct A9 { A4 m; A3 a[2]; P<9> z; };
struct A10 { A7 a[2]; };
struct A11 { P<1> a[10]; A3 b[9]; };
struct A12 : virtual P<1> { A6 m; A1 n; };
struct U3 : virtual P<1>, P<3> { U3() {} U3(int) {} };
struct A13 : U3 { using U3::U3; P<4> m; };
struct A14 : virtual U3 { using U3::U3; P<4> m; };
struct A15 : A14 { using A14::A14; P<5> m; };
struct U16 : virtual A3, P<4> { P<5> m; U16() {} U16(const U16& o) : P<1>(o), A3(o), P<4>(o), m(o.m) {} };
struct A16 : U16 { P<6> n; };
struct A17 : virtual P<1> { virtual ~A17() {} virtual int f() { return 1; } P<2> m; };
struct A18 : A17, virtual P<3> { P<4> n; int f() override { return 2; } };
struct A19 : virtual A1, virtual A2, A3 { P<6> m; };
struct A20 : virtual P<1> { P<2> m = P<2>(); P<3> n{}; };
struct A21 : virtual P<1> { union { int i; float g; }; P<2> big[70]; };
template <class F> void sweep(const char* what, F f) {
    printf("%s\n", what);
    for (int n = 1; n < 400; ++n) {
        live = 0, lp = 0, logb[0] = 0, fuse = n;
        bool thrown = false;
        try { f(n); } catch (int) { thrown = true; }
        unsigned h = 5381; for (int i = 0; i < lp; ++i) h = h * 33 + (unsigned char)logb[i];
        if (n < 14) printf(" %d live %d %.90s %x\n", n, live, logb, h); else if (live || n % 8 == 0) printf(" %d live %d %x\n", n, live, h);
        if (!thrown) break;
    }
}
template <class T> void all(const char* name) {
    printf("== %s\n", name);
    sweep("local", [](int) { T t; });
    sweep("value", [](int) { T t{}; });
    sweep("new", [](int) { delete new T; });
    sweep("new()", [](int) { delete new T(); });
    sweep("array", [](int) { T t[2]; });
    sweep("new[]", [](int) { delete[] new T[2]; });
    sweep("big array", [](int) { T t[11]; });
    sweep("copy", [](int n) { fuse = 0; T t; fuse = n; T u(t); });
    sweep("move", [](int n) { fuse = 0; T t; fuse = n; T u(static_cast<T&&>(t)); });
    sweep("copy const", [](int n) { fuse = 0; const T t{}; fuse = n; T u = t; });
    sweep("copy new", [](int n) { fuse = 0; T t; fuse = n; delete new T(t); });
    sweep("array member copy", [](int n) { struct W { T a[2]; }; fuse = 0; W t; fuse = n; W u(t); });
    sweep("derived", [](int) { struct D : T { P<20> q; }; D t; });
    sweep("derived copy", [](int n) { struct D : T { P<20> q; }; fuse = 0; D t; fuse = n; D u(t); });
    sweep("virtual derived", [](int) { struct D : virtual T { P<20> q; }; D t; });
    sweep("virtual derived copy", [](int n) { struct D : virtual T { P<20> q; }; fuse = 0; D t; fuse = n; D u(t); });
    sweep("user derived", [](int) { struct D : T { P<20> q; D() {} }; D t; });
    sweep("lambda", [](int n) { fuse = 0; T t; fuse = n; auto l = [t] { return sizeof t; }; l(); });
    sweep("by value", [](int n) { fuse = 0; T t; fuse = n; [](T) {}(t); });
}
int main() {
#define X(T) all<T>(#T);
#ifdef ONE
    X(ONE)
#else
    X(A1) X(A2) X(A3) X(A4) X(A5) X(A6) X(A7) X(A8) X(A9) X(A10) X(A11) X(A12) X(A13) X(A14) X(A15) X(A16) X(A17) X(A18) X(A19) X(A20)
#endif
    sweep("A13(int)", [](int) { A13 t(7); });
    sweep("A14(int)", [](int) { A14 t(7); });
    sweep("A15(int)", [](int) { A15 t(7); });
}
