/* sprintf and snprintf with formats that the compiler takes apart. */
#include "common.h"
#include <string.h>
volatile int zero;
static char b[300];
static void p(int n) { printf("%d [%s]\n", n, b); b[0] = 0; }
static NI int one(char* to, int x) { return sprintf(to, "%d", x); }
static int calls; static int next(void) { return ++calls; }
int main(void)
{
    int i = zero - 42; unsigned u = 3000000000u; long l = LONG_MIN; unsigned long ul = -1ul; short s = -5; char c = 'x'; double d = 1234.5678; float f = 0.1f; const char* str = "hello"; long long ll = 77; signed char sc = -3;
    p(sprintf(b, "%d:%x:%s", i, i, str)); p(sprintf(b, "%i|%u|%o|%X", i, u, u, u)); p(sprintf(b, "%ld %lu %lx %lo", l, ul, ul, ul)); p(sprintf(b, "%lld %llu %jd %zu %td", ll, 1ull << 63, (long)-1, sizeof b, (long)3));
    p(sprintf(b, "%hd %hu %hhd %hhu %hhx", s, s, sc, sc, sc)); p(sprintf(b, "%hd %hhd", 70000, 300));
    p(sprintf(b, "%5d|%-5d|%05d|%+d|% d|%+5d|%-+5d|", 42, 42, 42, 42, 42, 42, 42)); p(sprintf(b, "%.3d|%8.3d|%-8.3d|%.0d|", 7, 7, 7, zero));
    p(sprintf(b, "%#x %#o %#X %#x", 255, 8, 255, zero)); p(sprintf(b, "%10s|%-10s|%.2s|%10.2s|%.0s|", str, str, str, str, str)); p(sprintf(b, "%.*s|%.*d|%.*f", 3, str, 4, 5, -1, 0.5));
    p(sprintf(b, "%c%c%c|%3c|%-3c|", 'a', c, 'b', 'c', 'd')); p(sprintf(b, "%f %e %g %F %E %G", d, d, d, d, d, d)); p(sprintf(b, "%.2f %10.1f %-10.3e| %+g %#g", d, d, d, d, d)); p(sprintf(b, "%f %g %G %5.1f", f, 1.0 / zero, __builtin_nan(""), f));
    p(sprintf(b, "100%% %d%%", 5)); p(sprintf(b, "%s", str)); p(sprintf(b, "%s%s", "", "")); p(sprintf(b, "x%dy\n\tz\377%d", 1, 2)); p(sprintf(b, "%5d%%|%c", 3, 0));
    p(snprintf(b, 5, "%d-%s", 12, "abcdef")); p(snprintf(b, 1, "%d", 12)); b[0] = 'q'; b[1] = 0; p(snprintf(b, zero, "%d", 12)); p(snprintf(NULL, 0, "%d%d%s", 12, 345, str)); p(snprintf(b, sizeof b, "%s=%d", str, 9)); p(snprintf(b, 8, "%s=%d", str, 9));
    p(sprintf(b, "%d,%d", one(b + 200, 88), 5)); p(sprintf(b, "%d %d", next(), 5));
    char *q = b; for (int k = 0; k < 10; k++) q += sprintf(q, "%d,", k * k); p((int)(q - b));
    p(sprintf(b, "%p", (void*)0)); p(sprintf(b, "%p %d", (void*)0x1234, 1)); p(sprintf(b, "%s", (sprintf(b + 100, "%d", 5), b + 100)));
    return 0;
}
