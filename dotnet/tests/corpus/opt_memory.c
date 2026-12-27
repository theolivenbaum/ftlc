/* Loads and stores forwarded, moved and dropped: aliasing, volatile, setjmp, calls. */
#include "common.h"
#include <setjmp.h>
#include <stdlib.h>
#include <string.h>
static int g, *gp = &g;
static int priv[8];
static long total;
struct S { int a; short b; char c; struct { int x, y; } in; };
union U { int i; float f; short s[2]; };

NI int join(int c, int *p, int *q) { if (c) *p = 3; else *q = 4; return *p; }
NI int join2(int c, int *p, int x) { if (c) *p = x; else *p = x + 1; return *p; }
NI int loop(int *p, int n) { *p = 0; for (int i = 0; i < n; i++) *p += i; return *p; }
NI int loop2(int *p, int *q, int n) { *p = 0; for (int i = 0; i < n; i++) { *p += i; *q += *p; } return *p; }
NI int zero_trips(int *p, int n) { while (n-- > 0) *p = n; return 1; }
NI void bump(void) { g++; }
NI int across(void) { int s = 0; for (int i = 0; i < 5; i++) { g += i; bump(); s += g; } return s; }
NI int inside(int n) { for (int i = 0; i < n; i++) { total += i; if (total > 20) return i; } return -1; }
NI int types(int *p, char *c) { *p = 0x01020304; c[1] = 9; return *p; }
NI int uni(union U *u) { u->f = 1.5f; return u->i; }
NI int shorts(int v) { union U u; u.i = v; u.s[1] = 7; return u.i; }
NI int part(int v) { int x = v; ((char *)&x)[2] = 5; memcpy((char *)&x + 1, "z", 1); return x; }
NI int vol(volatile int *p) { int a = *p; *p = 5; *p = 5; return a + *p; }
NI int same(int *p) { int v = *p; bump(); *p = v; return *p; }
NI int dead(int *p, int c) { *p = 1; if (c) return 5; *p = 2; return 6; }
static jmp_buf env;
NI void jump(void) { longjmp(env, 1); }
NI int sj(int n) { volatile int k = 0; int r = 0; g = 0; if (setjmp(env) < 1) { for (int i = 0; i < n; i++) { g += 2; k++; if (i == 3) jump(); } r = 100; } return r + g + k; }
NI int st(struct S *s, struct S *t) { s->a = 1; t->in.x = 2; s->in.x = 3; t->a = 4; return s->a * 10 + t->in.x; }
NI int own(int n) { int v[4] = { 1, 2, 3, 4 }; for (int i = 0; i < n; i++) v[i & 3] += v[(i + 1) & 3]; return v[0] + v[1] * v[2] - v[3]; }
NI long heap(int n) { int *p = malloc(40), *q = malloc(40); p[0] = 1; q[0] = 2; for (int i = 1; i < n; i++) { p[i] = q[i - 1] + 1; q[i] = p[i] + p[0]; } long r = p[n - 1] * 100 + q[n - 1]; free(p); free(q); return r; }
NI int narrow(unsigned char *p, int v) { *p = v; return *p; }
NI int snarrow(signed char *p, int v) { *p = v; return *p; }
NI float bits(int *p, int v) { *p = v; float f; memcpy(&f, p, 4); return f; }
NI int statics(int i) { priv[1] = 5; priv[i] = 6; return priv[1]; }
NI int through(int n) { int s = 0; for (int i = 0; i < n; i++) { *gp += 1; s += g; } return s; }
NI int once(int n, int *p) { int s = 0; for (int i = 0; i < n; i++) if (p) s += *p; return s; }
NI int swap(int *a, int *b, int n) { while (n--) { int t = *a; *a = *b; *b = t; } return *a * 10 + *b; }
int main(void)
{
    int x = 0, y = 0;
    printf("%d ", join(1, &x, &x)); printf("%d ", join(0, &x, &x)); printf("%d ", join(0, &x, &y)); printf("%d\n", join2(1, &x, 8) + join2(0, &x, 8));
    printf("%d ", loop(&x, 10)); printf("%d ", loop2(&x, &y, 10)); printf("%d\n", loop2(&x, &x, 5));
    printf("%d ", loop(&x, 0)); printf("%d ", zero_trips(0, 0)); printf("%d\n", y);
    printf("%d ", across()); printf("%d\n", g);
    printf("%d ", inside(4)); printf("%ld ", total); printf("%d ", inside(100)); printf("%ld\n", total);
    printf("%x ", types(&x, (char *)&x)); printf("%x ", uni(&(union U){ 0 })); printf("%x ", shorts(0x12345)); printf("%x\n", part(-1));
    x = 3; printf("%d ", vol(&x)); printf("%d ", same(&g)); printf("%d\n", g);
    printf("%d ", dead(&x, 1)); printf("%d ", x); printf("%d\n", dead(&x, 0));
    printf("%d ", sj(2)); printf("%d ", sj(10)); printf("%d\n", g);
    struct S s; printf("%d ", st(&s, &s)); printf("%d ", s.a); printf("%d\n", s.in.x);
    printf("%d ", own(0)); printf("%d ", own(9)); printf("%ld ", heap(2)); printf("%ld\n", heap(10));
    unsigned char c; signed char d; printf("%d ", narrow(&c, 511)); printf("%d ", snarrow(&d, 200)); printf("%f\n", bits(&x, 0x40490fdb));
    printf("%d ", statics(1)); printf("%d ", statics(2)); printf("%d\n", through(4));
    x = 7; y = 9; printf("%d ", once(3, 0)); printf("%d ", once(3, &x)); printf("%d ", swap(&x, &y, 3)); printf("%d\n", swap(&x, &x, 2));
    return 0;
}
