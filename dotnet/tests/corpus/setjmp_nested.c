// longjmp to the right frame: through several functions, to outer handlers, in loops, between calls of one function with two
// buffers; variables that did not change keep their values.
#include <setjmp.h>
#include <stdio.h>
static jmp_buf outer, inner; static int log_[64], n;
static void note(int k) { if (n < 64) log_[n++] = k; }
static void deep(int k, jmp_buf* to) { char pad[k * 8 + 1]; pad[0] = (char)k; pad[k] = 1; if (k == 0) longjmp(*to, 5); deep(k - 1, to); note(pad[0]); }
static int handler(int k) {
  int r = setjmp(inner);
  if (r) { note(100 + r); if (k == 2) longjmp(outer, 9); return r; }
  deep(k * 3, &inner);
  return -1;
}
static int recursive(int k) {
  jmp_buf here;
  int r = setjmp(here);
  if (r) return r + k;
  if (k == 0) return 0;
  int s = recursive(k - 1);
  note(s);
  longjmp(here, s + 1);
}
static int two(int which) {
  jmp_buf a, b;
  volatile int turns = 0; int fixed = which * 7 + 1;
  switch (setjmp(a)) { case 0: note(1); break; case 1: note(2); return fixed + turns; default: note(3); turns += 10; }
  if (setjmp(b) == 0) { note(4); if (which) longjmp(a, turns ? 1 : 2); longjmp(b, 3); }
  note(5);
  if (turns++ < 3) longjmp(b, 1);
  return fixed * 100 + turns;
}
static int loop(void) {
  volatile int sum = 0;
  for (volatile int i = 0; i < 6; i++) {
    jmp_buf b;
    int r = setjmp(b);
    if (r > 3) continue;
    sum = sum + r + i;
    longjmp(b, r + 1);
  }
  return sum;
}
int main(void) {
  for (int k = 0; k < 3; k++) {
    int r = setjmp(outer);
    if (r) { printf("outer %d\n", r); break; }
    printf("handler %d\n", handler(k));
  }
  printf("%d\n", recursive(5));
  printf("%d\n", two(0)); printf("%d\n", two(1));
  printf("%d\n", loop());
  for (int k = 0; k < n; k++) printf("%d ", log_[k]);
  if (setjmp(outer) == 0) longjmp(outer, 0); else puts("one");
  return 0;
}
