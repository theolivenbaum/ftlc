#include <stdio.h>
#include <string.h>
#include <stdint.h>
static inline uint64_t mulhi(uint64_t a, uint64_t b, uint64_t *lo) {
  uint64_t hi; asm("mulq %3" : "=a"(*lo), "=d"(hi) : "0"(a), "r"(b) : "cc"); return hi;
}
static int bsr(unsigned x) { int r; __asm__ __volatile__("bsrl %1, %0" : "=r"(r) : "rm"(x)); return r; }
static int xadd(int *p, int v) { asm volatile("lock; xaddl %0, %1" : "+r"(v), "+m"(*p) :: "memory"); return v; }
static int carry(unsigned a, unsigned b) { unsigned char c; asm("addl %2, %1" : "=@ccc"(c), "+r"(a) : "r"(b)); return c; }
static double sq(double x) { double r; asm("sqrtsd %1, %0" : "=x"(r) : "x"(x)); return r; }
static float addf(float a, float b) { asm("addss %1, %0" : "+x"(a) : "x"(b)); return a; }
static int gt(int x) {
  asm goto("testl %0, %0\n\tjz %l[zero]\n\tjs %l2" :: "r"(x) : "cc" : zero, neg);
  return 1;
zero: return 0;
neg: return -1;
}
static int gto(int x) { int y = 0; asm goto("leal 5(%1), %0\n jmp %l[out]" : "=r"(y) : "r"(x) :: out); return -1; out: return y; }
static long named(long a, long b) { long r; asm("leaq (%[a],%[b],4), %[r]" : [r] "=r"(r) : [a] "r"(a), [b] "r"(b)); return r; }
typedef int v4 __attribute__((vector_size(16)));
static v4 vadd(v4 a, v4 b) { v4 r; asm("vpaddd %2, %1, %0" : "=x"(r) : "x"(a), "x"(b)); return r; }
static void cpy(void *d, const void *s, size_t n) { asm volatile("rep movsb" : "+D"(d), "+S"(s), "+c"(n) :: "memory"); }
static int regvar(int a, int b) { register int x asm("r9") = a; register int y asm("r10") = b; asm("imull %%r10d, %%r9d" : "+r"(x) : "r"(y)); return x; }
static short bs(short x) { asm("xchgb %b0, %h0" : "+Q"(x)); return x; }
static long clob(long a) { long r; asm("movq %1, %%rbx\n movq %%rbx, %%r12\n shlq $%c2, %%r12\n movq %%r12, %0" : "=r"(r) : "r"(a), "i"(3) : "rbx", "r12"); return r; }
int glob = 77;
int fnx(int a) { return a * 3; }
static int symi(void) { int r; asm("movl glob(%%rip), %0\n addl %1, %0" : "=r"(r) : "m"(glob)); return r; }
static long isym(void) { long r; asm("leaq %c1(%%rip), %0" : "=r"(r) : "i"(&glob)); return *(int*)r; }
static int callc(int a) { int r; asm("call fnx" : "=a"(r), "+D"(a) :: "rcx", "rdx", "rsi", "r8", "r9", "r10", "r11", "cc", "memory"); return r; }
static long double fsinx(long double x) { long double r; asm("fsqrt" : "=t"(r) : "0"(x)); return r; }
static double fpr(double y, double x) { double r; asm("fpatan" : "=t"(r) : "0"(x), "u"(y) : "st(1)"); return r; }
struct s { int a : 5, b : 7; } st;
static void loop(int n, unsigned *out) { unsigned r = 0; asm("1: addl %1, %0\n dec %1\n jnz 1b" : "+r"(r), "+r"(n)); *out = r; }
static _Bool bt(long v, long n) { _Bool r; asm("btq %2, %1; setc %0" : "=qm"(r) : "r"(v), "r"(n)); return r; }
static int alt(int a) { asm("add{l $4, %0| %0, 4}" : "+r"(a)); return a; }
static int macro(int a) { asm(".macro addx n\n addl $\\n, %0\n.endm\n addx 5\n addx 7\n.purgem addx\n .rept 3\n incl %0\n .endr" : "+r"(a)); return a; }
static int impossible(int k) { if (__builtin_constant_p(k)) { int r; asm("movl %1, %0" : "=r"(r) : "i"(9)); return r; } return k; }
int main(void) {
  uint64_t lo, hi = mulhi(0xfedcba9876543210u, 0x123456789abcdefu, &lo); printf("%lx %lx\n", hi, lo);
  int m = 5, o = xadd(&m, 7); printf("%d %d %d\n", bsr(0x1234), o, m);
  printf("%d %d %g %g\n", carry(~0u, 1), carry(3, 4), sq(2), addf(1.5f, 2));
  printf("%d %d %d %d %ld\n", gt(0), gt(5), gt(-3), gto(4), named(3, 5));
  v4 v = vadd((v4){1,2,3,4}, (v4){10,20,30,40}); printf("%d %d %d %d\n", v[0], v[1], v[2], v[3]);
  char b[20]; cpy(b, "hello asm", 10); puts(b);
  printf("%d %x %ld %d %ld %d\n", regvar(6, 7), (unsigned short)bs(0x1234), clob(5), symi(), isym(), callc(14));
  printf("%.10Lf %.10f\n", fsinx(2), fpr(1, 2));
  int q = 9; asm("incl %0" : "=r"(q) : "0"(q)); st.b = 3; { int z; asm("movl $21, %0" : "=r"(z)); st.b = z; }
  unsigned u; loop(10, &u); printf("%d %d %u %d%d %d %d %d\n", q, st.b, u, bt(5, 2), bt(5, 1), alt(3), macro(1), impossible(3) > 0);
  int ar[4] = {1,2,3,4}, *p = ar; asm("movl %1, %0" : "=m"(*p++) : "r"(42)); printf("%d %d\n", ar[0], (int)(p - ar));
  asm volatile("" ::: "memory"); int w = 3; asm("" : "+r"(w)); asm("# comment %0" :: "r"(w)); asm("nop"); asm("pause");
  unsigned a = 0, bb, c, d; asm("cpuid" : "+a"(a), "=b"(bb), "=c"(c), "=d"(d)); printf("%d\n", a > 0);
  unsigned h, l; asm volatile("rdtsc" : "=a"(l), "=d"(h)); printf("%d %d\n", (h | l) != 0, w);
  return 0;
}
