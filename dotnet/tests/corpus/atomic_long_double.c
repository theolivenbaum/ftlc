// += and ++ on an _Atomic long double lost updates where long double is a double in 16 bytes (arm64).
#include <pthread.h>
#include <stdio.h>
static _Atomic long double ld; static _Atomic double d; static _Atomic float fl; static _Atomic int ready;
#define W(n, s) static void *n(void *p) { while (!ready) {} for (int i = 0; i < 20000; i++) { s; } return 0; }
W(a, ld += 1) W(b, ld--; ++ld) W(c, d += 1) W(e, ++d) W(f, d--) W(g, fl++) W(h, --ld)
#define R(n) { pthread_t t[4]; ld = d = fl = 0; ready = 0; for (int i = 0; i < 4; i++) pthread_create(&t[i], 0, n, 0); ready = 1; for (int i = 0; i < 4; i++) pthread_join(t[i], 0); printf(#n " %d %d %d\n", (int)ld, (int)d, (int)fl); }
int main(void) { R(a) R(b) R(c) R(e) R(f) R(g) R(h) }
