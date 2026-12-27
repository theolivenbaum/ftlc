// Calls whose result is returned at once: with locals that the callee sees or not, arguments on the stack, through pointers,
// results of other types, saved registers, big and aligned frames, alloca, setjmp.
#include <alloca.h>
#include <setjmp.h>
#include <stdarg.h>
#include <stdio.h>
#include <string.h>
#define N __attribute__((noinline))
typedef struct { long a, b, c; } Big; typedef struct { double x, y; } Two;
static int hits;
N long add3(long a, long b, long c) { hits++; return a * 100 + b * 10 + c; }
N long many(long a, long b, long c, long d, long e, long f, long g, long h) { hits++; return a + 2 * b + 3 * c + 4 * d + 5 * e + 6 * f + 7 * g + 8 * h; }
N long sees(long *p, int n) { long s = 0; volatile signed char fill[200]; for (int i = 0; i < 200; i++) fill[i] = (signed char)0xEE; for (int i = 0; i < n; i++) s = s * 7 + p[i]; return s + fill[3]; }
N double half(double x) { return x / 2; }
N float third(float x) { return x / 3; }
N unsigned char low(int x) { return (unsigned char)x; }
N Big big(long x) { return (Big){ x, x * 2, x * 3 }; }
N Two two(double x) { return (Two){ x, -x }; }
N long takes(Big b, long k) { return b.a * k + b.b - b.c; }
N long t_swap(long a, long b, long c) { return add3(c, a, b); }
N long t_saved(long a, long b) { long x = add3(a, b, 1), y = add3(b, a, x & 7), z = add3(x, y, a); return add3(z + x, y - x, z ^ b); }
N long t_local(int n) { long v[4] = { n, n + 1, n + 2, n + 3 }; return sees(v, 4); }
N long t_hidden(int n) { long v[20]; for (int i = 0; i < 20; i++) v[i] = i * n; long s = 0; for (int i = 0; i < 20; i += n) s += v[(i * 7) % 20]; return add3(s, v[n], v[19 - n]); }
N long t_through(int n) { long v[4] = { 5, 6, 7, n }, *p = n > 2 ? v + 1 : v; long k = (long)(p + 1) & 0; return sees(p + k, 2); }
static long *leak; N long reads(void) { return leak[1]; } N long t_leak(int n) { long v[2] = { n, n * 3 }; leak = v; return reads(); }
N long t_stack(long a) { return many(a, a + 1, a + 2, a + 3, a + 4, a + 5, a + 6, a + 7); }
N long t_from_stack(long a, long b, long c, long d, long e, long f, long g, long h) { return add3(h, g, a + b + c + d + e + f); }
N long t_ptr(long (*f)(long, long, long), long a) { long x = add3(1, a, 3); return f(x, a, x - a); }
N double t_double(double x, int k) { if (k) return half(x + k); return half(half(x)); }
N double t_widen(float x) { return third(x); }
N int t_byte(int x) { return low(x * 3); }
N signed char t_sbyte(int x) { return (signed char)low(x); }
N Big t_big(long x) { return big(x + 1); }
N Two t_two(double x) { return two(x * 3); }
N long t_struct(long x) { Big b = { x, x + 1, x + 2 }; return takes(b, 3); }
N void nothing(int x) { hits += x; }
N void t_void(int x) { if (x > 3) { nothing(x); return; } nothing(-x); }
N int t_ignored(int x) { add3(x, x, x); return x; }
N long t_alloca(int n) { long *p = alloca(sizeof(long) * (size_t)n); for (int i = 0; i < n; i++) p[i] = i + n; return sees(p, n); }
N long t_vla(int n) { long v[n]; memset(v, 1, sizeof v); v[n / 2] = n; return sees(v, n); }
N long t_aligned(long a) { _Alignas(64) long v[8]; for (int i = 0; i < 8; i++) v[i] = a * i; long s = v[a & 7] + v[(a + 3) & 7]; return add3(s, a, 1); }
N int va(int n, va_list ap) { int s = 0; while (n--) s = s * 3 + va_arg(ap, int); return s; }
N int t_va(int n, ...) { va_list ap; va_start(ap, n); int r = va(n, ap); va_end(ap); return r; }
int odd(unsigned n); N int even(unsigned n) { return n == 0 ? 1 : odd(n - 1); } N int odd(unsigned n) { return n == 0 ? 0 : even(n - 1); }
static jmp_buf env; N int jumps(int x) { if (x == 1) longjmp(env, 5); return x; }
N int t_setjmp(int x) { int r = setjmp(env); if (r) return low(r + 300); return jumps(x); }
N long t_loop(long n) { long s = 0; for (long i = 0; i < n; i++) { if (i * i > 50) return add3(s, i, n); s += add3(i, s & 3, 0); } return t_swap(s, n, 0); }
int main(void) {
    printf("%ld %ld %ld %ld %ld\n", t_swap(1, 2, 3), t_saved(4, 5), t_local(3), t_hidden(3), t_hidden(7));
    printf("%ld %ld %ld %ld %ld %ld\n", t_through(1), t_through(4), t_leak(7), t_stack(3), t_from_stack(1, 2, 3, 4, 5, 6, 7, 8), t_ptr(add3, 9));
    printf("%g %g %g %d %d\n", t_double(9, 0), t_double(9, 1), t_widen(10), t_byte(100), t_sbyte(200));
    Big b = t_big(10); Two t = t_two(1.5); t_void(5); t_void(2); hits = t_ignored(6) + hits;
    printf("%ld %ld %ld %g %g %ld %d\n", b.a, b.b, b.c, t.x, t.y, t_struct(20), hits);
    printf("%ld %ld %ld %d %d %d\n", t_alloca(5), t_vla(6), t_aligned(5), t_va(3, 4, 5, 6), even(50001), odd(777));
    printf("%d %d %ld %ld\n", t_setjmp(1), t_setjmp(2), t_loop(4), t_loop(40));
}
