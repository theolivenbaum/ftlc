// c23
#include <stddef.h>
#include <stdio.h>
#define T(e) _Generic((e), nullptr_t:"np", int*:"int*", const int*:"cint*", void*:"void*", default:"other")
inline int twice(float a) { return a*2; }
int old(float a, char b, short c) {return a*10+b+c; }
int lab(int x){ static const int d[]={&&a-&&a,&&b-&&a,&&c-&&a}; goto *(&&a+d[x]); a: return 1; b: return 2; c: return 3; }
struct s {int a,b;};
int main(void){
  int y=7; int *p=&y; void *v=p; 
  puts(T(nullptr)); puts(T(1?p:nullptr)); puts(T(1?nullptr:p)); puts(T(1?(void*)0:p)); puts(T(1?v:p)); puts(T((void*)0));
  auto n = nullptr; puts(T(n)); p = n; printf("%d %d\n", p==nullptr, n==0);
  struct s q = {b: 3, a: 4}; printf("%d %d\n", q.a,q.b);
  printf("%d\n", old(1.5f,2,3));
  printf("%d%d%d\n", lab(0),lab(1),lab(2));

  { __label__ L; goto L; printf("y"); L: puts("z"); }
  static _Complex double z = (1.0+2.0i)/(__builtin_nan("")+1.0i); printf("%d\n", __real__ z != __real__ z);
  puts("\x{41}\o{102}"); printf("%x\n", (unsigned char)"\u{e9}"[1]); int caf\u00e9 = 3; printf("%d\n", café);
  <% int a<:3:> = <%1,2,3%>; printf("%d\n", a[2]); %>
  printf("%d %d %d\n", (char)'\377' == '\377', 'ab', '\377a');
}
