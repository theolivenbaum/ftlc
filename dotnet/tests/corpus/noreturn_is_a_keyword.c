// _Noreturn is a keyword, not a macro: # and ## see its name.
#include <stdio.h>
#include <stdlib.h>
#include <stdnoreturn.h>
#define str(x) #x
#define xstr(x) str(x)
#define cat(a, b) a##b
#define xcat(a, b) cat(a, b)
_Noreturn void f(void); noreturn static void g(int a) { printf("g %d\n", a); exit(0); }
static void noreturn h(void); static _Noreturn inline void k(void) { exit(2); }
void h(void) { g(3); }
int cat(x, _Noreturn) = 4; int xcat(y, noreturn) = 5;
#define two noreturn void
two m(void); void m(void) { h(); }
void f(void) { m(); } void (*volatile p)(void) = f;
int main(void) { puts(xstr(noreturn)); puts(xstr(_Noreturn void)); puts(xstr((noreturn))); printf("%d %d\n", x_Noreturn, y_Noreturn);
#ifdef _Noreturn
 puts("macro");
#endif
 if (p == k) k(); p(); }
