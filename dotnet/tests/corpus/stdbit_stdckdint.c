// c23
#include <stdbit.h>
#include <stdckdint.h>
#include <stdio.h>
#include <limits.h>
#include <stdint.h>
int main(void) {
  int r; unsigned char uc; long l; unsigned long long ull; short sh;
  printf("%d", ckd_add(&r, INT_MAX, 1)); printf(" %d\n", r);
  printf("%d", ckd_mul(&uc, 100, 3)); printf(" %d\n", uc);
  printf("%d", ckd_sub(&ull, 1, 2u)); printf(" %llu\n", ull);
  printf("%d", ckd_add(&l, LONG_MAX, -1ull)); printf(" %ld\n", l);
  printf("%d", ckd_sub(&sh, -30000, 5000)); printf(" %d\n", sh);
}
