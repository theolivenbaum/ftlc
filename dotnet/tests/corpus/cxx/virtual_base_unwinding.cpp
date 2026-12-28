#include <cstdio>
struct A { int a; A(int a = 1) : a(a) { printf("A%d\n", a); } virtual ~A() { printf("~A%d\n", a); } };
struct T { int t; T(int t = 1) : t(t) { printf("T%d\n", t); if (t == 5) throw t; } virtual ~T() { printf("~T%d\n", t); } };
struct M : T { M(int x) : T(x) { printf("M\n"); } ~M() { printf("~M\n"); } };
struct D1 : virtual A, virtual T { D1(int x) : A(x), T(x) { printf("D1\n"); } ~D1() { printf("~D1\n"); } };
struct D2 : virtual A, virtual M { D2(int x) : A(x), M(x) { printf("D2\n"); if (x == 6) throw x; } ~D2() { printf("~D2\n"); } };
struct D3 : D2, D1 { A m; D3(int x, int y) : A(x), M(x), T(y), D2(x), D1(x), m(9) { printf("D3\n"); if (x == 7) throw 7; } ~D3() { printf("~D3\n"); } };
int main() {
    for (int i = 4; i < 8; i++) {
        try { D1 d(i); } catch (int e) { printf("catch %d\n", e); }
        try { D2 d(i); } catch (int e) { printf("catch %d\n", e); }
        try { D3 d(i, 3); } catch (int e) { printf("catch %d\n", e); }
        try { D3 d(3, i); } catch (int e) { printf("catch %d\n", e); }
        try { A* p = new D3(3, i); delete p; } catch (int e) { printf("catch %d\n", e); }
    }
}
