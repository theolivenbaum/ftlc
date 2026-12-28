// c23
// Bit-fields of _BitInt types wider than 64 bits: where one stays in the same unit.
// (.a64.expected: from GCC and Clang with __int128 for those types, which is their layout there; Clang 18 aligns them to 8.)
#include <stdio.h>
struct A { unsigned _BitInt(9) f0:1; unsigned _BitInt(9) f1; unsigned _BitInt(126) f2:122; _BitInt(93) f3:19; unsigned _BitInt(91) f4:87; unsigned _BitInt(68) f5:39; _BitInt(93) f6:32; };
struct B { unsigned _BitInt(32) a:13; unsigned _BitInt(126) b:38; unsigned _BitInt(118) c:116; unsigned __int128 d:61; };
struct C { unsigned long a:12; unsigned _BitInt(8) b; unsigned long c:39; unsigned long d:21; unsigned _BitInt(84) e:84; unsigned long f:9; };
struct D { unsigned long a:60; unsigned _BitInt(120) b; _BitInt(111) c:73; unsigned _BitInt(19) d:15; };
struct A a; struct B b; struct C c; struct D d;
int main(void) {
  printf("%zu %zu %zu %zu\n", sizeof a, sizeof b, sizeof c, sizeof d);
  a.f2 = -1; a.f4 = 5; a.f6 = -7; a.f5 = 1ul << 38; b.c = (unsigned _BitInt(118))-1; b.d = 9; c.e = -1; c.f = 257; d.c = -3; d.d = 77;
  printf("%d %d %d %lx %d %d %d %d %d\n", (int)(a.f2 >> 100), (int)a.f4, (int)a.f6, (long)a.f5, (int)(b.c >> 100), (int)b.d, (int)c.f, (int)d.c, (int)d.d);
}
