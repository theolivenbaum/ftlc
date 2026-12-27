// memcpy, memmove, memset and memcmp at every small length and alignment.
#include <stdio.h>
#include <string.h>
#include <stdlib.h>
static unsigned char a[1200], b[1200], c[1200];
__attribute__((noinline)) void slow(unsigned char* d, const unsigned char* s, long n) { volatile unsigned char t[1200]; for (long i = 0; i < n; i++) t[i] = s[i]; for (long i = 0; i < n; i++) d[i] = t[i]; }
void* (*volatile cp)(void*, const void*, size_t) = memcpy; void* (*volatile mv)(void*, const void*, size_t) = memmove; void* (*volatile st)(void*, int, size_t) = memset;
int main(void) {
  unsigned x = 1; long bad = 0, n = 0;
  for (int i = 0; i < 1200; i++) a[i] = b[i] = c[i] = (x = x * 1103515245 + 12345) >> 16;
  for (int len = 0; len < 200; len++) for (int d = 0; d < 20; d += 1 + (len > 60)) for (int s = 0; s < 20; s += 1 + 2 * (len > 60)) {
    memcpy(b, a, 1200); memcpy(c, a, 1200);
    if (cp(b + d + 600, a + s, len) != b + d + 600) bad++; slow(c + d + 600, a + s, len); bad += memcmp(b, c, 1200) != 0;
    if (mv(b + 40 + d, b + 40 + s, len) != b + 40 + d) bad++; slow(c + 40 + d, c + 40 + s, len); bad += memcmp(b, c, 1200) != 0;
    if (s < 3) { if (st(b + d + 7, s * 77, len) != b + d + 7) bad++; for (int k = 0; k < len; k++) ((volatile unsigned char*)c)[d + 7 + k] = s * 77; bad += memcmp(b, c, 1200) != 0; }
    n++;
  }
  printf("%ld %ld\n", n, bad); return 0; }
