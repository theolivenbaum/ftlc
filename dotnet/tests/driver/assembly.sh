# Assembly source files: .s, .S through the preprocessor, as objects, with -x, and what is wrong with them.
cat > add.s <<'E'
	.text
	.globl	add, count
	.type	add, @function
add:	# a comment with "quotes" and $
	leaq	(%rdi,%rsi), %rax
	incl	count(%rip)
	jmp	.Lend
	hlt
.Lend:	ret
	.size	add, .-add
	.data
	.align 4
count:	.long	40
	.section .rodata
	.globl text
text:	.asciz "a \"text\"\t\\ # no comment"
E
cat > mul.h <<'E'
#pragma once
# a comment, not a directive
#define SCALE $3
#ifdef __ASSEMBLER__
#define FUNCTION(n) .globl n; n:
#endif
E
cat > mul.S <<'E'
#include "mul.h"
// C's comments
.macro twice r
	addq \r, \r
.endm
FUNCTION(mul)
	movq %rdi, %rax	/* and
	these */
	imulq SCALE, %rax
#if BIG == 2
	twice %rax
#endif
	call half
	ret
	.ident "it's // fine"
E
cat > main.c <<'E'
#include <stdio.h>
long add(long, long), mul(long);
extern int count;
extern const char text[];
long half(long);
__asm__(".globl half\nhalf: shrq $1, %rax\n ret");
int main(void) { long a = add(2, 3), m = mul(7); printf("%ld %ld %d %s\n", a, m, count, text); }
E
try main.c add.s mul.S -o p && launch ./p
try -DBIG=2 main.c add.s mul.S -O0 -o p && launch ./p
try -c add.s -o add.o; try -DBIG=2 -c mul.S; try main.c add.o mul.o -o p && launch ./p
cp add.s add.txt; try main.c mul.o -x assembler add.txt -o p && launch ./p
try -E -P -DBIG=2 mul.S | grep -v '^ *$'
printf '\t.globl f\nf:\n\tmovq %%rax\n\tret\n' > bad.s; try -c bad.s
printf '#include "none.h"\n\tret\n' > bad.S; try -c bad.S; try main.c bad.S -o p
try --target=a64-linux -c add.s
