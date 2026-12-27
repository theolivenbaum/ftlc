#include <stdio.h>
// Structures of one or two scalars, between functions in assembly and calls of them, also through pointers and on the stack.
struct D { double d; }; struct F { float f; }; struct H { short s; }; struct Q { char c; }; struct M { float f; int n; }; struct I { int a, b; }; struct U { double d; long l; }; struct W { struct D in[2]; };
struct D dd(struct D); struct F ff(struct F); struct H hh(struct H); struct Q qq(struct Q); struct M mm(struct M); struct I ii(struct I); struct U uu(struct U); struct W ww(struct W);
long many(long, long, long, long, long, struct U u, struct I i, struct I j); long some(int n, ...);
asm(".globl dd\ndd: addsd %xmm0,%xmm0\n ret\n .globl ff\nff: addss %xmm0,%xmm0\n ret\n .globl hh\nhh: lea 1(%rdi),%eax\n ret\n .globl qq\nqq: lea 1(%rdi),%eax\n ret\n"
    ".globl mm\nmm: movabs $0x100000000,%rax\n add %rdi,%rax\n ret\n .globl ii\nii: mov %rdi,%rax\n rol $32,%rax\n ret\n"
    ".globl uu\nuu: addsd %xmm0,%xmm0\n lea 1(%rdi),%rax\n ret\n .globl ww\nww: movaps %xmm0,%xmm2\n movaps %xmm1,%xmm0\n movaps %xmm2,%xmm1\n ret\n"
    ".globl many\nmany: cvttsd2si %xmm0,%rax\n imul $10,%r9,%r9\n add %r9,%rax\n movslq 8(%rsp),%rcx\n imul $100,%rcx,%rcx\n add %rcx,%rax\n movslq 20(%rsp),%rcx\n imul $1000,%rcx,%rcx\n add %rcx,%rax\n ret\n"
    ".globl some\nsome: mov %rsi,%rax\n add %rdx,%rax\n cvttsd2si %xmm0,%rcx\n add %rcx,%rax\n ret\n");
int main(void) {
  struct D (*volatile fd)(struct D) = dd; struct I (*volatile fi)(struct I) = ii; struct U (*volatile fu)(struct U) = uu;
  struct M m = mm((struct M){1.5f, 7}); struct I i = ii((struct I){1, 2}), j = fi(i); struct U u = uu((struct U){2.5, 9}); struct W w = ww((struct W){{{1}, {2}}});
  printf("%g %g %d %d %g %d\n", dd((struct D){1.25}).d, ff((struct F){0.75f}).f, hh((struct H){-5}).s, qq((struct Q){'a'}).c, m.f, m.n);
  printf("%d %d %d %d %g %ld %g %g %g\n", i.a, i.b, j.a, j.b, u.d, u.l, w.in[0].d, w.in[1].d, fd((struct D){4}).d);
  u = fu(u); printf("%g %ld %ld %ld\n", u.d, u.l, many(1, 2, 3, 4, 5, u, i, (struct I){5, 6}), some(1, i, 30L, (struct D){12}));
}
