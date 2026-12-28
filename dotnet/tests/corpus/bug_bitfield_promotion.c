// Csmith: the value of a comma or an assignment that is a narrow unsigned bit-field promotes to int, not to unsigned.
#include <stdio.h>
struct B { unsigned f : 7; int g : 5; unsigned w : 32; unsigned long l : 20; } s = {5, -3, 1, 6}; volatile struct B v = {5, -3, 1, 6}; int i = -7;
int main(void) {
  printf("%d %d %d\n", ((0, s.f) ^ i) < 0, (s.f ^ i) < 0, ((1, v.f) ^ i) < 0); printf("%ld %ld\n", (long)((i, s.f) - 9), (long)((i ? s.f : s.f) ^ i)); printf("%ld\n", (long)((s.f = 5) - 7)); printf("%ld\n", (long)((s.f += 200) - 100));
  printf("%d %ld\n", (s.w - 2) < 0, (long)-(0, s.f)); printf("%ld\n", (long)(((3, v.f) ^ i) % 5)); printf("%ld %ld\n", (long)(s.l - 20), (long)((1, s.g) - 1)); printf("%ld\n", (long)((s.f = s.g = -3) - 127)); return 0; }
