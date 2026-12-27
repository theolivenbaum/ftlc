#include <stdio.h>
#include <string.h>
#include <stdarg.h>
typedef int v4si __attribute__((vector_size(16)));
typedef float v4sf __attribute__((vector_size(16)));
typedef double v2df __attribute__((vector_size(16)));
typedef unsigned char v16qi __attribute__((vector_size(16)));
typedef short v4hi __attribute__((vector_size(8)));
typedef long v4di __attribute__((vector_size(32)));
typedef unsigned v2si __attribute__((__vector_size__(8)));
#define P4(...) do { __typeof__(__VA_ARGS__) t_ = (__VA_ARGS__); printf("%s: %d %d %d %d\n", #__VA_ARGS__, (int)t_[0], (int)t_[1], (int)t_[2], (int)t_[3]); } while (0)
v4si g = {1, 2, 3, 4}, g2 = {7}, garr[2] = {{1, 2}, {3, 4, 5, 6}};
static const v4sf gf = {1.5f, 2.5f, -3.5f, 4.5f};
struct S { char c; v4si v; v2si w; } gs = {1, {5, 6, 7, 8}, {9, 10}};
v4si add(v4si a, v4si b) { return a + b; }
v4di mix(v4di a, int k, v4hi b, struct S s) { return a * k + b[1] + s.v[2]; }
int sum(int n, ...) { va_list ap; va_start(ap, n); int r = 0; while (n--) { v4si v = va_arg(ap, v4si); r = r * 3 + v[0] + v[3]; v2si w = va_arg(ap, v2si); r += w[1]; } va_end(ap); return r; }
int main(void) {
  v4si a = {1, -2, 3, 1 << 30}, b = {5, 6, 7, 8}; volatile int two = 2;
  P4(a + b); P4(a - b); P4(a * b); P4(b / a); P4(b % (v4si){2, 3, 4, 5}); P4(-a); P4(~a); P4(a << 1); P4(a >> two); P4(b << (a & 7)); P4(a & b); P4(a | 1); P4(3 ^ b);
  P4(a < b); P4(a == b); P4(a >= 3); 
  v4sf f = {1.5f, 2, -3, 4}; P4(f * 2); P4(f / gf); P4(f < gf); P4(__builtin_convertvector(f * 1.4f, v4si)); P4(__builtin_convertvector(b, v4sf) / 2);
  P4((v4si)f); a[two] = 77; P4(a); a[1] += 1; a[0] += 5; P4(a); a += b; P4(a); a *= 2; P4(a); a <<= 1; P4(a);
  P4(__builtin_shufflevector(a, b, 0, 5, 2, 7)); P4(__builtin_shufflevector(a, a, 3, 2, 1, 0));
  P4(add(a, g)); P4(g2); P4(garr[1]); P4(gs.v); printf("%u %zu %zu\n", gs.w[1], sizeof(struct S), _Alignof(struct S));
  v4di d = mix((v4di){1, 2, 3, 4}, 10, (v4hi){100, 200}, gs); P4(d); printf("%d\n", sum(2, a, gs.w, b, gs.w));
  v16qi q = {0}; for (int i = 0; i < 16; i++) q[i] = i * 17; q += 100; q = q > 100; int s = 0; for (int i = 0; i < 16; i++) s += q[i]; printf("%d\n", s);
  v4si *p = garr; p++; (*p)[2] = 5; P4(*p); memcpy(&a, p, 16); P4(a); int arr[8] = {0}; *(v4si *)(arr + 4) = b; printf("%d\n", arr[6]);
  union { v4si v; int i[4]; } u = {.v = b}; printf("%d\n", u.i[3]); v2df dd = {1.25, -2.5}; dd = dd * dd - 1; printf("%g %g\n", dd[0], dd[1]); long l = (long)(v2si){1, 2}; printf("%lx\n", l); v2si w = (v2si)0x500000004L; printf("%u %u\n", w[0], w[1]);
  v2df c = {1, 2}; v4di cc; (void)cc; __typeof__(c > 1.5) m = c > 1.5; printf("%ld %ld\n", (long)m[0], (long)m[1]); v4si zz = {}; P4(zz); 
}
