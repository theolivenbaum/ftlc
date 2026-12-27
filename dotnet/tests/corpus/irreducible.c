// Loops with several entries: gotos into them, cases inside them, computed gotos; and values that live around them.
#include <stdio.h>
static int two(int n, int from) {
  int a = 0, b = 1, k = 0;
  if (from) goto second;
first:
  a += b & 1023; k++;
  if (k > n) return a * 1000 + b;
second:
  b += (a ^ k) & 255; k++;
  if (k & 4) goto first;
  if (k <= n) goto second;
  return b * 1000 + a;
}
static unsigned nested(unsigned x, int way) {
  unsigned s = 0, i = 0, j = 0, turns = 0;
  switch (way) { case 1: goto inner; case 2: goto middle; case 3: goto last; }
outer:
  for (i = 0; i < 7; i++) {
    s = s * 31 + i;
  middle:
    do {
      j++;
    inner:
      if (++turns > 200) return s + j;
      s ^= x + j;
      if (s % 11 == 3) goto last;
    } while (j % 5);
    continue;
  last:
    s += 17; j += 2;
    if (j > 60) return s;
    if (s & 1) goto inner;
    if (s & 2) goto middle;
  }
  if (j < 40) goto outer;
  return s ^ j;
}
static int duff(char* to, const char* from, int count) {
  int n = (count + 7) / 8, turns = 0;
  switch (count % 8) {
  case 0: do { *to++ = *from++;
  case 7: *to++ = *from++;
  case 6: *to++ = *from++;
  case 5: *to++ = *from++;
  case 4: *to++ = *from++;
  case 3: *to++ = *from++;
  case 2: *to++ = *from++;
  case 1: *to++ = *from++; turns++;
             } while (--n > 0);
  }
  return turns;
}
static long machine(const unsigned char* code) {
  static void* const op[] = {&&add, &&dup, &&mul, &&jump, &&swap, &&stop};
  long a = 1, b = 2, steps = 0;
#define NEXT if (++steps > 500) goto stop; goto *op[*code++]
  NEXT;
add: a = (a + b) % 1000003; NEXT;
dup: b = a; NEXT;
mul: a = a * b % 1000003; NEXT;
jump: { signed char d = (signed char)*code++; if (a % 7) code += d; } NEXT;
swap: { long t = a; a = b; b = t; } NEXT;
stop: return a * 1000 + b + steps;
}
static double mixed(int n) {
  double d = 0.5; float f = 1; int i = 0, turns = 0;
  if (n % 3 == 0) goto odd;
  while (i < n) {
    d = d * 1.5 - f; i++;
    if (i % 3 == 1) { odd: f += (float)i / 4; i++; if (f > 9) f = -f; }
    if (d < -100 && ++turns < 20) goto odd;
  }
  return d + f;
}
int main(void) {
  for (int n = 0; n < 30; n += 5) printf("%d %d ", two(n, 0), two(n, 1));
  puts("");
  for (int w = 0; w < 4; w++) for (unsigned x = 1; x < 4000; x = x * 7 + w) printf("%u ", nested(x, w));
  puts("");
  char from[64], to[64] = {0};
  for (int k = 0; k < 64; k++) from[k] = (char)('!' + k);
  for (int n = 1; n < 40; n += 6) { int t = duff(to, from, n); to[n] = 0; printf("%d %s\n", t, to); }
  static const unsigned char a[] = {0, 1, 0, 2, 4, 3, (unsigned char)-7, 0, 5}, b[] = {1, 2, 0, 3, (unsigned char)-5, 4, 0, 3, (unsigned char)-9, 5};
  printf("%ld %ld\n", machine(a), machine(b));
  for (int n = 0; n < 40; n += 7) printf("%.6g ", mixed(n));
  puts("");
  return 0;
}
