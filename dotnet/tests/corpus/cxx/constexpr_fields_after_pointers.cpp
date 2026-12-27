// What follows a pointer in a constexpr object, read back in other constants; pointers have 4 bytes on some targets.
#include <cstdio>
struct Entry { const char* name; int op; int more; };
struct Refs { const int& a; const int& b; int c; };
static constexpr int numbers[] = {10, 20, 30, 40};
constexpr Entry table[] = {{"push", 1, 11}, {"add", 2, 22}, {"pop", 3, 33}};
constexpr Refs refs{numbers[1], numbers[3], 7};
struct Last { int n; const int* p; };
constexpr Last last{5, numbers + 3};
struct Back { const int* end; int n; };
constexpr Back back{numbers + 4, 4};
constexpr int find(char c) { for (const Entry& e : table) if (e.name[1] == c) return e.op * 100 + e.more; return -1; }
constexpr int walk() { int s = 0; for (const int* p = back.end; p != back.end - back.n;) s = s * 3 + *--p; return s; }
int main()
{
    static_assert(find('u') == 111 && find('d') == 222 && find('o') == 333 && find('x') == -1);
    static_assert(refs.a + refs.b + refs.c == 67 && *last.p == 40 && last.p[-2] == 20);
    constexpr Entry copy = table[1];
    constexpr const int* before = last.p - 1;
    constexpr int w = walk();
    std::printf("%s %d %d %d %d %d\n", copy.name, copy.op, copy.more, *before, refs.c, w);
}
