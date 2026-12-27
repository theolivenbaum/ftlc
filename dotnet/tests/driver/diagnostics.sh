cat > names.c <<'E'
#include <stdio.h>
#define SQUARE(x) ((x) * (x))
#define TWICE(x) SQUARE(x) + SQUARE(y)
struct point { int x, y; };
int length(struct point p) { return p.z + p.x; }
int main(void)
{
    int count = 1;
    printf("%d\n", cuont);
    int k = TWICE(count);
    struct point *p = 0;
    p.x = 1;
    retrun 0;
}
E
try names.c
cat > syntax.c <<'E'
int f(int a)
{
    int b = a
    return b;
}
int g(int a) { if (a { return 1; } return 2; }
int h(void) { return 1 +; }
int k(void) { int a[3; return 0; }
struct s { int a; int b }
int main(void) { return f(1) + g(2); }
E
try syntax.c
cat > types.c <<'E'
struct s { int a; };
int f(int a, char *b);
int main(void)
{
    struct s v;
    int *p = v;
    f(1);
    f(1, 2, 3);
    p = "text";
    v = 3;
    int n = *5;
    v + 1;
    n();
    const int c = 1;
    break;
    goto nowhere;
    switch (n) { case 1: case 1: ; }
    return v;
}
E
try types.c
cat > warnings.c <<'E'
#include <stdio.h>
#include <string.h>
static int unused(void) { return 1; }
int missing(int a) { if (a) return 1; }
int main(int argc, char **argv)
{
    int never;
    int uninitialized;
    unsigned u = 1;
    if (argc = 2) puts("assign");
    if (argc < u) puts("sign");
    printf("%s %d\n", argc, "x");
    if (argc == 1)
        puts("a");
        puts("b");
    switch (argc) { case 1: puts("one"); case 2: puts("two"); }
    argc == 3;
    char small[4];
    strcpy(small, "too long for it");
    for (int argc = 0; argc < 2; argc++) ;
    return uninitialized + 1 / 0;
}
E
try -Wall -Wextra -Wshadow -c warnings.c
try -Wall -Werror=unused-variable -Wno-parentheses -Wno-format -c warnings.c
try -w -c warnings.c
cat > pragma.c <<'E'
void f(void) { int a; }
#pragma GCC diagnostic push
#pragma GCC diagnostic ignored "-Wunused-variable"
void g(void) { int a; }
#pragma GCC diagnostic error "-Wunused-variable"
void h(void) { int a; }
#pragma GCC diagnostic pop
void i(void) { int a; }
#pragma GCC warning "careful"
#warning written by hand
#error stop here
E
try -Wall -c pragma.c
mkdir inc
printf 'int broken(void) { return wrong; }\n' > inc/deep.h
printf '#include "deep.h"\n' > inc/top.h
printf '#include "top.h"\n#include <none.h>\nint main(void) { return 0; }\n' > stack.c
try -Iinc stack.c
try --diagnostics-format=json -Wall -c pragma.c
printf 'int main(void) { int a = 1; retrun a; }\n#include <stdio.h>\nvoid p(void) { put("x"); }\n' > fix.c
try --fix-dry-run fix.c
try --fix fix.c
cat fix.c
