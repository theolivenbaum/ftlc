// Old-style definitions: their parameters take what the argument promotions make, with a prototype before them or without.
#include <stdio.h>
#include <stdlib.h>
#include <setjmp.h>
#include <pthread.h>
float f(float, float);
float f(a, b) float a, b; { return a * 10 + b; }
int g(c, s, d) char c; short s; float d; { return c * 100 + s * 10 + (int)d; }
int h(n, w) int n; int w[n]; { return w[n - 1]; }
char *k(p, q) char *p; int q; { return p + q; }
int (x)(a, b) int a; int b; { return a - b; }

static jmp_buf env;
static void clean(void *p) { printf("clean %d\n", *(int *)p); }
struct A { char a; }; struct B { struct A; char b; }; struct C { struct D { int d; }; char c; }; struct E { struct { int d; }; char c; };
int main(void) {
  int w[] = {3, 1, 2}; char t[] = "abc";
  printf("%g %d %d %s %d\n", f(1.5f, 2), g(257, 3, 4.5), h(3, w), k(t, 1), x(5, 3));
  int n = _setjmp(env); if (n < 2) longjmp(env, n + 1); printf("%d\n", n);
  pthread_cleanup_push(clean, &n); pthread_cleanup_pop(1);
  printf("%zu %zu %zu\n", sizeof(struct B), sizeof(struct C), sizeof(struct E));
  const int five = 5; static int copy = five, big = 1e300; static struct A sa = (struct A){9};
  printf("%d %d %d\n", copy, big, sa.a);
  void *lab = ({ __label__ here; here: &&here; }); printf("%d\n", lab != 0);
}
