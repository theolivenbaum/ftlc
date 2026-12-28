#include <cstdio>
namespace n { inline namespace v1 { int f() { return 1; } } namespace { int hid = 7; } int g() { return hid; } }
using namespace n;
namespace m = n::v1;
int over(int) { return 1; } int over(double) { return 2; } int over(const char*) { return 3; } int over(char) { return 4; } int over(unsigned long) { return 5; }
int def(int a, int b = 2, int c = sizeof(int)) { return a * 100 + b * 10 + c; }
void swp(int& a, int& b) { int t = a; a = b; b = t; }
const int& pick(const int& a, const int& b, bool w) { return w ? a : b; }
int&& mv(int& x) { return static_cast<int&&>(x); }
int rv(int&&) { return 1; } int rv(const int&) { return 2; } int rv(int&) { return 3; }
enum E { A, B = 5, C }; enum class S : unsigned char { X = 200, Y };
int e(E) { return 1; } int e(int) { return 2; } int e(S) { return 3; }
extern "C" { int cfun(int x) { return x * 3; } }
struct Pt { int x = 1, y = 2; };
int glob = over(2.0) + 40;
static int counter() { static int n = 10; return ++n; }
int main() {
  printf("%d %d %d\n", f(), g(), m::f());
  printf("%d %d %d %d %d %d\n", over(1), over(1.f), over("x"), over('c'), over(1ul), over((short)1));
  printf("%d %d %d\n", def(1), def(1, 3), def(1, 2, 3));
  int a = 3, b = 4; swp(a, b); printf("%d %d\n", a, b);
  printf("%d %d\n", pick(a, b, true), pick(1, 2, false));
  printf("%d %d %d %d\n", rv(a), rv(5), rv(mv(a)), rv(const_cast<const int&>(a)));
  printf("%d %d %d %d\n", e(A), e(3), e(S::Y), (int)S::Y);
  printf("%d\n", cfun(4));
  Pt p; Pt q{5}; Pt r = {.x = 7, .y = 8}; printf("%d %d %d %d %d %d\n", p.x, p.y, q.x, q.y, r.x, r.y);
  printf("%d\n", glob); counter(); printf("%d\n", counter());
  int arr[] = {1, 2, 3}; int s = 0; for (int v : arr) s += v; for (int& v : arr) v *= 2; for (auto v : arr) s += v; printf("%d\n", s);
  auto x = 3.5; decltype(x) y = x * 2; decltype((a)) ar = a; ar = 99; printf("%g %d\n", y, a);
  (a = 5) = 6; ++(++a); printf("%d\n", a); (a > 3 ? a : b) = 1; printf("%d %d\n", a, b);
  bool t = true; t = t && a; printf("%d\n", t); long long big = 1'000'000'000'000; printf("%lld %d\n", big, 0b1011);
  if (int k = a + 1; k > 1) printf("k %d\n", k); switch (int z = 3) { case 3: printf("three\n"); [[fallthrough]]; case 4: printf("four %d\n", z); }
  const char* raw = R"(a\n"b")"; printf("%s\n", raw); printf("%zu %zu\n", sizeof(S), sizeof(L'a'));
  int* np = nullptr; printf("%d\n", np == nullptr); int (*fp)(int) = over; printf("%d\n", fp(1)); int (&fr)(int) = over; printf("%d\n", fr(1));
  do { a--; if (a < -2) break; } while (true); printf("%d\n", a); goto end; end: printf("end\n");
  printf("%d\n", b);
}
