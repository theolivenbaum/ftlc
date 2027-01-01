#include <stdio.h>
#include <stdarg.h>
#define NI __attribute__((noinline))
typedef long (*F)(long, long, double);
NI static long odd(long n, long a, double d);
NI static long even(long n, long a, double d) { return n == 0 ? a + (long)d : odd(n - 1, a * 3 + 1, d + 0.5); }
NI static long odd(long n, long a, double d) { return n == 0 ? a - (long)d : even(n - 1, a ^ n, d * 0.5); }
/* Swapped and shifted arguments, a call through a pointer, saved registers, locals in the frame. */
NI static long three(long a, long b, double c) { return a * 100 + b * 10 + (long)c; }
NI static long swap(long a, long b, double c) { return three(b, a, c + 1); }
NI static long through(F f, long a, long b, double c) { return f(b, a, c); }
NI static long saved(F f, long a, long b) { long x = three(a, b, 1), y = three(b, a, 2), z = f(x, y, 3); return f(z, x + y, 4); }
NI static long frame(long n) { volatile long v[40]; for (int i = 0; i < 40; i++) v[i] = n * i; return three(v[3], v[39], 7); }
NI static long seen(long *p, long n) { return p[0] + n; }
NI static long keeps(long n) { long v[2] = {n, 2}; return seen(v, v[1]); }
NI static int many(int a, int b, int c, int d, int e, int f, int g, int h, int i, int j) { return a + b * 2 + c * 3 + d * 4 + e * 5 + f * 6 + g * 7 + h * 8 + i * 9 + j * 10; }
NI static int stack(int a) { return many(a, 1, 2, 3, 4, 5, 6, 7, 8, 9); }
NI static double fl(double a, float b) { return a * b; }
NI static double flt(float a, double b) { return fl(b, a + 1); }
NI static void nothing(int *p) { ++*p; }
NI static void chain(int *p, int n) { if (n) { nothing(p); chain(p, n - 1); } else nothing(p); }
NI static signed char narrow(int a) { return (signed char)a; }
NI static int widen(int a) { return narrow(a * 7); }
int main(void) {
    printf("%ld %ld\n", even(30000, 1, 2), odd(29999, 5, 3));
    printf("%ld %ld %ld %ld\n", swap(1, 2, 3), through(swap, 4, 5, 6), saved(swap, 2, 3), saved(three, 1, 2));
    printf("%ld %ld %d %g\n", frame(5), keeps(9), stack(3), flt(1.5f, 2.25));
    int k = 0; chain(&k, 9); printf("%d %d %d\n", k, widen(40), widen(19));
    return printf("%d\n", k) > 9;
}
