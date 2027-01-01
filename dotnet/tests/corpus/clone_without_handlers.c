// fork runs the handlers of pthread_atfork, clone does not.
#define _GNU_SOURCE
#include <pthread.h>
#include <sched.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/wait.h>
#include <unistd.h>
static int before, parent, child;
static void a(void) { before++; }
static void b(void) { parent++; }
static void c(void) { child++; }
static int f(void* p) { return 10 * before + child + *(int*)p; }
int main(void) {
  int x = 3, s, r; char* stack = malloc(1 << 16);
  pthread_atfork(a, b, c);
  r = clone(f, stack + (1 << 16), SIGCHLD, &x);
  waitpid(r, &s, 0); printf("%d %d %d %d\n", r > 0, WEXITSTATUS(s), before, parent);
  fflush(stdout); r = fork(); if (!r) _exit(f(&x));
  waitpid(r, &s, 0); printf("%d %d %d %d\n", r > 0, WEXITSTATUS(s), before, parent);
}
