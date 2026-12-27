#include <stdio.h>
#define h(s) #s
#define str(s) h(s)
#define both(x) printf("%d ", x), show(str(x))
static void show(const char *s) { for (; *s; s++) printf((*s & 128) ? "<%02x>" : "%c", *s & 255); printf("\n"); }
int main(void) {
  int \u00c1 = 1, b\u00e9x = 2, \U000000C1y = 3;
  show(str(str(\u00c1)));
  show(str(str(\u00C1)));
  show(h(\U000000c1 + Á));
  show(str(\u00c1 + Á));
  both(b\u00e9x);
  both(béx);
}
