// The largest value of a choice says nothing about its lower bits: (x ? byte : 0xBD05B0A0) & 15 is not 0.
#include <stdio.h>
#define N __attribute__((noinline))
N long loop(unsigned long a, unsigned char b) {
  signed char z = 0; short v = 0;
  for (int k = 0; k < 3; k++)
    switch (((z >= a ? b : 3171271840u) | (a != v ? 1u : z)) & 15) { case 7: v = -1; }
  return v;
}
N unsigned either(int c, unsigned char b, unsigned x) { return ((c ? b : 0x1000u) | (x & 1)) & 15; }
N unsigned small(int c, int d, unsigned x) { return ((c ? 6u : d ? 1u : 4u) ^ x) & 1; }
N unsigned shifted(int c, unsigned char b, unsigned x) { return (((c ? b : 0x8000u) | x << 16) >> 2) & 7; }
N unsigned joined(int n, unsigned x) { unsigned v = 8; for (int i = 0; i < n; i++) v = i & 1 ? 8 : 3; return (v | x << 4) & 7; }
int main(void) {
  printf("%ld %ld %ld %ld\n", loop(0, 0x87), loop(0, 0x86), loop(5, 7), loop(0, 7));
  for (int c = 0; c < 2; c++) printf("%u %u %u %u %u\n", either(c, 0x5B, 7), small(c, 0, 5), small(c, 1, 4), shifted(c, 0xFF, 3), joined(c + 1, 9));
}
