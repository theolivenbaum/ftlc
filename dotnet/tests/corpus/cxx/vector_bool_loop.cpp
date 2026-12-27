// for (auto b : v) over a vector<bool>: b is a proxy for the element; of a const vector it is a bool.
#include <cstdio>
#include <vector>
static void show(const std::vector<bool>& v) { int n = 0; for (auto b : v) { bool c = b; n = n * 2 + c; } for (const auto b : v) std::putchar(b ? '1' : '0'); std::printf(" %d\n", n); }
template <class T> void clear(std::vector<T>& v) { for (auto x : v) x = T(); }
int main()
{
    std::vector<bool> v{false, true, true};
    for (auto b : v) b = !b;
    show(v);
    for (auto&& b : v) b = !b;
    show(v);
    int set = 0;
    for (auto b : v) if (b) set++;
    for (bool b : v) b = false;
    std::printf("%d ", set);
    show(v);
    for (int k = 0; auto b : v) b = k++ % 2 == 0;
    show(v);
    clear(v);
    std::vector<int> w{1, 2};
    clear(w);
    show(v);
    std::printf("%d%d\n", w[0], w[1]);
}
