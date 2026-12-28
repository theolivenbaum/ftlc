# -Winclude, --facts, and options that an object keeps for the link.
mkdir inc
printf '#pragma once\nint used(void);\n#define UM 3\n' > inc/used.h
printf '#ifndef UN_H\n#define UN_H\n#include "deep.h"\nstruct un { int a; };\nint un_f(struct un *);\n#endif\n' > inc/un.h
printf '#pragma once\ntypedef int deep_t;\nenum { DA, DB };\n' > inc/deep.h
printf '#include "deep.h"\ntypedef deep_t deep2_t;\n' > inc/deep2.h
printf '#include "used.h"\n#include "un.h"\n#include <stdio.h>\n#include "deep2.h"\nint main(void) { return UM; }\n' > inc/m.c
try -Winclude -fsyntax-only inc/m.c
try -Winclude -Werror -c inc/m.c
cat > f.c <<'E'
#include <stdio.h>
#include <stdlib.h>
static inline int sq(int x) { return x * x; }
int fact(int n) { return n < 2 ? 1 : n * fact(n - 1) ^ 1; }
__attribute__((noinline)) int big(int *a, int n) { int s = 0; for (int i = 0; i < n; i++) s += sq(a[i]) ^ s; return s; }
int main(int c, char **v) { int *p = malloc(40); for (int i = 0; i < 10; i++) p[i] = fact(i % 5 + c); printf("%d\n", big(p, 10)); free(p); return 0; }
E
try -O2 --facts=f.json f.c -o f
launch ./f
sed -n '1p;/"shown": "big"/,/"syscall"/p;/"shown": "fact"/,/"syscall"/p' f.json |
    grep -oE '"ftlc_facts": 1|"opt": [0-9]|"name": "(big|fact)"|"at": "f.c:[0-9]*"|"runtime": false|"inlined": \[.*\]|"callee": "sq"|"recursive.*\)"|"loops": \[\]|"(may_throw|allocates|syscall)": null'
cat > c.c <<'E'
#include <stdio.h>
int main(void) { char c = 200; int m = 2147483647; volatile int one = 1; printf("%d\n", c); printf("%d\n", (m + one) < 0); return 0; }
E
try -funsigned-char -ftrapv -c c.c
try c.o -o c
launch ./c
try c.o f.c -o c
