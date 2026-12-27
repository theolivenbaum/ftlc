// The headers of freestanding programs define their own names and no others.
#include <limits.h>
#include <stdarg.h>
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <float.h>
extern int printf(const char*, ...);
enum { EOF = 7, EINVAL, SEEK_SET, SIGINT, O_RDONLY, M_PI, NDEBUG_LEVEL, stdin = 40, errno, FILENAME_MAX, EXIT_FAILURE = 9, PROT_READ, RAND_MAX, LOG_ERR };
int i;
void* p;
static int first(int n, ...) {
  va_list ap;
  va_start(ap, n);
  n = va_arg(ap, int);
  va_end(ap);
  return n;
}
struct s { char c; int x; };
static int once(void* x) {
  void* q = (int (*)[++i]){x};
  (int (*)[++i]){x};
  int(**r)[++i] = &(int (*)[i]){x};
  return q == x && *r == x;
}
int a$b(void) { return 1; }
int main(void) {
  printf("%d %d %d %d %d %d %d\n", EOF, EINVAL, stdin, errno, EXIT_FAILURE, FILENAME_MAX, LOG_ERR);
  printf("%d %u %zu %d %d %d\n", INT_MAX, UINT32_MAX, offsetof(struct s, x), first(1, 5), true, DBL_DIG);
  printf("%d %ld %d %d %d\n", CHAR_BIT, INT64_C(5), NULL == p, UINT_LEAST16_MAX, a$b());
  int ok = once(&p);
  printf("%d %d\n", ok, i);
}
