// c23
// Names of headers, qualifiers of arrays through ?:, mode of an enumeration, attributes among qualifiers.
#include <stdnoreturn.h>
#include <stdalign.h>
#include <stdatomic.h>
#include <stdio.h>
#include <math.h>
#include <stdlib.h>
noreturn void f(void); _Noreturn void g(void); [[noreturn]] void h(void); int *[[]] const *[[]] volatile pp; static noreturn void j(int x){ exit(x); }
atomic_int_least8_t a; atomic_uint_fast64_t b = 5; double q = 0.0; const char c = "abc"[1]; double n = 0;
typedef enum { D1 = 1 } __attribute__ ((mode(word))) D;
#if u8'\xff' < 0
#error
#endif
int main(void){ a++; b--; const int m = 3; struct { int i:3; } s = {3}; int k[2][2]={{1,2},{3,4}}; const int (*u)[2] = k; int (*v)[2] = k+1;
 printf("%d %d %d %d %zu %d %d %d\n", a, (int)b, c, s.i, sizeof(D) / sizeof(void *) * 8, (*(m > 2 ? (const int (*)[2])u : (const int (*)[2])v))[1], 1, alignof(int)); j(0); }
