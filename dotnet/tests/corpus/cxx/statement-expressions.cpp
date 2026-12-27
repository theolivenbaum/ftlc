// The destructors of a statement-expression's own variables run at its end, not at the end of the block around it.
#include <cstdio>
struct A { int n; A(int n) : n(n) { printf("+%d ", n); } ~A() { printf("-%d ", n); } };
void done(int* p) { printf("(%d) ", *p); }
int main() {
    ({ A a(1); });
    puts("a");
    int x = ({ A a(2); a.n * 2; });
    printf("%d\n", x);
    for (int i = 0; i < 2; i++) ({ A a(i + 3); if (i) break; });
    puts("c");
    try { ({ A a(5); throw 1; }); } catch (int) { puts("d"); }
    { int g __attribute__((cleanup(done))) = 6; A a(7); g++; }
    puts("e");
    static struct { int n; int a[]; } flex = {3, {1, 2, 4}};
    printf("%d %d\n", flex.n, flex.a[2]);
}
