cat > char.c <<'E'
#include <limits.h>
#include <stdio.h>
int main(void)
{
    char c = 200;
    const char *s = "\xff";
    printf("%d %d %d %d %d %s\n", c, *s, CHAR_MIN, CHAR_MAX, '\xff', __FILE__);
#ifdef __CHAR_UNSIGNED__
    puts("unsigned");
#endif
    return 0;
}
E
for o in "" -funsigned-char "-funsigned-char -fsigned-char" "-fmacro-prefix-map=ch=XX/"; do try $o char.c -o char; launch ./char; done
cat > round.c <<'E'
#include <fenv.h>
#include <stdio.h>
static double third = 1.0 / 3;
int main(void)
{
    for (int k = 0; k < 2; k++)
    {
        fesetround(k ? FE_UPWARD : FE_DOWNWARD);
        double a = 1.0 / 3.0, b = 0.1 + 0.2, c = 0.1 * 3.0; float f = (float)0.1; double g = 9007199254740993LL; float h = 16777217;
        static double t = 2.0 / 3;
        double ex = 1.0 + 2.0;
        fesetround(FE_TONEAREST);
        printf("%a %a %a %a %a %a %a %a %a\n", a, b, c, f, g, h, t, ex, third);
    }
    return 0;
}
E
for o in "" -frounding-math "-frounding-math -O0"; do try $o round.c -o round; launch ./round; done
