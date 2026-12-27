// The sizes in the type of a parameter are those at the call, whatever becomes of n and on whatever path the type is used first.
#include <stdio.h>
static int f(int n, int a[][n]) { n = 1; return sizeof a[0]; }
static int g(int n, int (*a)[n + 1]) { if (n > 100) { typeof(a) q = a; return sizeof *q; } n++; return sizeof *a + (int)((char *)(a + 1) - (char *)a); }
int main(void) {
  int x[5][5]; printf("%d %d %d\n", f(5, x), g(4, x), g(104, 0));
  int i = 1; void *vp = x; printf("%d", (int)((char *)((int (*)[++i])vp + 1) - (char *)vp)); printf(" %d\n", i);
  typeof(int[++i]) *p = 0, *q = 0; printf("%d %d %d\n", i, (int)sizeof *p, (int)sizeof *q);
  int n = 3; int (*s)[i + 1][++n] = (int (*)[++i][n++])vp; printf("%d %d\n", i, n); (void)s;
  typedef int V[++i]; V v; printf("%d %d\n", i, (int)sizeof v); return 0; }
