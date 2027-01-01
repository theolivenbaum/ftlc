// The value of a constant of 128 bits, where its name is used.
#include <cstdio>
typedef unsigned __int128 u128;
typedef __int128 i128;
template <class F> constexpr int bits() { return 64; }
template <class F> u128 f(F) { const auto n = bits<F>(); const auto one = u128(1) << n; const auto m = one - 1; volatile u128 u = ~(u128)0; return u & m; }
constexpr u128 g() { const auto n = 64; const auto one = u128(1) << n; const auto m = one - 1; return m; }
template <u128 V> struct A { static constexpr u128 v = V; static u128 add(u128 x) { return x + V; } };
enum E : u128 { big = u128(3) << 70 };
const u128 file = u128(5) << 65;
const i128 neg = -(i128(7) << 66);
constexpr i128 small = -3;
void p(u128 x) { printf("%llx:%llx ", (unsigned long long)(x >> 64), (unsigned long long)x); }
int main() {
  constexpr u128 s = g(); const auto o = u128(1) << 64; const auto m = o - 1;
  p(f(1.0L)); p(s); p(o); p(m); p(A<(u128(9) << 64) + 2>::v); p(A<(u128(9) << 64) + 2>::add(1)); p(big); p(file + 1); p(neg); p(small); p(neg / 2);
  const i128 l = neg; auto q = [=] { return l + 1; }; p(q());
  static_assert(file >> 65 == 5 && neg < 0 && (long long)(neg >> 66) == -7);
  puts("");
}
