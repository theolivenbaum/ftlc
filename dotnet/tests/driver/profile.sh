# -fprofile-generate, -fprofile-use, --pgo-train.
cat > p.c <<'C'
#include <stdio.h>
#include <stdlib.h>
#include <pthread.h>
static int f(int x) { return x % 3 == 0 ? x * 2 : x + 1; }
static void *work(void *p) { long s = 0; for (int i = 0; i < 1000; i++) s += f(i + *(int *)p); return (void *)s; }
int main(int argc, char **argv) {
  long s = 0; int k = 5; void *r; pthread_t t;
  pthread_create(&t, 0, work, &k);
  for (int i = 0; i < 100000; i++) s += f(i);
  pthread_join(t, &r);
  if (argc > 5) printf("never %d\n", argc);
  printf("%ld %ld %s\n", s, (long)r, argc > 1 ? argv[1] : "");
  if (argc > 2) _Exit(9);
  exit(3);
}
C
cat > one.c <<'C'
int puts(const char *);
int main(void) { return puts("one") < 0; }
C
export FTLC_PGO_DEBUG=1
try -fprofile-generate p.c -o p
launch ./p
head -n 1 p.ftlprof | cut -d' ' -f1,3-
try -fprofile-use p.c -o p
launch ./p used
try -fprofile-use=p.ftlprof -DX p.c -o p
try -fprofile-use=p.ftlprof one.c -o one
try -fprofile-use=none one.c -o one
try -w -fprofile-use=none one.c -o one
launch ./one
try -fprofile-generate=sub/x one.c -o one
launch ./one
FTLC_PROFILE=other; export FTLC_PROFILE; launch ./one
unset FTLC_PROFILE; ls
try --pgo-train='{exe} "a b"' p.c -o "it's" 2>&1 | sed 's|profile .*exe|profile EXE|'
launch "./it's" x
try --pgo-train '{exe} 1 2' p.c -o p
try --pgo-train=false p.c -o p
launch ./p
try --pgo-train='{exe}' --time=json one.c -o one 2>&1 | sed 's/[0-9.]\{3,\}/N/g' | grep '^{"pgo'
try --pgo-train='{exe}' bad.c -o one
try --pgo-train='{exe}' -c one.c
