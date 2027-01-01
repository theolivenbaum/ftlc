// Macros and functions of the headers of sockets and of files that programs of others needed: CMSG_*, mknod.
#include <arpa/inet.h>
#include <errno.h>
#include <inttypes.h>
#include <net/if.h>
#include <netinet/in.h>
#include <stdio.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/stat.h>
#include <sys/uio.h>
#include <unistd.h>
#if !defined(_STDIO_H) || !defined(errno) || !defined(st_mtime) || !defined(IN6ADDR_ANY_INIT) || !defined(CMSG_DATA)
#error
#endif
static void pass(void) {
  int s[2], file[2]; char c = 'x', buffer[CMSG_SPACE(sizeof(int))] = { 0 };
  socketpair(AF_UNIX, SOCK_STREAM, 0, s); pipe(file);
  struct iovec io = { &c, 1 }; struct msghdr h = { .msg_iov = &io, .msg_iovlen = 1, .msg_control = buffer, .msg_controllen = sizeof buffer };
  struct cmsghdr *m = CMSG_FIRSTHDR(&h); m->cmsg_level = SOL_SOCKET; m->cmsg_type = SCM_RIGHTS; m->cmsg_len = CMSG_LEN(sizeof(int));
  memcpy(CMSG_DATA(m), &file[1], sizeof(int));
  long sent = sendmsg(s[0], &h, 0); memset(buffer, 0, sizeof buffer);
  long got = recvmsg(s[1], &h, 0); int there = -1; m = CMSG_FIRSTHDR(&h); memcpy(&there, CMSG_DATA(m), sizeof there);
  char text[3] = { 0 }; write(there, "ok", 2); read(file[0], text, 2);
  printf("%ld %ld %s %d\n", sent, got, text, CMSG_NXTHDR(&h, m) == NULL);
}
int main(void) {
  pass();
  char name[40]; snprintf(name, sizeof name, "/tmp/nod%d", (int)getpid()); struct stat t;
  int a = mknod(name, S_IFIFO | 0600, 0), b = mknod(name, S_IFIFO | 0600, 0), e = errno; stat(name, &t); unlink(name);
  printf("%d %d %d %d %d\n", a, b, e == EEXIST, S_ISFIFO(t.st_mode), IFNAMSIZ);
  int64_t n; printf("%d\n", sscanf("101", "%" SCNd64, &n));
}
