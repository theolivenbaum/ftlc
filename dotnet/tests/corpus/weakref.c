#include <stdio.h>
int there(int x) { return x + 1; }
int seen = 5;
static int f1(int) __attribute__((weakref("there")));
static int f2(int) __attribute__((weakref("not_there")));
static int f3(int) __attribute__((weakref, alias("strange")));
static int f4(int);
static int f4(int) __attribute__((weakref("abs")));
extern int strange(int);
extern __typeof__(f1) gone __attribute__((weak));
static int v1 __attribute__((weakref("seen")));
extern int v2 __attribute__((weak));
int main(void) {
  printf("%d %d %d %d\n", f1 ? f1(1) : -1, f2 ? f2(1) : -1, f3 ? 1 : 0, f4(-3));
  printf("%d %d %d\n", &v1 ? v1 : -1, &v2 != 0, gone != 0);
  v1 = 9;
  printf("%d\n", seen);
}
