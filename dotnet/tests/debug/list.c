#include <stdio.h>
#include <string.h>

enum color { RED, GREEN = 5, BLUE };
struct point { int x, y; unsigned f : 3, g : 5; };
union num { int i; float f; };
typedef struct node { struct node *next; double val; char name[8]; enum color c; } node;

int counter = 41;
static const char *greeting = "hi";
struct point origin = { 1, 2, 3, 4 };

static int leaf(int a, long b)
{
    int sum = a + (int)b;
    counter++;
    return sum;
}

static double walk(node *n, struct point p)
{
    double t = 0;
    for (int i = 0; n; n = n->next, i++) {
        t += n->val * i;
        p.x += leaf(i, 3);
    }
    return t + p.x;
}

int main(int argc, char **argv)
{
    node b = { 0, 2.5, "bee", BLUE }, a = { &b, 1.5, "ay", GREEN };
    union num u = { .f = 1.0f };
    int arr[3] = { 7, 8, 9 };
    double r = walk(&a, origin);
    printf("%g %d %s %d\n", r, arr[1], greeting, u.i);
    return 0;
}
