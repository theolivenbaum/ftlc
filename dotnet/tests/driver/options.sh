echo 'int main(void) { return 3; }' > a.c
echo 'int f(void) { return X; }' > x.c
printf '#include "h1.h"\n#include <stdio.h>\nint main(void) { return H1; }\n' > inc.c
echo '#define H1 7' > h1.h
try
try nofile.c
try -c -o out.o a.c x.c
try -o
try -std=c++99z a.c
try -foo-bar a.c
try --colour a.c
try -Wbogus a.c -o a
try a.c -o a
launch ./a
try -DX=5 -c x.c
try -E -P -DX=5 x.c
try -MM inc.c
try -MM -MT target inc.c
try -MMD -MP -c inc.c
cat inc.d
try -include h1.h -E -P x.c
try -fsyntax-only x.c
try -DX -fsyntax-only x.c
try -march=nonsense a.c
try -fsanitize=address a.c
try -fsanitize=foo a.c
try -shared a.c
try -m32 a.c
try -x c a.c -o a2
try -x pascal a.c
echo '-DX=9 -c -o "x y.o" x.c' > resp
try @resp
ls *.o
try @nofile
try run a.c
printf '#include <stdio.h>\nint main(int n, char **v) { for (int i = 1; i < n; i++) puts(v[i]); return 0; }\n' > args.c
try run args.c one "two three"
try -ferror-limit=1 -fsyntax-only x.c
try -Werror -Wall -fsyntax-only args.c
try --cache=maybe a.c
printf '#include <stdio.h>\nint main(void) {\n#ifdef __OPTIMIZE_SIZE__\n    puts("small");\n#endif\n    return 0;\n}\n' > size.c
try -Os size.c -o size
launch ./size
try -Oz -c size.c -o size.o
try size.o -o size
launch ./size
try -O2 size.c -o size
launch ./size
try -Os -S size.c -o size.s
head -1 size.s
