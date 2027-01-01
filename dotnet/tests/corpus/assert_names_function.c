// A failed assertion says in which function it is.
#include <assert.h>
#include <stdio.h>
#include <string.h>
#include <sys/wait.h>
#include <unistd.h>
static int checked(int n) { assert(n > 0 && "positive"); return n; }
int main(void) {
  int p[2], status;
  if (pipe(p)) return 1;
  if (!fork()) { dup2(p[1], 2); close(p[0]); return checked(0); }
  close(p[1]);
  char b[512];
  size_t n = 0;
  for (ssize_t k; n < sizeof b - 1 && (k = read(p[0], b + n, sizeof b - 1 - n)) > 0;) n += k;
  b[n] = 0;
  wait(&status);
  char* s = strstr(b, ".c:");
  printf("%d %d %d\n", WIFSIGNALED(status), s && strstr(s, "checked") && !strstr(s, "main"), s && strstr(s, "Assertion `n > 0") != NULL);
}
