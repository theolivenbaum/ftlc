/* Stores: overwritten, joined, of constant data; what calls may see of them. */
#include "common.h"
struct S { signed char a, b; short c; int d; long e; float f; signed char s[7]; };
static struct S g; static int hidden[4]; static int counter; static const int table[] = { 3, 1, 4, 1, 5, 9 };
static const struct { const char *n; int (*f)(int); } ops[2];
static int never_written = 42; static int arr[2][3] = { { 1, 2 }, { 7 } };
volatile int idx = 2, vol;
static NI void see(struct S *s) { h(s->a); h(s->b); h(s->c); h(s->d); h(s->e); hf(s->f); for (int i = 0; i < 7; i++) h(s->s[i]); show("struct"); }
static NI void fill(struct S *s) { s->a = 1; s->b = -2; s->c = 3; s->d = -4; s->e = 5; s->f = -0.0f; for (int i = 0; i < 7; i++) s->s[i] = i; }
static NI void twice(struct S *s) { s->d = 1; s->e = 2; s->d = 3; g.d++; s->e = 4; s->d = 5; }
static NI int between(int *p, int *q) { *p = 1; int r = *q; *p = 2; return r; }
static NI int maybe(int *p, int c) { *p = 1; if (c) *p = 2; else { *p = 3; if (c < 0) *p = 4; } return *p; }
static NI void half(char *p) { p[0] = 1; p[1] = 2; *(int *)p = 0x55667788; p[2] = 9; }
static NI void vols(void) { vol = 1; vol = 2; }
static NI int dbl(int x) { return 2 * x; } static NI int neg(int x) { return -x; }
static const struct { const char *n; int (*f)(int); } fns[2] = { { "dbl", dbl }, { "neg", neg } };
static NI int calls(void) { return fns[0].f(3) + fns[1].f(4) + fns[idx - 1].f(5) + fns[1].n[2] + table[5] + never_written + arr[1][0] + arr[0][2]; }
static NI int stat(int i) { hidden[i] = i; hidden[1]++; return hidden[i] + hidden[1]; }
static NI int *esc(int *p) { return p + 1; }
static NI int through(void) { int v[3] = { 1, 2, 3 }; int *q = esc(v); *q = 9; return v[1]; }
static NI void add(int *p, int n) { for (int i = 0; i < n; i++) *p += i; counter++; }
static NI int byref(void) { int x = 1; add(&x, 5); int c = counter; add(&x, 2); return x * 100 + (counter - c); }
static NI int pure(const int *p) { return p[0] + p[1]; }
static NI int around(void) { int v[2] = { 5, 6 }; int a = pure(v); v[0] = 7; int b = pure(v); v[1] = 8; return a * 100 + b; }
static int shared; static NI void inc(int *p) { *p += 1; shared += 2; *p += 1; } static NI int alias(void) { shared = 1; inc(&shared); return shared; }
static NI float asfloat(int i) { union { int i[2]; float f[2]; } u; u.i[0] = 0; u.i[1] = i; u.i[0] = 5; return u.f[1]; }
int main(void)
{
    struct S s; fill(&s); see(&s); twice(&g); see(&g); twice(&s); see(&s);
    int x = 3; printf("%d ", between(&x, &x)); printf("%d\n", x);
    printf("%d ", maybe(&x, 1)); printf("%d ", maybe(&x, 0)); printf("%d\n", maybe(&x, -1));
    signed char b[8] = { 0 }; half((char *)b); for (int i = 0; i < 8; i++) h(b[i]); show("half");
    vols(); printf("%d %d\n", vol, calls());
    printf("%d ", stat(1)); printf("%d ", stat(2)); printf("%d\n", through());
    printf("%d %d ", byref(), around()); printf("%d %f\n", alias(), asfloat(0x3fc00000));
    return 0;
}
