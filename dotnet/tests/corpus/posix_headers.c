// Headers whose functions only the programs that include them have.
#include <err.h>
#include <ftw.h>
#include <glob.h>
#include <grp.h>
#include <netdb.h>
#include <pwd.h>
#include <stdio.h>
#include <string.h>
#include <sys/utsname.h>
#include <termios.h>
int ECHO_ = ECHO | ICANON;
int main(void) {
  struct utsname u;
  int ok = uname(&u); printf("%d %d\n", ok, strlen(u.sysname) > 0);
  struct termios t = {0};
  t.c_lflag |= ECHO_; t.c_cc[VMIN] = 1;
  cfmakeraw(&t);
  printf("%d %d %zu %d\n", (int)t.c_lflag, t.c_cc[VMIN], sizeof t.c_cc, TCSAFLUSH);
  glob_t g;
  printf("%d\n", glob("/no-such-directory/*", GLOB_NOSORT, 0, &g) == GLOB_NOMATCH);
  printf("%d", glob("/no-such-directory/*", GLOB_NOCHECK, 0, &g)); printf(" %zu %s\n", g.gl_pathc, g.gl_pathv[0]);
  globfree(&g);
  struct protoent *p = getprotobyname("tcp"); printf("%s %d\n", p->p_name, p->p_proto);
  struct passwd *w = getpwnam("no such user"); struct group *r = getgrnam("no such group"); printf("%d %d\n", !w, !r);
}
