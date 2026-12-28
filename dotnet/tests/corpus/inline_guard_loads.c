#include <stdio.h>
#include <stdlib.h>
// The value that a function returns early is computed only when its test has allowed it.
struct T { int pad; int runtime; }; struct S { struct T *tmpl; int user, pos; int a[8]; };
static int far(int p) { int n = 0; for (int i = 0; i < p; i++) n += rand() >= 0; return n > 2; }
static int lib(struct S *s) { return s->tmpl ? s->tmpl->runtime : !s->user && s->pos && far(s->pos) && far(s->a[1] + s->a[2] * s->a[3]) && far(s->a[4] + s->pos * 3) && far(s->a[5] - s->a[6]); }
static int per(int a, int b, struct S *s) { if (b != 0) return a / b; int n = 0; for (int i = 0; i < 8; i++) n += far(s->a[i]) * i + far(s->a[7 - i]); return n + a * s->pos + far(s->user); }
int main(int argc, char **argv) {
  struct T t = {0, 5}; struct S x = {&t, 0, 4, {9, 8, 7, 6, 5, 4, 3, 2}}, y = {0, 0, 4, {9, 8, 7, 6, 5, 14, 3, 2}};
  struct S *v[] = {&x, &y, &y, &x};
  for (int i = 0; i < 4; i++) { struct S *s = v[i * argc]; if (lib(s)) printf("lib %d\n", i); if (i & 1 && lib(s)) printf("odd %d\n", i); printf("%d\n", per(i + 20, i % 3 * argc, s)); }
  printf("%d %d\n", lib(v[argc]), per(7, argc - 1, v[argc + 1]));
}
