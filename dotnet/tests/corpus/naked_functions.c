// A naked function is its asm and nothing more.
#include <stdio.h>
#ifdef __x86_64__
int helper(int x) { return x * 3; }
__attribute__((naked)) int add(int a, int b) { __asm__("leal (%rdi,%rsi), %eax\n\tret"); }
__attribute__((naked, noinline, used)) static long twice(long a) {
  __asm__ volatile("mov %rdi, %rax");
  __asm__("add %rax, %rax");
  __asm__("ret");
}
__attribute__((naked)) int through(int a) { __asm__("sub $8, %rsp; call helper; add $8, %rsp; inc %eax; ret"); }
#else
int add(int a, int b) { return a + b; }
long twice(long a) { return 2 * a; }
int through(int a) { return 3 * a + 1; }
#endif
int main(void) {
  int (*p)(int, int) = add;
  printf("%d %d %ld %d\n", add(2, 3), p(4, 5), twice(1L << 40), through(5));
}
