cat > s.h <<'E'
struct point { int x, y; };
typedef struct point P;
enum color { RED, GREEN };
P make(int x, int y);
extern P origin;
static inline int sum(P p) { return p.x + p.y; }
inline int twice(int a) { return 2 * a; }
E
cat > a.c <<'E'
#include <stdio.h>
#include "s.h"
static int hidden = 1;
int main(void) { P p = make(3, 4); printf("%d %d %d %d\n", sum(p), origin.x, hidden, twice(p.y)); return RED; }
E
cat > b.c <<'E'
#include "s.h"
static int hidden = 2;
extern int twice(int a);
P origin = { 7, 8 };
P make(int x, int y) { return (P){ x * hidden, y }; }
E
try a.c b.c -o p
launch ./p
try -c a.c b.c
try a.o b.o -o p
launch ./p
try a.c -o p
try a.c b.c b.o -o p
try b.c -o p
cat > c1.c <<'E'
int x;
int y[2];
extern inline int f(void) { return 1; }
inline int h(void) { return 5; }
int g(void);
int main(void) { return x + f() + g() + h(); }
E
cat > c2.c <<'E'
int x = 3;
int y[4];
int f(void) { return 10; }
int g(void) { return 100; }
E
for o in "" -fcommon -fgnu89-inline "-fcommon -fgnu89-inline"; do rm -f p; try $o c1.c c2.c -o p; [ -f p ] && launch ./p; done
