// Constants of headers as numbers wherever one is wanted: #if, case, array sizes, # and ##, initializers.
#include <errno.h>
#include <fcntl.h>
#include <limits.h>
#include <signal.h>
#include <stdio.h>
#define S(x) #x
#define SS(x) S(x)
#define C(a, b) a##b
#define CC(a, b) C(a, b)
#if ENOENT == 2 && defined(EINTR) && SIGINT + 1 == 3
static int CC(v, ENOENT) = 8;
#endif
static const char *const names[] = { [SIGHUP] = "hup", [SIGINT] = "int" };
static int f(int e) { switch (e) { case ENOENT: return 1; case -EINTR: return 2; case EOF: return 3; default: return INT_MIN < EPERM; } }
int main(void) {
  int a[EIO] = { EPERM, [ENOENT] = -ENOENT }; enum { M = ENOENT | O_CREAT };
  printf("%s %s %d %zu %d %s %d %d %d %d %d\n", SS(ENOENT), S(ENOENT), v2, sizeof a / sizeof *a, a[2], names[SIGINT], f(ENOENT), f(-EINTR), f(EOF), f(77), M == (O_CREAT | 2));
}
