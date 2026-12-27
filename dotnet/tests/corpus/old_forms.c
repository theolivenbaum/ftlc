#include <stdalign.h>
#include <stdio.h>
// Forms of old programs: a string in parentheses, K&R definitions after a prototype with float, sizes from earlier
// parameters, attributes as statements.
char text[] = ("abc");
float sub(float, float);
float sub(x, y) float x; float y; { return x - y; }
int last(n, v) int n; int v[n]; { return v[n - 1]; }

static int fall(int b)
{
    switch (b)
    {
        case 0:
            b += 10;
            __attribute__((fallthrough));
        case 1:
            b += 100;
            break;
        case 2: __attribute__((fallthrough));
        default: b = -1;
    }
    return b;
}

int main(void)
{
    int v[] = {1, 2, 3};
    printf("%s %d %g %d\n", text, (int)sizeof text, sub(3, 1), last(3, v));
    for (int k = 0; k < 4; k++) printf("%d ", fall(k));
    puts("");
    return 0;
}
