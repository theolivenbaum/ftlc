#include <stdio.h>
extern int addtwo(int, int); extern int tab[4]; extern const char msg[]; extern long counter; extern int callback(int (*)(int), int);
extern double half(double); extern void *codeptr; extern int common_v; extern long twice_table(int);
asm(".text\n.globl addtwo\n.type addtwo,@function\naddtwo:\n\tleal (%rdi,%rsi), %eax\n\tret\n.size addtwo, .-addtwo\n");
asm(".data\n.globl tab\n.align 4\ntab: .long 1, 2, 3+4, len\n .globl msg\nmsg: .string \"hi\\tthere\"\n.set len, .-msg\n .balign 8\n.globl counter\ncounter: .quad 5\n.globl codeptr\ncodeptr: .quad addtwo\n.text");
asm(".globl callback\ncallback: pushq %rbx\n movq %rdi, %rax\n movl %esi, %edi\n call *%rax\n movl %eax, %ebx\n incq counter(%rip)\n call bump\n leal (%rbx,%rax), %eax\n popq %rbx\n ret");
asm(".globl half\nhalf: mulsd .Lh(%rip), %xmm0\n ret\n.section .rodata\n.align 8\n.Lh: .double 0.5\n.previous\n .comm common_v, 4, 4");
asm(".globl twice_table\ntwice_table: movslq %edi,%rdi\n lea .Lt(%rip), %rax\n movslq (%rax,%rdi,4), %rax\n ret\n.data\n.Lt: .long 10,20,30\n.text");
int bump(void) { static int n; return ++n; }
static int sq(int x) { return x * x; }
int weakf(void) __attribute__((weak)); int weakf(void) { return 1; }
int main(void) {
  printf("%d\n", addtwo(3, 4)); printf("%d %d %d %d\n", tab[0], tab[1], tab[2], tab[3]); puts(msg);
  printf("%d", callback(sq, 5)); printf(" %d", callback(sq, 6)); printf(" %ld\n", counter);
  printf("%g %d %ld\n", half(3), ((int (*)(int, int))codeptr)(8, 9), twice_table(2)); common_v = 3; printf("%d %d\n", common_v, weakf());
}
