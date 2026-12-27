#include <stdio.h>
__attribute__((import_name("dlsym"))) void *sym(void *h, const char *n);
__attribute__((import_name("dlopen"))) void *dopen(const char *, int);
__attribute__((import_name("abs"))) int host_abs(int);
__attribute__((import_name("qsort"))) void host_qsort(void *, unsigned long, unsigned long, void *);
__attribute__((export_name("cmp"))) int cmp(const int *a, const int *b) { return (*a > *b) - (*a < *b); }
__attribute__((export_name("cmp2"))) long cmp2(int a, double b, int c) { return a * 3L + (long)b + c; }
int main(void) {
  int v[] = {5, -3, 9, 1};
  void *m = dopen(0, 1);
  void *c = sym(m, "cmp"); long (*c2)(int, double, int) = sym(m, "cmp2");
  printf("%d %d\n", c != 0, host_abs(-4));
  if (c2) printf("%ld\n", c2(-1, 2.5, 7));
  if (c) { host_qsort(v, 4, 4, c); printf("%d %d %d %d\n", v[0], v[1], v[2], v[3]); }
}
