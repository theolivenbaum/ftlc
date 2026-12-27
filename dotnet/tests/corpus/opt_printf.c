// printf and fprintf by piece: results, conversions, long double only here, order with other output, nesting.
#include <stdio.h>
#include <string.h>
static int depth(int n) { return n ? printf("<%d>", n) + depth(n - 1) : 0; }
static const char *name(int k) { static char b[4][8]; sprintf(b[k & 3], "n%d", k); return b[k & 3]; }
int main(void)
{
    int n = printf("%d %5d|%-5d|%05d|%+d|% d\n", 1, 2, 3, 4, 5, 6);
    n += printf("%u %x %X %#o %lu %llx\n", 4000000000u, 255, 255, 8, ~0ul, 1ull << 40);
    n += printf("%hd %hhd %hu %hhu\n", 70000, 300, 70000, 300);
    n += printf("%c%3c%-3c|%s|%5s|%-5s|%.2s|%%\n", 'a', 'b', 'c', "str", "ab", "cd", "xyz");
    n += printf("%f %.2f %e %g %G %8.3f|%-9.1f|\n", 1.5, 2.345, 12345.678, 1e-5, 1e20, 3.14159, 2.5);
    n += printf("%Lf %.3Le %Lg\n", 1.25L, 1234.5L, 0.1L);
    n += printf("%.*f %.*d %.*s\n", 3, 1.0, 5, 42, 2, "abc");
    n += printf("%.*f\n", -1, 1.0);
    n += printf("%s %s\n", name(1), name(2));
    int inner = printf("%d%d\n", 7, 8) + printf("plain\n") + printf("%s", "") + printf("x%c\n", 0x141);
    printf("%d %d\n", n, inner);
    printf("%d\n", depth(3));
    int a = fprintf(stdout, "to a file %d\n", 5), b = fprintf(stdout, "%s\n", "one string"), c = fprintf(stdout, "%s", "two\n"), d = fprintf(stdout, "50%%\n");
    printf("%d %d %d %d\n", a, b, c, d);
    fputs("mixed ", stdout);
    putchar('m');
    printf("%d", 1);
    puts("");
    const char *volatile f = "%d from a variable\n";
    printf(f, 9);
    return 0;
}
