// Counters that go on alike, and those that nearly do: another step, another start, a different way through the loop.
#include <stdio.h>
#define N __attribute__((noinline))
N int same(const int *a, int n) { int i = 0, j = 0, s = 0; while (i < n) { s = s * 3 + a[j] + (i == j); i++; j++; } return s + i - j; }
N int step(const int *a, int n) { int i = 0, j = 0, s = 0; while (i < n) { s = s * 3 + a[j]; i++; j += (i & 3) != 0; } return s + i * 100 - j; }
N int start(const int *a, int n) { int i = 0, j = 1, s = 0; while (i < n) { s = s * 3 + a[j]; i++; j++; } return s + j; }
N int way(const int *a, int n) { int i = 0, j = 0, s = 0; while (i < n) { if (a[i] & 1) { i += 2; j += 2; } else { i++; j++; } s = s * 5 + i * j; } return s; }
N int way2(const int *a, int n) { int i = 0, j = 0, s = 0; while (i < n) { if (a[i] & 1) { i += 2; j += 1; } else { i++; j += 2; } s = s * 5 + i * j; } return s; }
N int swapped(int n) { int i = 0, j = 0, k = 1; while (n--) { int t = i; i = j + 1; j = t + 1; k = i * 2 + j + k; } return k; }
N int swapped2(int n) { int i = 0, j = 0, k = 1; while (n--) { int t = i; i = j + 1; j = t + 2; k = i * 2 + j + k; } return k; }
N int nested(int n, int m) { int i = 0, j = 0, s = 0; for (int x = 0; x < n; x++) { for (int y = 0; y < m; y++) { i += y; j += y; s ^= i * 3 - j; } i ^= x; j ^= x; } return s + i * 7 - j; }
N int nested2(int n, int m) { int i = 0, j = 0, s = 0; for (int x = 0; x < n; x++) { for (int y = 0; y < m; y++) { i += y; j += x; s ^= i * 3 - j; } i ^= x; j ^= x; } return s + i * 7 - j; }
N double doubles(int n) { double a = 0.0, b = -0.0, c = 0.0; while (n--) { a *= -1; b *= -1; c *= -1; } return (1 / a > 0) + 2 * (1 / b > 0) + 4 * (1 / c > 0); }
N unsigned narrow(int n) { unsigned char i = 0; unsigned j = 0; while (n--) { i++; j++; } return i * 1000 + j; }
int main(void) {
    int a[40]; for (int k = 0; k < 40; k++) a[k] = k * k % 11 - 3;
    for (int n = 0; n < 30; n = n * 2 + 1)
        printf("%d %d %d %d %d %d %d %d %d %u %.1f\n", same(a, n), step(a, n), start(a, n), way(a, n), way2(a, n), swapped(n), swapped2(n), nested(n, 3), nested2(n, 4), narrow(n * 20), doubles(n));
}
