cat > s.h <<'E'
struct point { int x, y; };
typedef struct point P;
enum color { RED, GREEN };
P make(int x, int y);
extern P origin;
static inline int sum(P p) { return p.x + p.y; }
inline int twice(int a) { return 2 * a; }
E
cat > a.c <<'E'
#include <stdio.h>
#include "s.h"
static int hidden = 1;
int main(void) { P p = make(3, 4); printf("%d %d %d %d\n", sum(p), origin.x, hidden, twice(p.y)); return RED; }
E
cat > b.c <<'E'
#include "s.h"
static int hidden = 2;
extern int twice(int a);
P origin = { 7, 8 };
P make(int x, int y) { return (P){ x * hidden, y }; }
E
try a.c b.c -o p
launch ./p
try -c a.c b.c
try a.o b.o -o p
launch ./p
try a.c -o p
try a.c b.c b.o -o p
try b.c -o p
cat > c1.c <<'E'
int x;
int y[2];
extern inline int f(void) { return 1; }
inline int h(void) { return 5; }
int g(void);
int main(void) { return x + f() + g() + h(); }
E
cat > c2.c <<'E'
int x = 3;
int y[4];
int f(void) { return 10; }
int g(void) { return 100; }
E
for o in "" -fcommon -fgnu89-inline "-fcommon -fgnu89-inline"; do rm -f p; try $o c1.c c2.c -o p; [ -f p ] && launch ./p; done
# The header of the x86 intrinsics in two files of C: its functions are of each file alone.
printf '#include <immintrin.h>\nint f(void) { return _mm_cvtsi128_si32(_mm_set1_epi32(3)); }\n' > simd1.c
printf '#include <immintrin.h>\n#include <stdio.h>\nint f(void);\nint main(void) { printf("simd %%d\\n", f() + _mm_cvtsi128_si32(_mm_setzero_si128())); }\n' > simd2.c
ftlc simd1.c simd2.c -o simd && ./simd
ftlc -c simd1.c -o simd1.o && ftlc -c simd2.c -o simd2.o && ftlc simd1.o simd2.o -o simd && ./simd
# As configure asks: a library function that nothing declares is an error, also without a call.
printf 'int main(void) { (void)strchr; return 0; }\n' > bare.c
ftlc -c bare.c -o bare.o > /dev/null 2>&1; echo "strchr alone: $?"

# An object without members, which takes 32 bytes in C++ and none in C, given to a function of a C file.
cat > empty.cpp <<'X'
#include <cstdio>
struct A {};
struct B { A a, b; };
struct C { B a, b; };
struct D { C a, b; };
struct E { D a, b; };
struct F { E a, b; };
struct Five { int a[5]; };
extern "C" int first(F, Five, int);
extern "C" F back(int* n, F);
F pass(F f) { return f; }
int main() {
  F f;
  Five v{{1, 2, 3, 4, 5}};
  int n = 0;
  printf("%zu %d\n", sizeof(F), first(f, v, 6));
  pass(back(&n, pass(f)));
  F (*p)(int*, F) = back;
  p(&n, f);
  printf("%d\n", n);
}
X
cat > emptyc.c <<'X'
struct A {};
struct B { struct A a, b; };
struct C { struct B a, b; };
struct D { struct C a, b; };
struct E { struct D a, b; };
struct F { struct E a, b; };
struct Five { int a[5]; };
int first(struct F f, struct Five v, int k) { return v.a[0] * 10 + v.a[4] + k; }
struct F back(int* n, struct F f) { ++*n; return f; }
X
for o in 0 2; do try -O$o empty.cpp emptyc.c -o empty; launch ./empty; done
# GNU's extern inline beside a declaration: the body is for inlining alone, whatever each file calls its own struct.
cat > g.h <<'E'
typedef struct { int a; } T;
int f(T *);
#ifndef HERE
extern __inline__ __attribute__((__gnu_inline__))
#endif
int f(T *t) { return t->a + 1; }
E
printf '#define HERE 1\n#include "g.h"\n' > g1.c; printf '#include "g.h"\nint g(T *t) { return f(t); }\n' > g2.c
printf '#include "g.h"\n#include <stdio.h>\nint g(T *);\nint main(void) { T t = { 4 }; printf("%%d %%d\\n", f(&t), g(&t)); }\n' > g3.c
try g1.c g2.c g3.c -o p && launch ./p; try g3.c g2.c g1.c -O0 -o p && launch ./p
# A source beside an archive: what it uses may have another name in the source, through a macro of a header.
printf '#define area rect_area\nint area(int, int);\n' > rect.h; printf '#include "rect.h"\nint area(int a, int b) { return a * b; }\n' > rect.c
printf 'int area(int a, int b) { return -1; }\n' > other.c; printf '#include "rect.h"\n#include <stdio.h>\nint main(void) { printf("%%d\\n", area(6, 7)); }\n' > use.c
try -c rect.c; try -c other.c; ar cr librect.a other.o rect.o; try use.c librect.a -o p && launch ./p; try use.c -L. -lrect -o p && launch ./p
# Two files have Hold<Part> and unique_ptr<Part>; one of them only declares Part: the other's definitions are for both.
cat > part.h <<'E'
#pragma once
#include <memory>
struct Part;
struct Box { std::unique_ptr<Part> p; Box(); ~Box(); };
template <class T> struct Hold { T* p; ~Hold(); };
template <class T> Hold<T>::~Hold() { delete p; }
int use(Box&);
E
cat > part1.cpp <<'E'
#include "part.h"
int give(Box& b) { std::unique_ptr<Part>& q = b.p; return q && q.get() == &*b.p ? 1 : 0; }
E
cat > part2.cpp <<'E'
#include "part.h"
#include <cstdio>
struct Part { int n = 7; ~Part() { printf("gone %d\n", n); } };
Box::Box() : p(new Part) {}
Box::~Box() = default;
int use(Box& b) { Hold<Part> h{new Part{3}}; return b.p->n; }
E
cat > part3.cpp <<'E'
#include "part.h"
#include <cstdio>
int give(Box&);
int main() { Box b; printf("%d\n", use(b)); printf("%d\n", give(b)); }
E
try -O2 part1.cpp part2.cpp part3.cpp -o p && launch ./p; try -O2 part3.cpp part2.cpp part1.cpp -o p && launch ./p
