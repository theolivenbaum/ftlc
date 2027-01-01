#include <cstdio>
#include <initializer_list>
static int live, bomb;
template <int K> struct P { P() { ++live; } P(const P&) { ++live; } ~P() noexcept(false) { --live; printf("-%d ", K); if (bomb == K) { bomb = 0; throw K; } } };
struct B1 : virtual P<1>, P<2> { P<3> m; P<4> a[2]; };
struct B2 : virtual P<1>, virtual P<5>, P<2> { P<3> m; ~B2() noexcept(false) { if (bomb == 9) { bomb = 0; throw 9; } } };
struct B3 : B1, virtual P<5> { P<6> m; };
struct B4 : virtual B1 { P<6> m; };
struct B5 : virtual B2 { P<6> m; };
struct B6 { B1 a[2]; B2 b; };
struct B7 : virtual P<1>, P<2> { P<3> m; virtual ~B7() noexcept(false) {} };
template <class T> void go(const char* n) {
    for (int k : {0, 1, 2, 3, 4, 5, 6, 9}) {
        bomb = k; live = 0;
        try { T t; } catch (int x) { printf("caught %d ", x); }
        printf("%s local %d live %d\n", n, k, live);
        bomb = k; live = 0;
        try { delete new T; } catch (int x) { printf("caught %d ", x); }
        printf("%s delete %d live %d\n", n, k, live);
    }
}
int main() {
#define X(T) go<T>(#T);
    X(B1) X(B2) X(B3) X(B4) X(B5) X(B6) X(B7)
}
