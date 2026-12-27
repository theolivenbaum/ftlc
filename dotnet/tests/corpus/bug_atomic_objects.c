// Compound assignment to atomic objects of 16 bytes and to atomic structs was not atomic; atomic structs were not aligned.
#include <pthread.h>
#include <stdatomic.h>
#include <stdio.h>
typedef struct { int a, b; } S8;
typedef struct { long a, b; } S16;
typedef struct { long a[5]; } S40;
static _Atomic __int128 q;
static _Atomic long double ld;
static _Atomic S8 s8;
static _Atomic S16 s16;
static _Atomic S40 s40;
static _Atomic double d;
static _Atomic signed char sc = -1;
static _Atomic unsigned short us;
static _Atomic int ready;
static atomic_int torn;
static long data;
static void* work(void* p) {
  long id = (long)p;
  while (!ready) {}
  if (data != 77) torn++;
  for (int i = 0; i < 4000; i++) {
    q += ((__int128)1 << 64) + 1;
    ld += 1;
    ld--;
    ++ld;
    d += 0.5;
    sc += 3;
    us--;
    s8 = (S8){(int)id, -(int)id};
    s16 = (S16){id, id * 3};
    s40 = (S40){{id, id, id, id, id}};
    S8 x = s8;
    S16 y = s16;
    S40 z = s40;
    if (x.a != -x.b || y.b != y.a * 3 || z.a[0] != z.a[4] || z.a[1] != z.a[3]) torn++;
  }
  return 0;
}
int main(void) {
  pthread_t t[4];
  for (long i = 0; i < 4; i++) pthread_create(&t[i], 0, work, (void*)(i + 1));
  data = 77;
  ready = 1;
  for (int i = 0; i < 4; i++) pthread_join(t[i], 0);
  __int128 v = q;
  printf("%ld %ld %d %.1f %d %d %d\n", (long)(v >> 64), (long)v, (int)ld, d, sc, us, torn);
  printf("%d %d %d\n", (int)_Alignof(_Atomic S8), (int)_Alignof(_Atomic S16), (int)_Alignof(_Atomic S40));
  __int128 old = q++;
  printf("%ld %ld\n", (long)old, (long)q);
  printf("%ld\n", (long)(q *= 3));
  S16 r = s16 = (S16){5, 6};
  printf("%ld %ld\n", r.a, r.b);
  return 0;
}
