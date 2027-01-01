// alloca without <alloca.h>, in a function, a member and a template.
#include <cstdio>
#include <stdlib.h>
#include <string.h>
template<class T> static int sum(int n) { T* p = static_cast<T*>(alloca(n * sizeof(T))); int s = 0; for (int i = 0; i < n; i++) p[i] = T(i); for (int i = 0; i < n; i++) s += p[i]; return s; }
struct A { int n; int f() const { char* p = (char*)alloca(n + 1); memset(p, 'x', n); p[n] = 0; return (int)strlen(p); } };
int main() { printf("%d %d %d\n", sum<short>(10), sum<double>(5), A{33}.f()); }
