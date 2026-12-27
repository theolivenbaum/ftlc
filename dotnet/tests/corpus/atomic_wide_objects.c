// Plain use of _Atomic objects wider than a register is atomic, and they are aligned to their size.
// (clang -O0 loses updates of _Atomic _Complex: the expected output is what gcc and clang -O2 print.)
#include <stdio.h>
#include <stdatomic.h>
#include <pthread.h>
struct S { int a, b, c, d, e; }; struct T { long a, b; }; struct C { char x[4]; }; struct D { int x, y; };
_Atomic struct S s; _Atomic struct T t; _Atomic struct C c; _Atomic struct D d;
_Atomic __int128 q; _Atomic long double ld; _Atomic _Complex double z; _Atomic _Float16 h; _Atomic float f; _Atomic double g; _Atomic(int*) p; _Atomic _Bool b; _Atomic unsigned char uc;
_Atomic _Complex float zf;
enum { N = 4000 };
static void* run(void* a) {
  for (int k = 0; k < N; k++) {
    q += ((__int128)1 << 64) + 1; z += 1 + 2.0i; h += 1; f += 1; g -= 1; p++; uc += 3; zf += 1;
    struct D o = atomic_load(&d), n; do { n = o; n.x++; n.y--; } while (!atomic_compare_exchange_weak(&d, &o, n));
    struct T o2 = t, n2; do { n2 = o2; n2.a++; n2.b--; } while (!atomic_compare_exchange_strong(&t, &o2, n2));
    struct S o3 = s, n3; do { n3 = o3; n3.a++; n3.b += 2; n3.c--; } while (!atomic_compare_exchange_strong(&s, &o3, n3));
    b ^= 1;
  }
  return 0;
}
int main(void) {
  int arr[2];
  p = arr;
  pthread_t th[4];
  for (int k = 0; k < 4; k++) pthread_create(&th[k], 0, run, 0);
  for (int k = 0; k < 4; k++) pthread_join(th[k], 0);
  struct S x = s; struct T y = t; struct D w = d; __int128 qq = q; _Complex double zz = z;
  printf("%d %d %d %ld %ld %d %d\n", x.a, x.b, x.c, y.a, y.b, w.x, w.y);
  printf("%ld %ld %Lg %g %g %g %g %td %d %d %g\n", (long)(qq >> 64), (long)qq, (long double)ld, __real__ zz, __imag__ zz, (double)f, (double)g, p - arr, (int)b, uc, __real__ (_Complex float)zf);
  printf("%zu %zu %zu %zu %zu %zu\n", sizeof s, _Alignof(_Atomic struct S), sizeof c, _Alignof(_Atomic struct C), _Alignof(_Atomic struct D), _Alignof(_Atomic struct T));
  struct C c1 = {"ab"}, c2; atomic_store(&c, c1); c2 = atomic_exchange(&c, (struct C){"cd"}); printf("%s %s\n", c2.x, ((struct C)c).x);
  printf("%d\n", (int)(q = 5, q++, ++q, q--, q));
}
