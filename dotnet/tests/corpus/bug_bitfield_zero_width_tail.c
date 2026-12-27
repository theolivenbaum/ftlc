// A zero-width bit-field at the end did not make the struct larger. (Unnamed ones align the struct on ARM64 Linux only.)
#include <stdio.h>
struct A { char a : 8; int : 0; };
struct B { _Bool a : 1; unsigned short b : 6; long long : 0; };
struct C { short a : 10; unsigned long : 0; char b; };
struct D { long : 0; int a; };
struct E { char a; int : 5; };
struct F { char a : 3; short : 14; long : 0; };
struct G { int a : 31; signed char b; unsigned : 0; } __attribute__((packed));
union H { short : 4; unsigned char a; int : 0; };
struct I { struct A a; char b; struct F c; };
#define SHOW(x) printf(#x " %d %d\n", (int)sizeof(x), (int)_Alignof(x))
int main(void) {
  SHOW(struct A); SHOW(struct B); SHOW(struct C); SHOW(struct D); SHOW(struct E); SHOW(struct F); SHOW(struct G); SHOW(union H); SHOW(struct I);
  struct C c = {5, 'x'};
  struct I i[2] = {{{1}, 2, {3}}, {{4}, 5, {6}}};
  printf("%d %c %d\n", c.a, c.b, (int)((char*)&c.b - (char*)&c));
  printf("%d %d %d\n", i[1].a.a, i[1].b, i[1].c.a);
  return 0;
}
