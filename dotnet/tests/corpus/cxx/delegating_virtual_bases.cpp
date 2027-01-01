#include <cstdio>
static int live, fuse;
static void step() { if (fuse && --fuse == 0) throw 1; }
template <int K> struct P { P() { step(); ++live; printf("+%d ", K); } P(int) : P() { step(); } P(const P&) { step(); ++live; printf("c%d ", K); } virtual ~P() { --live; printf("-%d ", K); } };
struct Other : virtual P<8> { Other() { step(); } operator int() const { return 3; } };
struct B : virtual P<1>, P<2> { P<3> m; B(int) { step(); } B() : B(1) { step(); } B(char) : B(Other()) { step(); } B(long) : B() { step(); }
  B(short) try : B('c') { step(); } catch (int) { printf("h "); throw; } B(const B& o, int) : B(int(o.live_())) { step(); } int live_() const { return live; } };
struct N { B b; P<4> q; N() : b(1L) { step(); } N(int) : N() { step(); } };
struct C : B {};
struct D : B { using B::B; };
struct E : virtual B, P<5> { E() {} E(int) : E() { step(); } };
struct F : virtual B { F() : B('x') {} F(int) : F() { step(); } };
struct G : F { P<6> z; G() : B(1L), F(1) { step(); } };
struct H : E, F {};
template <class Fn> void sweep(const char* n, Fn f) { puts(n); for (int i = 1; i < 90; ++i) { live = 0, fuse = i; bool t = false; try { f(); } catch (int) { t = true; } printf("| %d live %d\n", i, live); if (!t) break; } }
int main() {
  sweep("B", [] { B x; }); sweep("Bc", [] { B x('c'); }); sweep("Bl", [] { B x(1L); }); sweep("Bs", [] { B x((short)1); });
  sweep("C", [] { C x; }); sweep("D", [] { D x; }); sweep("Dc", [] { D x('c'); }); sweep("Dl", [] { D x(1L); }); sweep("Ds", [] { D x((short)1); }); sweep("Dcc", [] { D a; D x(a, 1); });
  sweep("N", [] { N x; }); sweep("Ni", [] { N x(1); }); sweep("E", [] { E x(1); }); sweep("F", [] { F x(1); }); sweep("G", [] { G x; }); sweep("H", [] { H x; }); sweep("new", [] { delete[] new G[2]; } );
}
