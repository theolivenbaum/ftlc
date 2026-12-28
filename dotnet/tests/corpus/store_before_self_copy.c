// A store into a struct that is then copied from a pointer to the same struct: the store is not dead.
#include <stdio.h>
struct N { int v; struct N *next; unsigned x; struct N *other; };
static struct N nn[4];
__attribute__((noinline)) static void f(struct N *q, struct N *r) { q->x = 5; *q = *r; }
__attribute__((noinline)) static void g(struct N *q) { struct N l = *q; q->x = 6; *q = *l.next; }
__attribute__((noinline)) static void z(struct N *q, struct N *r) { q->x = 0; q->v = 0; *q = *r; }
int main(void) {
    for (int i = 0; i < 4; i++) nn[i] = (struct N){ i, &nn[i], 90 + i, 0 };
    f(&nn[0], &nn[0]); printf("%d %u\n", nn[0].v, nn[0].x);
    g(&nn[1]); printf("%d %u\n", nn[1].v, nn[1].x);
    z(&nn[2], &nn[2]); printf("%d %u\n", nn[2].v, nn[2].x);
    f(&nn[3], &nn[0]); printf("%d %u\n", nn[3].v, nn[3].x);
}
