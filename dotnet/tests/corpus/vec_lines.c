// Statements that become vectors: elements next to each other, computed alike. With memory that overlaps in every way, lanes
// that differ, lanes that are read again, values that depend on the store before.
#include "common.h"
typedef struct { double x, y, z, w; } D4; typedef struct { float r, g, b, a; } C4; typedef struct { i32 a, b, c, d; } I4; typedef struct { u64 p, q; } L2;
#define P(T) \
  static NI void add_##T(T* d, const T* a, const T* b) { T t0 = a[0] + b[0], t1 = a[1] + b[1], t2 = a[2] + b[2], t3 = a[3] + b[3], t4 = a[4] + b[4], t5 = a[5] + b[5], t6 = a[6] + b[6], t7 = a[7] + b[7]; d[0] = t0; d[1] = t1; d[2] = t2; d[3] = t3; d[4] = t4; d[5] = t5; d[6] = t6; d[7] = t7; } \
  static NI void seq_##T(T* d, const T* a) { d[0] = a[0] * 3; d[1] = a[1] * 3; d[2] = a[2] * 3; d[3] = a[3] * 3; } \
  static NI void chain_##T(T* d) { d[1] = d[0] + 1; d[2] = d[1] + 1; d[3] = d[2] + 1; d[4] = d[3] + 1; } \
  static NI void rev_##T(T* d) { T a = d[0], b = d[1], c = d[2], e = d[3]; d[0] = e; d[1] = c; d[2] = b; d[3] = a; } \
  static NI void mixed_##T(T* d, const T* a, T x) { T t0 = a[0] + x, t1 = a[1] - x, t2 = x + a[2], t3 = a[3] - x; d[3] = t3; d[1] = t1; d[0] = t0; d[2] = t2; h((u64)(i64)t1); h((u64)(i64)t3); } \
  static NI T again_##T(T* d, const T* a) { T t0 = a[0] - a[4], t1 = a[1] - a[5], t2 = a[2] - a[6], t3 = a[3] - a[7]; d[0] = t0; d[1] = t1; d[2] = t2; d[3] = t3; return (T)(t0 * t0 + t1 * t1 + t2 * t2); } \
  static NI void between_##T(T* d, T* a, T* o) { d[0] = a[0]; *o = 7; d[1] = a[1]; d[2] = a[2]; h((u64)(i64)*o); d[3] = a[3]; } \
  static NI void run_##T(void) { for (int o = 0; o < 9; o++) for (int q = 0; q < 9; q += 2) { T w[32]; for (int k = 0; k < 32; k++) w[k] = (T)(k * 5 % 23 + 1); \
    add_##T(w + 8, w + o, w + q); seq_##T(w + 4, w + o); chain_##T(w + o); rev_##T(w + q); mixed_##T(w + q, w + o, 3); h((u64)(i64)again_##T(w + o, w + q)); between_##T(w + 4, w + o, w + q); \
    for (int k = 0; k < 32; k++) h((u64)(i64)w[k]); } show(#T); }
P(u8) P(i16) P(u16) P(i32) P(u32) P(i64) P(u64) P(float) P(double)
static NI void blend(C4* d, const C4* a, const C4* b, float t) { C4 r = {a->r * (1 - t) + b->r * t, a->g * (1 - t) + b->g * t, a->b * (1 - t) + b->b * t, a->a * (1 - t) + b->a * t}; *d = r; }
static NI void mulc(double* r, const double* a, const double* b) { double x = a[0] * b[0] - a[1] * b[1], y = a[0] * b[1] + a[1] * b[0]; r[0] = x; r[1] = y; }
static NI void sqrts(D4* d, const D4* a) { D4 t = {__builtin_sqrt(a->x), __builtin_sqrt(a->y), __builtin_sqrt(a->z), __builtin_sqrt(a->w)}; t.x = -t.x; t.y = -t.y; t.z = -t.z; t.w = -t.w; *d = t; }
static NI void bits(I4* d, I4 a, I4 b) { d->a = ~(a.a & b.a) >> 3; d->b = ~(a.b & b.b) >> 3; d->c = ~(a.c & b.c) >> 3; d->d = ~(a.d & b.d) >> 3; }
static NI void zero(I4* d, L2* l) { d->a = 0; d->b = 0; d->c = 0; d->d = 0; l->p = 1; l->q = ~0ul; }
static NI void swap(u64* a) { u64 t = a[0]; a[0] = a[1]; a[1] = t; }
static NI u64 loop(L2* v, int n) { u64 s = 0; for (int k = 0; k < n; k++) { L2 t = v[k]; t.p += s; t.q += s; v[k] = t; s = s * 3 + t.p + t.q; } return s; }
int main(void) {
  run_u8(); run_i16(); run_u16(); run_i32(); run_u32(); run_i64(); run_u64(); run_float(); run_double();
  C4 c[3] = {{1, 2, 3, 4}, {-0.0f, 5, 8, 1}}; blend(c + 2, c, c + 1, .3f); blend(c, c, c + 1, .7f); for (int k = 0; k < 12; k++) hf(((float*)c)[k]); show("blend");
  double u[4] = {1.5, 2.5, 3, -4}; mulc(u, u, u + 2); mulc(u + 1, u, u + 2); mulc(u + 1, u + 2, u); for (int k = 0; k < 4; k++) hd(u[k]); show("complex");
  D4 e = {0.0, 2, -1, 1e300}; sqrts(&e, &e); hd(e.x); hd(e.y); hd(e.z); hd(e.w); show("sqrt");
  I4 i = {1, -2, 3, INT_MIN}, j; bits(&j, i, (I4){-1, 77, 5, -9}); h((u64)j.a); h((u64)j.b); h((u64)j.c); h((u64)j.d); L2 l; zero(&j, &l); h((u64)(j.a | j.b | j.c | j.d)); hq(l.p + (u128)l.q); show("ints");
  u64 s[3] = {7, 8, 9}; swap(s); swap(s + 1); h(s[0]); h(s[1]); h(s[2]); L2 v[9]; memset(v, 5, sizeof v); h(loop(v, 9)); h(v[8].p); show("pairs");
  return 0;
}
