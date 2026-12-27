// Since C99 a tag or an enumerator declared in the condition of a statement is local to the statement.
#include <stdio.h>
struct S { char a[9]; }; enum { E = 100 };
#define P(n) printf(n " %d %d\n", (int)sizeof(struct S), E)
int f(int x) {
  if (sizeof(struct S { int x; }) == 4 && x) P("if"); else P("else"); P("after if");
  while (sizeof(struct S { int x[2]; }) == 8 && x--) P("while"); P("after while");
  switch (sizeof(enum { E = 5 }) + E) { case 9: P("switch"); } P("after switch");
  do x++; while (sizeof(struct S { int x[3]; }) == 1); P("after do");
  if (x) (void)sizeof(struct S { int q[4]; }); else (void)sizeof(struct S { int q[4]; }); P("after bodies");
  return 0;
}
int main(void) { return f(2); }
