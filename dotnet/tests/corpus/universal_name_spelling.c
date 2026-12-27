#include <stdio.h>
#define h(s) #s
#define str(s) h(s)
#define both(x) printf("%s %d\n", str(x), x)
int main(void) {
  int \u00c1 = 1, b\u00e9x = 2, \U000000C1y = 3;
  puts(str(str(\u00c1)));
  puts(str(str(\u00C1)));
  puts(h(\U000000c1 + Á));
  puts(str(\u00c1 + Á));
  both(b\u00e9x);
  both(béx);
}
