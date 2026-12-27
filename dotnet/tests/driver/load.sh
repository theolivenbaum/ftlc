# __load without plugins: bytes, and what else is said.
printf 'ab\\\nc' > d.bin
mkdir -p sub/x.d inc
printf 'one' > sub/a.txt; printf 'two' > sub/b.txt; printf 'six' > sub/x.d/c.txt; printf 'no' > sub/.hidden.txt
printf 'inc' > inc/i.txt
printf '{"a": 1}' > j.json
cat > a.c <<'E'
#include <stdio.h>
static const unsigned char d[] = __load("d.bin");
char fixed[5] = __load("d.bin");
unsigned char all[][3] = __load("sub/*.txt"), deep[3][3] = __load("sub/**/?.txt");
unsigned char i[] = __load("i.txt");
#if __has_ftlc_plugin(json)
#error a plugin
#endif
int main(void) {
    unsigned char local[] = __load("d.bin");
    static char s[3] = __load("inc/i.txt");
    local[0]++;
    printf("%zu %zu %.5s %zu %.3s %.3s %zu %.3s %.3s %.5s %d\n", sizeof d, sizeof local, fixed, sizeof all, all[0], all[1], sizeof deep, deep[2], i, local, s[2] + d[0]);
    return 0;
}
E
try -Iinc -MMD -c a.c
rm -r sub d.bin
try a.o -o a
launch ./a
printf 'ab' > two
bad() { printf '%s\n' "$1" > b.c; try -fsyntax-only b.c; }
bad 'unsigned char a[3] = __load("two");'
bad 'char a[3] = __load("j.json"); int b = __load("j.json"); int c = __load("two");'
bad 'char a[] = __load("none");'
bad 'char a[] = __load("*.none");'
bad 'char a[] = __load("two") + 1;'
bad 'void f(void) { int x; x = __load("two"); }'
bad 'char a[] = __load(2);'
bad 'char a[] = __load("two", 1);'
bad 'auto a = __load("two");'
bad 'auto a = __load("tw*");'
bad 'int a = __load("tw*");'
bad 'union { int a; } a = __load("j.json");'
bad 'struct { int *a; } a = __load("j.json");'
