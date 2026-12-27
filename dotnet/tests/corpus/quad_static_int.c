// A quad constant made from an integer of more than 53 bits is exact.
#include <stdio.h>
int main(void) {
  static __float128 a = 0x7fffffffffffffffL, b = 0xffffffffffffffffUL; volatile long x = 0x7fffffffffffffffL; volatile unsigned long y = -1;
  __float128 c = 0x7ffffffffffffff1L;
  printf("%d %d %ld\n", a == (__float128)x, b == (__float128)y, (long)c);
}
