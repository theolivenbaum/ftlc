// Csmith: skipping empty blocks never ended when they form a loop.
#include <stdio.h>
static __attribute__((noinline)) int f(int x) {
  if (x == 77) { if (x & 1) goto a; a: ; goto b; b: ; if (x & 4) goto a; c: ; goto d; d: ; goto c; }
  if (x == 78) for (;;) for (;;) ;
  if (x == 79) { e: ; g: ; if (x) goto e; else goto g; }
  return x + 1;
}
int main(void) { printf("%d\n", f(3)); return 0; }
