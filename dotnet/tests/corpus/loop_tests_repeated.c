// Loops whose head only tests (the test is made again at the bottom), and flags that loops gather with |=, ^= and &=.
#include <stdio.h>
#include <stdlib.h>
#define N __attribute__((noinline))
typedef struct { int **row; int rows, cols; } M;
N long all(const M *m) { long t = 0; int i = 0, j = 0; while (1) { if (j == m->cols) { j = 0; if (++i == m->rows) break; continue; } if (m->row[i][j] % 3 == 1) { t -= 2; j++; continue; } t = t * 3 + m->row[i][j]; if (t > 100000) t %= 977; j++; } return t; }
N int has(const int *p, const int *e, int x) { int r = 0; for (; p != e; p++) r |= *p == x; return r; }
N int odd(const int *p, int n, int x) { int r = 0; while (n--) r ^= *p++ > x; return r != 0; }
N int every(const int *p, int n, int x) { _Bool r = 1; for (int i = 0; i < n; i++) r &= p[i] > x; return r + 1; }
N int wide(const int *p, int n) { int r = 0; for (int i = 0; i < n; i++) r |= p[i] & 6; return (r != 0) + 10 * (r == 6) + 100 * r; }
N int start2(int s, const int *p, int n) { int r = s; for (int i = 0; i < n; i++) r = (r | (p[i] == 7)) != 0; return r; }
N int mixed(const int *p, int n) { unsigned char a = 0; int b = 0; for (int i = 0; i < n; i++) { a |= p[i] < 0; b |= a << (i & 3); if (b & 4) b ^= p[i] == 2; } return a * 100 + b; }
N double fl(const double *d, double lim) { double s = 0; while (*d < lim) { s += *d++; if (s > 50) continue; s += 1; } return s; }
N double nan1(const double *d) { double s = 0; while (*d == *d) { if (*d > 2) { d++; continue; } s += *d++; } return s; }
N int vol(volatile int *p) { int n = 0; while (*p != 3) { if (n & 1) { ++*p; n += 2; continue; } n++; } return n; }
N unsigned list(unsigned *next, unsigned at) { unsigned h = 1; while (next[at] != at) { if (h & 1) { h = h * 7 + at; at = next[at]; continue; } h = h / 2 + at; at = next[at]; if (h > 500) h -= 400; } return h; }
N int spill(int *p, int a, int b, int c, int d, int e, int f, int n) { int g = a ^ b, h = c * d, k = e + f, l = a - f, m = b - e, i = 0, s = 0; while (i < n) { if (p[i] & 1) { s += a * g + h; i++; continue; } s ^= b + k * l; s += c + d * m + e - f; i += 2; g++; h ^= s; k -= g; } return s + g + h + k + l + m; }
N int none(int n) { int s = 5; while (n > 0) { if (n == 3) { n = 0; continue; } s += n--; } return s; }
int main(void) {
    int v[12] = { 5, -3, 7, 1, 0, 2, 8, 7, 4, -9, 6, 3 }, *rows[3] = { v, v + 4, v + 8 }; M m = { rows, 3, 4 };
    double d[] = { 1, 2.5, 1.5, 60, 3, __builtin_nan(""), 1 }; volatile int three = 0; unsigned next[] = { 3, 2, 2, 1, 4 };
    printf("%ld\n", all(&m));
    for (int n = 0; n <= 12; n += 3) printf("%d %d %d %d %d %d %d\n", has(v, v + n, 7), odd(v, n, 4), every(v, n, -4), wide(v, n), start2(2, v, n), start2(0, v, n), mixed(v, n));
    printf("%g %g %g %d %u %u %u\n", fl(d, 100), fl(d, 2), nan1(d), vol(&three), list(next, 0), list(next, 1), list(next, 4));
    printf("%d %d %d %d %d\n", spill(v, 1, 2, 3, 4, 5, 6, 12), spill(v, 9, 8, 7, 6, 5, 4, 0), none(0), none(2), none(9));
}
