#include <stdio.h>
#include <string.h>
struct option;
struct option *next(struct option *);
typedef struct stat stat_t;
struct tm { int a, b; };
struct flock *lock(struct flock *);
struct option { int value; struct option *link; };
static struct option two = { 2, 0 }, one = { 1, &two };
struct option *next(struct option *o) { return o->link; }
struct stat { char name[8]; };
struct __attribute__((aligned(16))) flock { int held; };
struct flock *lock(struct flock *l) { l->held++; return l; }
static int inner(void) { struct timeval { char c; } v = { 3 }; struct tm; struct tm { char d[5]; }; return v.c + sizeof(struct timeval) + sizeof(struct tm); }
int main(void) {
  stat_t s; strcpy(s.name, "abc");
  struct tm t = { 4, 5 }; struct flock l = { 0 };
  printf("%d %s %d %zu %zu %d %d\n", next(&one)->value, s.name, t.a + t.b, sizeof(struct tm), sizeof(struct flock), lock(&l)->held, inner());
}
