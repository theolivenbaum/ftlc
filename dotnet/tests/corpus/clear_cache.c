#include <stdio.h>
#include <string.h>
#include <sys/mman.h>
// Code that the program writes itself.
#ifdef __aarch64__
static unsigned code[] = { 0x52800000, 0xd65f03c0 };
static void number(unsigned *to, int n) { to[0] = 0x52800000 | n << 5; to[1] = code[1]; }
#else
static unsigned code[2];
static void number(unsigned *to, int n) { memcpy(to, "\xb8\0\0\0\0\xc3", 6); memcpy((char *)to + 1, &n, 4); }
#endif
int main(void) {
  unsigned *p = mmap(0, 4096, PROT_READ | PROT_WRITE | PROT_EXEC, MAP_PRIVATE | MAP_ANONYMOUS, -1, 0);
  if (p == MAP_FAILED) return 1;
  int sum = 0;
  for (int k = 0; k < 50; k++) {
    unsigned *at = p + k % 7 * 5;
    number(at, k * 3);
    __builtin___clear_cache((char *)at, (char *)at + sizeof code);
    int (*volatile f)(void) = (int (*)(void))at;
    sum += f() == k * 3;
  }
  printf("%d\n", sum);
}
