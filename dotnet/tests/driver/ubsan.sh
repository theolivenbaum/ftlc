cat > ub.c <<'E'
#include <stdio.h>
#include <limits.h>
struct S { int a; long b; _Bool f; int tab[4]; struct { char c[1]; } last; };
__attribute__((nonnull(1))) static void nn(int *p, int k) { if (k) printf("%p\n", (void *)p); }
__attribute__((returns_nonnull)) static int *rn(int *p) { return p; }
int g[5] = {1, 2, 3, 4, 5};
int m2[3][4];
int main(int argc, char **argv)
{
    volatile int big = INT_MAX, zero = 0, neg = -1, w = 40;
    volatile long lbig = LONG_MAX; volatile long lw = 1L << 33;
    int a = big + argc;
    a = big - neg;
    a = big * 2;
    long l = lbig + argc;
    l = lbig * 3;
    l = -lbig - 2;
    a = -(neg * big - 1);
    a = 7; a += big;
    int inc = big; inc++; ++inc;
    if (argc > 5) { a = 1 / zero; a = 1 % zero; }
    a = 1 << w; a = 1 >> neg; a = 1 << lw; l = 1L << 70 % (w * 2 + 1);
    a = neg << 1; a = 3 << 31; a = big << 1;
    unsigned u = 1u << 31; u = 0u - 1u;
    int i = 5 + zero; a = g[i]; g[i - 6 * argc] = 3; a = m2[argc + 2][1]; a = m2[1][3 + argc];
    int *e = &g[i]; e = &g[i + 1];
    struct S s = {0}, *ps = 0;
    a = s.tab[i];
    char ch = s.last.c[argc];
    nn(0, zero); rn(0);
    *(volatile char *)&s.f = 7; a = s.f;
    _Alignas(128) char room[128] = {0}; char *buf = room + 32; /* the report's bytes are in one page */ int *mis = (int *)(buf + argc); a = *mis; *mis = 3; struct S *ms = (struct S *)(buf + 4); a = ms->a;
    a = __builtin_clz(zero); a = __builtin_ctzl(zero);
    char *cp = (char *)16; cp = cp - 32 * argc; cp = (char *)0 + argc; cp = (char*)1; cp -= argc;
    { int n = -3 * argc; int vla[n + 1]; int ok[argc]; (void)vla; (void)ok; }
    unsigned char uc = 300.5 * argc; int fc = 1e10 * argc; (void)uc; (void)fc; unsigned uf = -1.5 * argc; long lf = 1e19 * argc;
    printf("%d %ld %u %d %d\n", a != 0, l != 0, u, ch, uf + lf == 0);
    return 0;
}
E
try -w -fsanitize=undefined ub.c -o ub
launch ./ub
cat > one.c <<'E'
#include <stdio.h>
int main(int argc, char **argv) { int a = 0x7fffffff; a += argc; printf("%d\n", a); a = 1 << (argc + 31); puts("end"); return 0; }
E
try -fsanitize=undefined -fno-sanitize-recover=undefined one.c -o one
launch ./one
try -fsanitize=shift one.c -o one
launch ./one
try -fsanitize=signed-integer-overflow -fsanitize-trap=undefined one.c -o one
launch ./one
try -ftrapv one.c -o one
launch ./one
try -fsanitize=undefined -fno-sanitize=signed-integer-overflow,shift one.c -o one
launch ./one
try -fwrapv one.c -o one
launch ./one
