// Recursive calls whose result goes into a sum or a product with the rest: loops.
#include <stdio.h>
#include <stdlib.h>
#define NI __attribute__((noinline))
typedef unsigned u32; typedef unsigned long u64;
struct T { struct T *l, *r; int k; };
static struct T *mk(int d) { struct T *t = malloc(sizeof *t); t->k = d; t->l = d > 0 ? mk(d - 1) : 0; t->r = d > 1 ? mk(d - 2) : 0; return t; }
NI static int count(struct T *t) { return t ? 1 + count(t->l) + count(t->r) : 0; }
NI static int total(struct T *t) { if (!t) return 5; if (t->k == 3) return total(t->l); int a = total(t->l) + total(t->r); return a + t->k; }
NI static u32 fact(u32 n) { return n < 2 ? 1 : n * fact(n - 1); }
NI static u64 fib(int n) { if (n < 2) return (u64)n; return fib(n - 1) + fib(n - 2); }
NI static u64 mixed(u64 n) { if (n == 0) return 3; if (n % 3 == 0) return 2 * mixed(n / 3); if (n % 3 == 1) return mixed(n - 1) + 7; return mixed(n - 1); }
NI static int minus(int n) { return n ? n - minus(n - 1) : 0; }
NI static unsigned char narrow(int n) { return n ? (unsigned char)(narrow(n - 1) + 77) : 1; }
static int g = 1;
NI static int memory(int n) { if (!n) return 0; int r = memory(n - 1); return r + g++; }
NI static int before(int n) { if (!n) return 0; int x = g += n; return before(n - 1) + x; }
NI static int swap(int a, int b, int n) { return n ? a * 3 + swap(b, a + 1, n - 1) : b; }
NI static int twice(int n) { if (n <= 0) return 1; int r = twice(n - 2); return r + r; }
NI static long deep(long n) { return n ? 1 + deep(n - 1) : 0; }
NI static double real(int n) { return n ? 0.1 + real(n - 1) : 0; }
int main(void) {
    struct T *t = mk(12);
    printf("%d %d %u %u %lu %lu\n", count(t), total(t), fact(10), fact(33), fib(20), mixed(12345));
    int m = memory(6), b = before(6);
    printf("%d %d %d %d %d %d %ld %.17g\n", minus(9), narrow(9), m, b, swap(1, 2, 9), twice(9), deep(20000), real(30));
}
