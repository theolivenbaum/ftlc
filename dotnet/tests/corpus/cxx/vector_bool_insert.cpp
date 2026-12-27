// Insertion into vector<bool>: at the end, in the middle, with and without room, from ranges, lists and other vectors.
#include <array>
#include <cstdio>
#include <list>
#include <vector>

static void show(const char* what, const std::vector<bool>& v)
{
    std::printf("%s %zu ", what, v.size());
    for (std::size_t i = 0; i < v.size(); i++) std::putchar(v[i] ? '1' : '0');
    std::putchar('\n');
}

template <class T> void append(std::vector<T>& v, std::initializer_list<T> l) { v.insert(v.end(), l.begin(), l.end()); }

int main()
{
    const bool yes = true;
    std::vector<bool> v;
    v.emplace_back(yes);
    v.push_back(false);
    append(v, {true, true, false});
    show("append", v);
    v.insert(v.begin() + 1, yes);
    v.insert(v.begin() + 2, 3, false);
    show("middle", v);
    std::vector<bool> w{false, true, true, false};
    v.insert(v.begin() + 4, w.begin(), w.end());
    show("vector", v);
    std::list<bool> l{true, false, true};
    v.insert(v.begin(), l.begin(), l.end());
    show("list", v);
    v.reserve(64);
    v.insert(v.end() - 2, {true, false, true, false, true});
    show("room", v);
    v.insert(v.end() - 6, w.begin(), w.begin() + 2);
    show("room, long tail", v);
    std::array<int, 3> n{0, 7, 0};
    v.insert(v.end(), n.begin(), n.end());
    show("ints", v);
    v.assign(w.begin() + 1, w.end());
    show("assign", v);
    v.erase(v.begin());
    v.resize(5, yes);
    show("resize", v);
    std::vector<std::vector<bool>> rows(2, std::vector<bool>(3));
    rows[1][2] = yes;
    rows.insert(rows.begin(), rows[1]);
    for (const auto& r : rows) show("row", r);
}
