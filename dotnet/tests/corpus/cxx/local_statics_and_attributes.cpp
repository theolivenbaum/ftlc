// Attributes on functions, the order of start and exit, alignment of typedefs.
#include <cstdio>
struct Loud { const char* n; Loud(const char* n) : n(n) { printf("+%s\n", n); } ~Loud() { printf("-%s\n", n); } };
__attribute__((constructor(200))) void c1() { puts("c1"); }
void c2() __attribute__((constructor(150)));
void c2() { puts("c2"); }
static Loud s("static");
__attribute__((destructor(200))) void d1() { puts("d1"); }
extern "C" int real(int x) { return x + 1; }
extern "C" int also(int x) __attribute__((alias("real")));
__attribute__((weak)) int w() { return 1; }
extern "C" { extern int maybe(void) __attribute__((weak)); }
template <class T> int al() { using W __attribute((aligned(__alignof(T)))) = unsigned char[sizeof(T)]; return __alignof(W); }
typedef unsigned char Z[4] __attribute((aligned(16)));
struct Base { virtual ~Base() {} };
int main() {
  puts("main");
  printf("%d %d %d\n", also(3), w(), maybe ? 1 : 0);
  Z z;
  printf("%d %d %d %d\n", al<int>(), al<double>(), (int)__alignof(Z), (int)((unsigned long)&z % 16));
  printf("%d %d\n", __has_virtual_destructor(Base), __has_virtual_destructor(Base[]));
}
