#include <stdio.h>
#include "frames.h"
typedef struct { _Alignas(64) int v[4]; } big;
struct { int anon; struct { long inner; }; int (*fn)(int); } un;
_Bool flag = 1; unsigned _BitInt(37) bi = 5; _Complex double cd = 3; long double ld = 2.5L; __int128 wide = -1;
int grid[2][3] = {{1,2,3},{4,5,6}};
extern int undefd;
enum { ANON_A = -3 } ea = ANON_A;
struct fwd; struct fwd *fp;
__attribute__((noinline)) int f(big b, int n, int a3, int a4, int a5, int a6, int a7, int a8)
{
    _Alignas(64) int local[4] = { n };
    int vla[n + 1];
    vla[0] = vla[1] = vla[2] = vla[3] = vla[4] = 0, vla[n] = a8;
    int s = 0;
    for (int i = 0; i < 4; i++) s += b.v[i] + local[i];
    switch (s) { case 1: s = 9; break; case 100: s = 3; break; case 2: s = 4; break; case 3: s = 5; case 4: s++; }
    { int s = 77; if (n < 0) return s; }
    return s + vla[n] + inh(n);
}
int main(void)
{
    printf("%d%d%d%g%g%d%d%d%p\n", un.anon, flag, (int)bi, __real__ cd, (double)ld, (int)wide, grid[1][2], ea, (void*)fp);
    big b = {{1, 2, 3, 4}};
    printf("%d\n", f(b, 5, 3, 4, 5, 6, 7, 8));
    return 0;
}
