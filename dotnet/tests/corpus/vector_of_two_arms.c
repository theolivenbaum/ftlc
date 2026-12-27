// A vector stored in both arms of an if, or chosen by a scalar.
#include <stdio.h>
typedef int V __attribute__((vector_size(32)));
typedef float W __attribute__((vector_size(16)));
V a = {1, 2, 3, 4, 5, 6, 7, 8}, b = {64, 128, 64, 128, 64, 128, 64, 128}, c = {128, 64, 128, 64, 128, 64, 128, 64}, d;
W p = {1, 2, 3, 4}, q = {5, 6, 7, 8};
__attribute__((noinline)) void f(int x, int y) { do { if (x) d = a ^ c; else d = a ^ b; } while (y); }
__attribute__((noinline)) W g(int x) { return x ? p + q : p * q; }
int main(void) {
  for (int x = 0; x < 2; x++) { f(x, 0); W w = g(x); printf("%d %d %d %d %g %g\n", d[0], d[1], d[6], d[7], w[0], w[3]); }
}
