// The generic functions of <stdatomic.h> on objects of every size, _Atomic, volatile, and behind pointers.
#include <stdatomic.h>
#include <stdio.h>
#include <string.h>
#include <complex.h>
#define T(name, type, first, second) static void name(void) { \
  static _Atomic type a; volatile _Atomic type v; _Atomic type *p = &a; type one = first, two = second, r, e; memset(&r, 0, sizeof r); \
  atomic_init(&a, one); atomic_store(&v, two); atomic_store_explicit(p, two, memory_order_release); r = atomic_load(&a); int n = !memcmp(&r, &two, sizeof r); \
  r = atomic_exchange(p, one); n = n * 2 + !memcmp(&r, &two, sizeof r); r = atomic_load_explicit(&v, memory_order_acquire); n = n * 2 + !memcmp(&r, &two, sizeof r); \
  e = two; n = n * 2 + !atomic_compare_exchange_strong(p, &e, two); n = n * 2 + !memcmp(&e, &one, sizeof e); while (!atomic_compare_exchange_weak(p, &e, two)) {} r = *p; n = n * 2 + !memcmp(&r, &two, sizeof r); \
  *p = one; r = atomic_exchange_explicit(&v, *p, memory_order_relaxed); n = n * 2 + !memcmp(&r, &two, sizeof r); r = v; n = n * 2 + !memcmp(&r, &one, sizeof r); \
  printf(#name " %d %d\n", (int)sizeof r, n); }
typedef struct { int a[2]; } A8; typedef struct { long a[2]; } A16; typedef struct { int a[10]; } A40; typedef struct { char a[33]; } A33;
T(ch, char, 1, 2) T(d, double, 1, 2) T(f, float, 1, 2) T(l, long, 1, 2) T(i128, __int128, 1, 2) T(cd, double complex, 1, 2) T(cf, float complex, 1, 2)
T(a8, A8, {{1}}, {{2}}) T(a16, A16, {{1}}, {{2}}) T(a40, A40, {{1}}, {{2}}) T(a33, A33, {{1}}, {{2}})
int main(void) { ch(); d(); f(); l(); i128(); cd(); cf(); a8(); a16(); a40(); a33(); }
