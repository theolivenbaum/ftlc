// Speed of generated code. Each kernel first runs for warm-up (caches, branch predictors, clock), then is timed in batches; the
// best batch counts. Output: name, nanoseconds per run, checksum (must be the same for all compilers).
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
typedef unsigned char u8; typedef unsigned u32; typedef unsigned long u64;
#define NI __attribute__((noinline))
static double now(void) { struct timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return (double)t.tv_sec * 1e9 + (double)t.tv_nsec; }
static u32 seed; static u32 rnd(void) { return seed = seed * 1664525u + 1013904223u; }
static u8 bytes[65536], out[65536]; static int ints[16384], work[16384]; static double da[128 * 128], db[128 * 128], dc[128 * 128]; static float fa[16384], fb[16384];
static NI u64 crc(void) { u32 c = ~0u; for (int i = 0; i < 4096; i++) { c ^= bytes[i]; for (int k = 0; k < 8; k++) c = c >> 1 ^ (0xEDB88320u & -(c & 1)); } return ~c; }
static void quick(int* a, int n) { while (n > 1) { int p = a[n / 2], i = 0, j = n - 1; while (i <= j) { while (a[i] < p) i++; while (a[j] > p) j--; if (i <= j) { int t = a[i]; a[i++] = a[j]; a[j--] = t; } } quick(a, j + 1); a += i; n -= i; } }
static NI u64 sort(void) { memcpy(work, ints, sizeof work); quick(work, 16384); return (u64)(work[100] ^ work[9000]); }
static NI u64 matmul(void) { for (int i = 0; i < 64; i++) for (int j = 0; j < 64; j++) { double s = 0; for (int k = 0; k < 64; k++) s += da[i * 64 + k] * db[k * 64 + j]; dc[i * 64 + j] = s; } return (u64)dc[1000]; }
static NI u64 stencil(void) { for (int t = 0; t < 4; t++) for (int y = 1; y < 127; y++) for (int x = 1; x < 127; x++) dc[y * 128 + x] = 0.25 * (da[y * 128 + x - 1] + da[y * 128 + x + 1] + da[y * 128 + x - 128] + da[y * 128 + x + 128]); return (u64)(dc[5000] * 1000); }
static NI u64 saxpy(void) { for (int i = 0; i < 16384; i++) fb[i] = fa[i] * 1.5f + 2.0f; return (u64)fb[77]; }
static NI u64 sum(void) { u32 s = 0; for (int i = 0; i < 16384; i++) s += (u32)ints[i]; return s; }
static int queens(u32 all, u32 c, u32 l, u32 r) { if (c == all) return 1; int k = 0; for (u32 f = all & ~(c | l | r); f; f &= f - 1) { u32 b = f & -f; k += queens(all, c | b, (l | b) << 1, (r | b) >> 1); } return k; }
static NI u64 nqueens(void) { return (u64)queens(255, 0, 0, 0); }
static NI u64 sieve(void) { memset(out, 1, sizeof out); int n = 0; for (int i = 2; i < 65536; i++) if (out[i]) { n++; for (int j = i * 2; j < 65536; j += i) out[j] = 0; } return (u64)n; }
static NI u64 divide(void) { u64 s = 0; for (u32 i = 1; i < 10000; i++) s += i / 10 + i % 7 + (u64)((int)i / -13); return s; }
static NI u64 strings(void) { char b[64]; u64 s = 0; for (int i = 0; i < 100; i++) { sprintf(b, "%d:%x:%s", i * 7919, i, "text"); s = s * 31 + strlen(b) + (u64)atoi(b); } return s; }
static NI u64 nbody(void) { static const double M[5] = {39.4, .037, .011, .0017, .002}; double p[5][3], v[5][3]; for (int i = 0; i < 5; i++) for (int k = 0; k < 3; k++) p[i][k] = i * 3.7 + k * 1.3 - 4, v[i][k] = (i ^ k) * 0.1; for (int s = 0; s < 100; s++) { for (int i = 0; i < 5; i++) for (int j = i + 1; j < 5; j++) { double d[3], q = 0; for (int k = 0; k < 3; k++) d[k] = p[i][k] - p[j][k], q += d[k] * d[k]; double m = 0.001 / (q * __builtin_sqrt(q)); for (int k = 0; k < 3; k++) v[i][k] -= d[k] * M[j] * m, v[j][k] += d[k] * M[i] * m; } for (int i = 0; i < 5; i++) for (int k = 0; k < 3; k++) p[i][k] += 0.001 * v[i][k]; } return (u64)(p[0][0] * -1e6); }
static NI u64 interp(void) { static const u8 P[] = {1, 2, 3, 4, 1, 5, 2, 6, 0}; u64 a = 1, b = 2; for (int n = 0; n < 1000; n++) for (const u8* p = P;; p++) { switch (*p) { case 1: a += b; continue; case 2: b ^= a >> 3; continue; case 3: a *= 5; continue; case 4: b -= a; continue; case 5: a = a << 7 | a >> 57; continue; case 6: b += 11; continue; default: break; } break; } return a ^ b; }
struct T { struct T *l, *r; int k; }; static struct T* mk(int d) { struct T* t = malloc(sizeof *t); t->k = d; t->l = d ? mk(d - 1) : 0; t->r = d ? mk(d - 1) : 0; return t; } static int cnt(struct T* t) { return t ? 1 + cnt(t->l) + cnt(t->r) : 0; } static void del(struct T* t) { if (t) { del(t->l); del(t->r); free(t); } } static NI u64 trees(void) { struct T* t = mk(10); int n = cnt(t); del(t); return (u64)n; }
static u64 sink;
static void bench(const char* name, u64 (*volatile f)(void)) { double t0 = now(), one; long n = 0; u64 r = 0; do { r = f(); n++; } while (now() - t0 < 5e7); one = 5e7 / (double)n; long batch = (long)(1e7 / one) + 1; double best = 1e30; for (int k = 0; k < 15; k++) { double s = now(); for (long i = 0; i < batch; i++) sink += f(); double e = (now() - s) / (double)batch; if (e < best) best = e; } printf("%s %.1f %lx\n", name, best, r); }
int main(void) { seed = 1; for (int i = 0; i < 65536; i++) bytes[i] = (u8)(rnd() >> 24); for (int i = 0; i < 16384; i++) ints[i] = (int)rnd(), fa[i] = (float)(rnd() >> 16), da[i] = (double)(rnd() >> 20), db[i] = (double)(rnd() >> 22);
#define B(f) bench(#f, f);
  B(crc) B(sort) B(matmul) B(stencil) B(saxpy) B(sum) B(nqueens) B(sieve) B(divide) B(strings) B(nbody) B(interp) B(trees) return 0; }
