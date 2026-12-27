// c23
#include <stdio.h>
#define s(x) #x
#define v(x) puts(s(x))
#define E /* */
#define F() /* */
#define ARG(x) x
#define G(x) ARG(F() E)x
#define opt(x,...) #__VA_OPT__(x __VA_ARGS__ end)
int main(void)
{
  v(|E|); v(ARG()|E|);
  puts(opt(a)); puts(opt(a,b , c)); puts(opt("x\n", 'y'));
  return 0;
}
