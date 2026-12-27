// A store may give allocated memory another type: a store of the old value afterwards is not redundant, and stays behind it.
#include <stdio.h>
#include <stdlib.h>
#ifdef __clang__
#define NOINLINE __attribute__((noinline, optnone))      // Clang drops such a store (LLVM issue 21725)
#else
#define NOINLINE __attribute__((noinline))
#endif
NOINLINE void back(int *i, double *d) { int v = *i; *d = 0; *i = v; }
NOINLINE void two(int *i, float *f, int n) { for (int k = 0; k < n; k++) { i[k] = 7; f[k] = 1.5f; } }
NOINLINE void four(int *restrict o, int *i, float *f) {
  int a = i[0], b = i[1], c = i[2], d = i[3];
  f[0] = 1; f[1] = 2; f[2] = 3; f[3] = 4;
  o[0] = a + 1; o[1] = b + 1; o[2] = c + 1; o[3] = d + 1;
}
NOINLINE void gone(long *l, double *d, int n) { long v = l[0]; for (int k = 0; k < n; k++) d[k] = k; l[0] = v; }
int main(void) {
  int *p = malloc(64 * sizeof(double)), o[4];
  *p = 1; back(p, (double *)p); printf("%d\n", *p);
  two(p, (float *)p, 40); printf("%g %g\n", ((float *)p)[3], ((float *)p)[39]);
  for (int k = 0; k < 4; k++) p[k] = k * 10;
  four(o, p, (float *)p); printf("%d %d %d %d %g\n", o[0], o[1], o[2], o[3], ((float *)p)[2]);
  *(long *)p = 99; gone((long *)p, (double *)p, 5); printf("%ld %g\n", *(long *)p, ((double *)p)[4]);
  free(p);
}
