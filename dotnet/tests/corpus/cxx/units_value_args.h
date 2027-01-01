template <int N> struct S { char c[N]; constexpr S(const char (&s)[N]) { for (int i = 0; i < N; i++) c[i] = s[i]; } };
template <S V> int f() { return V.c[0]; }
template <S V> int len() { int n = 0; while (V.c[n]) n++; return n * 1000; }
extern int g1, g2;
template <const int* P> int at() { return *P; }
template <double D> double d() { return D; }
template <auto L> int call() { return L(); }
struct R { const int* p; int k; }; template <R r> int rr() { return *r.p + r.k; }
int other();
