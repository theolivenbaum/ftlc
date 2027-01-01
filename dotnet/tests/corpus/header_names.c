// A program has names like the constants of headers that it did not ask for: REG_NEWLINE, EPERM, SIGINT, FIND, O_RDONLY.
#include <stdio.h>
#include <stdlib.h>
enum { REG_NEWLINE = 7, REG_ICASE = 9 };
struct s { int FIND, O_RDONLY; };
int SIGINT = 4;
static int EPERM(int ENTER) { return ENTER * 2; }
int main(void) {
  struct s x = { 1, 2 };
  printf("%d %d %d %d %d %d\n", REG_NEWLINE, REG_ICASE, x.FIND + x.O_RDONLY, SIGINT, EPERM(5), EXIT_FAILURE);
}
