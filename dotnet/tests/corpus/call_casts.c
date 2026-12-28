// Calls through function pointers of a similar type: another result, integers of another width for pointers, an argument more.
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
static int plus(int a) { return a + 1; }
static void set(int* p) { *p = 7; }
static int twice(long a) { return (int)a * 2; }
static int less(const int* a, const int* b) { return *a - *b; }
static long wide(long a, long b) { return a * b; }
static void* volatile p;
int main(void) {
  int x = 3, v[] = {5, 1, 4, 2, 3};
  p = (void*)plus; printf("%d\n", ((int (*)(int, int))p)(1, 2)); ((void (*)(int))p)(1);
  p = (void*)set; ((void* (*)(int*))p)(&x); printf("%d\n", x);
  p = (void*)twice; printf("%d\n", ((int (*)(void*))p)((void*)(intptr_t)21));
  qsort(v, 5, sizeof v[0], (int (*)(const void*, const void*))less); printf("%d %d %d\n", v[0], v[2], v[4]);
  p = (void*)wide; printf("%lu\n", ((unsigned long (*)(unsigned long, unsigned long))p)(6, 7));
  void (*release)(char*) = (void (*)(char*))free; release(malloc(10));
  return 0;
}
