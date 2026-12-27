#include <stdio.h>
#include <stdarg.h>
// Functions written in assembly find structures, wide numbers and variable arguments where the psABI has them.
struct S { long a, b; }; struct F { double x; int n; }; struct B { long a[3]; }; struct C { char c[11]; }; struct T { float x, y, z; }; struct L { long double v; };
struct P { unsigned a : 5, b : 20; float f; };
typedef int v4 __attribute__((vector_size(16)));
struct S mk(long x); struct B mb(long x);
struct C mc(void); struct T mt(float); struct L ml(double); long double _Complex mz(int); __int128 mi(long); v4 mv(v4 a, v4 b); double _Complex md(double _Complex);
long sum(int n, struct S s, struct B b, struct F f, struct C c);
long full(long a, long b, long c, long d, long e, struct S s, long g, long double l, int h);
int bits(struct P p);
long va(int n, ...); double vd(const char *s, ...);
asm(".globl mk\nmk: lea 1(%rdi),%rax\n lea 2(%rdi),%rdx\n ret\n"
    ".globl mb\nmb: mov %rdi,%rax\n mov %rsi,(%rax)\n movq $7,8(%rax)\n movq $8,16(%rax)\n ret\n"
    ".globl mc\nmc: movabs $0x6867666564636261,%rax\n mov $0x6b6a69,%edx\n ret\n"
    ".globl mt\nmt: movaps %xmm0,%xmm1\n addss %xmm0,%xmm1\n unpcklps %xmm1,%xmm0\n ret\n"
    ".globl ml\nml: movsd %xmm0,-8(%rsp)\n fldl -8(%rsp)\n ret\n"
    ".globl mz\nmz: mov %edi,-4(%rsp)\n fld1\n fildl -4(%rsp)\n ret\n"
    ".globl mi\nmi: mov $5,%eax\n mov %rdi,%rdx\n ret\n"
    ".globl mv\nmv: paddd %xmm1,%xmm0\n ret\n"
    ".globl md\nmd: addsd %xmm0,%xmm1\n ret\n"
    ".globl sum\nsum: movslq %edi,%rax\n add %rsi,%rax\n add %rdx,%rax\n add 8(%rsp),%rax\n add 24(%rsp),%rax\n cvttsd2si %xmm0,%rdi\n add %rdi,%rax\n movslq %ecx,%rcx\n add %rcx,%rax\n movzbl %r8b,%r8d\n add %r8,%rax\n shr $16,%r9\n movzbl %r9b,%r9d\n add %r9,%rax\n ret\n"
    ".globl full\nfull: lea (%rdi,%rsi),%rax\n add %rdx,%rax\n add %rcx,%rax\n add %r8,%rax\n imul $10,8(%rsp),%rcx\n add %rcx,%rax\n imul $100,16(%rsp),%rcx\n add %rcx,%rax\n imul $1000,%r9,%rcx\n add %rcx,%rax\n fldt 24(%rsp)\n fistpq -8(%rsp)\n imul $10000,-8(%rsp),%rcx\n add %rcx,%rax\n movslq 40(%rsp),%rcx\n imul $100000,%rcx,%rcx\n add %rcx,%rax\n ret\n"
    ".globl bits\nbits: mov %edi,%eax\n and $31,%eax\n shr $5,%edi\n and $0xfffff,%edi\n imul $100,%edi,%edi\n add %edi,%eax\n shr $32,%rdi\n ret\n"
    ".globl va\nva: mov %rsi,%rax\n add %rdx,%rax\n add %rcx,%rax\n add %r8,%rax\n add %r9,%rax\n add 8(%rsp),%rax\n add 16(%rsp),%rax\n ret\n"
    ".globl vd\nvd: movzbl %al,%eax\n imul $100,%eax,%eax\n cvtsi2sd %eax,%xmm3\n addsd %xmm1,%xmm0\n addsd %xmm3,%xmm0\n ret\n");
__attribute__((naked)) struct F mf(int n) { asm("cvtsi2sd %edi,%xmm0\n mov %edi,%eax\n ret"); }
__attribute__((noinline)) static struct S through(struct S (*f)(long), long x) { return f(x); }
int main(void) {
  struct S s = mk(5); struct B b = mb(9); struct F f = mf(3); struct T t = mt(1.5f); long double _Complex z = mz(4); __int128 i = mi(6);
  struct { struct C c; char after[5]; } c = { .after = "same" }; c.c = mc();
  v4 v = mv((v4){1, 2, 3, 4}, (v4){10, 20, 30, 40}); double _Complex d = md(2 + 3i);
  printf("%ld %ld  %ld %ld %ld  %g %d  %g %g\n", s.a, s.b, b.a[0], b.a[1], b.a[2], f.x, f.n, t.x, t.y);
  printf("%.11s %s %Lg %Lg %Lg\n", c.c.c, c.after, ml(2.5).v, __real__ z, __imag__ z);
  printf("%ld %ld %d %d %d %d %g %g\n", (long)(i >> 64), (long)i, v[0], v[1], v[2], v[3], __real__ d, __imag__ d);
  printf("%ld\n", sum(10, s, b, f, c.c));
  printf("%ld\n", full(1, 2, 3, 4, 5, s, 8, 9, -1));
  printf("%d\n", bits((struct P){ 17, 1000, 2 }));
  printf("%ld %g %g %g\n", va(1, 20L, 30L, 40L, 50L, 60L, 70L, 80L), vd("", 2.5, 3.5f), vd("", 1, 2.5, 2, 0.5, 1.0), vd("", 1., 2., s, 3.));
  s = through(mk, 7); printf("%ld %ld\n", s.a, s.b);
}
