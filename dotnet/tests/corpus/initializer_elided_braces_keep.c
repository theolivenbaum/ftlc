// A value without braces for an aggregate sets its first member only: what a designator set before stays.
#include <stdio.h>
struct I { int x, y[4], w; };
struct I a[2] = { [1].y = {1, 2, 3, 4}, [1] = 202 };
struct I b[2] = { [1].w = 5, [1].x = 6 };
struct I c[2] = { [1].w = 5, [1] = {6} };
struct { struct I s; int t; } d = { .s.w = 5, .s = 7 };
int m[2][2] = { [1][1] = 5, [1] = 7 };
int main(void) { for (int i = 0; i < 6; i++) printf("%d ", ((int *)&a[1])[i]); puts("");
  for (int i = 0; i < 6; i++) printf("%d ", ((int *)&b[1])[i]); puts(""); for (int i = 0; i < 6; i++) printf("%d ", ((int *)&c[1])[i]); puts("");
  for (int i = 0; i < 7; i++) printf("%d ", ((int *)&d)[i]); puts(""); printf("%d %d\n", m[1][0], m[1][1]); }
