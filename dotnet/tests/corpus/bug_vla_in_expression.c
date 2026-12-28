// The size of a variable-length array in a type name was never computed: sizeof(int[n + 1]) was 0. The size also has side effects.
#include <stdarg.h>
#include <stdio.h>
int i; static int id(int x) { return x; }
static int va(int n, ...) { va_list a; va_start(a, n); int (*p)[n] = va_arg(a, int (*)[n]); va_end(a); return (*p)[n - 1] + (int)sizeof *p; }
static long two(int n, int m, double a[n][m], int k) { return (long)sizeof(a[0]) * 1000 + (long)((double (*)[m + 1])a + k - (double (*)[m + 1])a) + (long)((char*)((short (*)[n * m])a + 1) - (char*)a); }
static void* vp;
static void order(void) {
  int i = 0, j = -1, k = -1; (j = ++i), (void)(typeof((int (*)[(k = ++i)])vp))vp; printf("%d %d %d\n", i, j, k);
  i = 0; (j = ++i), (void)((typeof(1 + (int (*)[(k = ++i)])vp))vp); printf("%d %d %d\n", i, j, k);
  int (*t)[k] = 0; typeof(t + (i++, 0)) c = 0; typeof(i + (i++, 0)) d = 0; printf("%d %d\n", i, d); (void)c; }
int main(void) {
  order();
  __auto_type p = (int (*)[++i])0; printf("%d\n", i); (void)p;
  for (int k = 0; k < 3; k++) (void)(int (*)[++i])0; printf("%d\n", i);
  int c = 0; if (c && (int (*)[++i])0) c = 1; printf("%d\n", i);
  int n = 2; int (*q)[n] = (int (*)[n++])0; printf("%d %d\n", n, (int)sizeof *q);
  int s = (int)sizeof(int[++i]); printf("%d %d\n", s, i);
  typeof(int[++i])* t = 0; printf("%d %d\n", i, (int)sizeof *t);
  int z = c ? (int)sizeof(int[++i]) : 5; printf("%d %d\n", z, i);
  while (id(i++) < 12 && sizeof(int[i++])) ; printf("%d\n", i);
  printf("%d %d\n", (int)sizeof(int[n + 1]), (int)sizeof(char[n][n + 2])); 
  int five[5] = {1, 2, 3, 4, 5}; printf("%d\n", va(5, &five)); double g[3][4] = {{0}}; printf("%ld\n", two(3, 4, g, 7));
  int x[n][({ int y[n + 2]; (int)(sizeof y / sizeof *y); })]; printf("%d %d\n", (int)sizeof x, (int)sizeof x[0]);
  struct { unsigned short s[2]; } a[] = {u"ff", [0].s[0] = u'x', [1] = u"ab"}; printf("%d %d %d %d\n", a[0].s[0], a[0].s[1], a[1].s[0], (int)sizeof a);
  char h[3] = {"abc"[1], *"xy" + 1, 0}; puts(h); return 0; }
