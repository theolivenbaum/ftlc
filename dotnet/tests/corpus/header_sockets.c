// Macros and functions of the headers of sockets and of files that programs of others needed: IN6ADDR_*, IN6_*, CMSG_*, mknod.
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
static void addresses(void) {
  struct in6_addr a = IN6ADDR_ANY_INIT, l = IN6ADDR_LOOPBACK_INIT, m, v, k, c;
  inet_pton(AF_INET6, "ff02::1", &m); inet_pton(AF_INET6, "::ffff:1.2.3.4", &v); inet_pton(AF_INET6, "fe80::5", &k); inet_pton(AF_INET6, "::1.2.3.4", &c);
  const struct in6_addr *p[] = { &a, &l, &m, &v, &k, &c };
  for (int i = 0; i < 6; i++)
    printf("%d%d%d%d%d%d%d%d%d%d%d %x\n", !!IN6_IS_ADDR_UNSPECIFIED(p[i]), !!IN6_IS_ADDR_LOOPBACK(p[i]), !!IN6_IS_ADDR_MULTICAST(p[i]),
           !!IN6_IS_ADDR_V4MAPPED(p[i]), !!IN6_IS_ADDR_LINKLOCAL(p[i]), !!IN6_IS_ADDR_SITELOCAL(p[i]), !!IN6_IS_ADDR_V4COMPAT(p[i]),
           !!IN6_IS_ADDR_MC_LINKLOCAL(p[i]), !!IN6_IS_ADDR_MC_GLOBAL(p[i]), !!IN6_IS_ADDR_MC_NODELOCAL(p[i]), !!IN6_ARE_ADDR_EQUAL(p[i], &v), ntohl(p[i]->s6_addr32[3]));
}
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
  addresses(); pass();
  char name[40]; snprintf(name, sizeof name, "/tmp/nod%d", (int)getpid()); struct stat t;
  int a = mknod(name, S_IFIFO | 0600, 0), b = mknod(name, S_IFREG | 0600, 0), e = errno; stat(name, &t); unlink(name);
  printf("%d %d %d %d %d\n", a, b, e == EEXIST, S_ISFIFO(t.st_mode), IFNAMSIZ);
  int64_t n; printf("%d\n", sscanf("101", "%" SCNd64, &n));
}
