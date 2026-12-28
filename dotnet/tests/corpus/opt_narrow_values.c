// Chars, shorts and bools as parameters and joined by phis: extended once, and again where something wider may come in.
#include <stdbool.h>
#include <stdio.h>
#define N __attribute__((noinline))
N int uc(unsigned char a, signed char b, short c, unsigned short d, bool e) { return a + b * 2 + c * 3 + d * 4 + (e ? 100000 : 0); }
N int old(a, b, c) unsigned char a; signed char b; short c; { return a * 5 + b * 3 + c; }
N int kept(unsigned char a) { a += 200; a >>= 1; return a; }
N int kept2(signed char a, int n) { while (n--) a = a * 3 + 1; return a; }
N int changed(const int *p, int n) { bool any = false; for (int i = 0; i < n; i++) if (p[i] > 3) any = true; return any; }
N int mix(const int *p, int n, unsigned char start) { unsigned char v = start; for (int i = 0; i < n; i++) { if (p[i] > 3) v = 255; else if (p[i] == 2) v = v + 1; else if (p[i] == 1) v = !v; } return v; }
N unsigned nested(int n, bool q) { unsigned r = 0; bool x = q, y = !q; for (int i = 0; i < n; i++) { for (int j = 0; j < i; j++) { if (j & 1) y = x; else x = !y; } r = r * 3 + x + 2 * y; if (i == 5) y = q; } return r + x; }
N int wide(int n, bool q) { int x = q; for (int i = 0; i < n; i++) { if (i & 1) x = x * 255 + 1; else x = (unsigned char)x; } return (unsigned char)x + (signed char)x * 1000 + (unsigned short)x; }
N int neg(int n) { signed char c = -1; short s = -1; for (int i = 0; i < n; i++) { if (i & 1) c = 127; else c = -128; s = c; } return (unsigned char)c + (unsigned short)s; }
N int through(int (*f)(unsigned char), int v) { return f(v) + f(v >> 4); }
N unsigned char result(int v) { return v; }
N int use(int v) { return result(v) + result(v * 7) * 256; }
static N int rec(unsigned char a, short b) { return a > 200 ? b : rec(a + 50, b - a) + 1; }
enum E : unsigned char { A = 3, B = 250 };
N int en(enum E e) { return e == B ? 1 : e > A ? 2 : 3; }
int main(void) {
    volatile int big = 0x12345; int a[] = { 1, 2, 0, 1, 5, 2, 2, 1 };
    printf("%d %d %d\n", uc(big, big, big * 3, big * 5, big), uc(-1, -1, -1, -1, 0), uc(255, 128, 32768, 65536, 2));
    printf("%d %d\n", old(big, big + 100, big * 7), old(300, 200, 40000));
    printf("%d %d %d %d\n", kept(big), kept(100), kept2(big, 3), kept2(-7, 5));
    for (int n = 0; n < 9; n++) printf("%d %d %d %u %d %d;", changed(a, n), mix(a, n, 7), mix(a, n, 255), nested(n, n & 1), wide(n, n & 2), neg(n));
    printf("\n%d %d %d %d %d %d\n", through(kept, big), through(kept, -5), use(big), rec(big, 9), en(B), en((enum E)7));
}
