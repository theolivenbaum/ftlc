// The elements of vector<bool> are proxies: a copy of one still names the element.
#include <algorithm>
#include <iostream>
#include <type_traits>
#include <utility>
#include <vector>
template <class C> typename C::reference first(C& c) { return c[0]; }
constexpr int count(int n) { std::vector<bool> v(n, true); for (int i = 2; i * i < n; i++) if (v[i]) for (int k = i * i; k < n; k += i) v[k] = false; int s = 0; for (int i = 2; i < n; i++) s += v[i]; return s; }
static_assert(count(100) == 25);
static_assert(!std::is_same_v<std::vector<bool>::reference, bool&> && std::is_same_v<std::vector<bool>::const_reference, bool> && std::is_same_v<std::vector<int>::reference, int&>);
void show(const std::vector<bool>& v) { for (std::size_t i = 0; i < v.size(); i++) std::cout << v[i]; for (bool b : v) std::cout << (b ? 't' : 'f'); std::cout << v.front() << v.back() << v.at(1) << '\n'; }
int main()
{
    std::vector<bool> v{true, false, true, false};
    auto x = v[1]; x = true; show(v);
    v[0].flip(); v.flip(); show(v);
    std::vector<bool>::swap(v[0], v[1]); swap(v[2], v[3]); show(v);
    std::vector<bool>::reference r = v[0]; r = !r; bool copy = v[0]; copy = !copy; show(v);
    v[1] = v[0]; first(v) = false; v.back() = v.front(); show(v);
    v.emplace_back(true); v.push_back(v[1]); if (v[4] && !v[0]) std::cout << (v[4] ? 1 : 2) << (v[0] == v[1]) << int(v[4]) + 1 << '\n';
    std::sort(v.begin(), v.end()); std::cout << std::count(v.begin(), v.end(), true) << '\n'; show(v);
    std::vector<std::vector<bool>> g(2, std::vector<bool>(3)); g[1][2] = true; g[0][1] = g[1][2]; auto row = g[0]; row[0] = true; show(g[0]); show(row);
}
