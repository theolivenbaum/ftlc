// A handler set with SA_SIGINFO was installed as SIG_IGN; stack_t was not declared.
#include <signal.h>
#include <stdio.h>
#include <string.h>
static char alt[65536];
static volatile int on_alt, sender;
static void info(int sig, siginfo_t* i, void* u) {
  char c;
  on_alt = &c >= alt && &c < alt + sizeof alt;
  sender = sig == i->si_signo && u;
}
static volatile int count;
static void plain(int sig) { count += sig; }
int main(void) {
  stack_t s = {0}, old;
  s.ss_sp = alt;
  s.ss_size = sizeof alt;
  printf("%d\n", sigaltstack(&s, 0));
  struct sigaction a = {0}, b;
  a.sa_sigaction = info;
  a.sa_flags = SA_ONSTACK | SA_SIGINFO;
  printf("%d\n", sigaction(SIGUSR1, &a, 0));
  raise(SIGUSR1);
  printf("%d %d\n", on_alt, sender);
  sigaltstack(0, &old);
  printf("%d %d\n", old.ss_sp == alt, (int)old.ss_size);
  sigaction(SIGUSR1, 0, &b);
  printf("%d %d\n", b.sa_sigaction == info, !!(b.sa_flags & SA_SIGINFO));
  a.sa_flags = 0;
  a.sa_handler = plain;
  sigaction(SIGUSR1, &a, 0);
  raise(SIGUSR1);
  printf("%d\n", count);
  printf("%d\n", signal(SIGUSR1, SIG_IGN) == plain);
  raise(SIGUSR1);
  sigaction(SIGUSR1, 0, &b);
  printf("%d %d\n", count, b.sa_handler == SIG_IGN);
  printf("%d\n", signal(SIGUSR1, SIG_DFL) == SIG_IGN);
  sigaction(SIGUSR1, 0, &b);
  printf("%d\n", b.sa_handler == SIG_DFL);
  return 0;
}
