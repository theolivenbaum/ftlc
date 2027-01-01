// Macros of <netinet/in.h> that programs of others needed: IN6ADDR_*, IN6_*.
#include <arpa/inet.h>
#include <netinet/in.h>
#include <stdio.h>
#if !defined(_STDIO_H) || !defined(IN6ADDR_ANY_INIT)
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
int main(void) { addresses(); }
