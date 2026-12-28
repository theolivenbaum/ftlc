// Arrays that remember their length, sized, destroying and aligned delete, and a constructor that throws in new[].
#include <cstdio>
#include <cstdlib>
#include <cstdint>
#include <new>
static int live;
struct D { int v = 7; D() { if (++live == 4) { live--; throw live; } } ~D() { live--; } };
struct S { double d[2]; static void* operator new(size_t n) { printf("new %zu ", n); return malloc(n); }
  static void operator delete(void* p, size_t n) { printf("delete %zu ", n); free(p); } virtual ~S() {} };
struct S2 : S { double more[3]; };
struct K { int v; ~K() { printf("~K "); }
  static void operator delete(K* k, std::destroying_delete_t) { printf("destroying %d ", k->v); k->~K(); ::operator delete(k); } };
struct alignas(64) Al { char c[64]; ~Al() { live += 10; } };
int main() {
  D* d = new D[3]; printf("%d ", live); delete[] d; printf("%d\n", live);
  try { d = new D[6]; } catch (int n) { printf("threw at %d, live %d\n", n, live); }
  S* s = new S2; delete s; puts("");
  delete new K{9}; puts("");
  Al* a = new Al[2]; printf("%d ", int((uintptr_t)a % 64)); delete[] a; printf("%d\n", live);
  int* p = new (std::nothrow) int[4]{1, 2}; printf("%d %d\n", p[1], p[3]); delete[] p;
}
