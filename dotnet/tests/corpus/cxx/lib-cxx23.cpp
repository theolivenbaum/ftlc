// library: libc++ 20
// What GCC 14's library has not yet: <mdspan>, <flat_map>, the range members of containers, format of ranges, ends_with.
#include <algorithm>
#include <array>
#include <deque>
#include <expected>
#include <flat_map>
#include <format>
#include <functional>
#include <iostream>
#include <list>
#include <map>
#include <mdspan>
#include <optional>
#include <print>
#include <queue>
#include <ranges>
#include <set>
#include <stack>
#include <string>
#include <tuple>
#include <unordered_map>
#include <vector>
namespace rg = std::ranges; namespace rv = std::views;
template <class M> int total(M m) { int s = 0; for (std::size_t i = 0; i < m.extent(0); i++) for (std::size_t j = 0; j < m.extent(1); j++) s += m[i, j] * (i + 1); return s; }
int main() {
    { int a[12]; for (int i = 0; i < 12; i++) a[i] = i; std::mdspan m(a, 3, 4); std::cout << m.rank() << m.extent(0) << m.extent(1) << m.size() << m[2, 1] << m.empty() << m.is_unique() << m.stride(0) << m.stride(1) << m.mapping().required_span_size() << '\n'; m[1, 1] = 50; std::cout << a[5] << total(m) << '\n';
      std::mdspan<int, std::extents<int, 3, 4>> f(a); static_assert(f.static_extent(1) == 4); std::cout << f[std::array{1, 1}] << total(f) << (f.extents() == m.extents()) << '\n'; std::mdspan<int, std::extents<int, std::dynamic_extent, 4>, std::layout_left> l(a, 3); std::cout << l[1, 2] << l.stride(1) << total(l) << '\n';
      std::layout_stride::mapping map(std::dextents<int, 2>(2, 2), std::array{6, 2}); std::mdspan s(a, map); std::cout << s[1, 1] << s.is_exhaustive() << s.is_strided() << '\n'; std::mdspan<const int, std::dextents<std::size_t, 2>> c = m; std::cout << c[0, 3] << '\n'; std::mdspan<int, std::extents<int>> zero(a); std::cout << zero[] << zero.rank() << '\n'; auto g = m; std::swap(g, m); std::cout << (g.data_handle() == a) << '\n'; }
    { std::flat_map<int, std::string> m{{3, "c"}, {1, "a"}, {2, "b"}}; m[5] = "e"; m.insert({4, "d"}); m.try_emplace(1, "no"); m.insert_or_assign(2, "B"); for (auto [k, v] : m) std::cout << k << v << ' '; std::cout << m.size() << m.contains(4) << m.at(3) << m.count(9) << m.find(5)->second << m.lower_bound(4)->first << (m.find(7) == m.end()) << m.erase(1) << m.begin()->first << '\n'; for (int k : m.keys()) std::cout << k; for (auto& v : m.values()) std::cout << v; std::erase_if(m, [](auto p) { return p.first % 2 == 0; }); std::cout << m.size() << (m == m) << '\n'; auto c = std::move(m).extract(); std::cout << c.keys.size() << c.values[0] << '\n';
      std::flat_multimap<int, int> mm(std::sorted_equivalent, {{1, 2}, {1, 3}, {2, 0}}); mm.emplace(1, 9); std::cout << mm.count(1) << mm.size() << mm.equal_range(1).second->first << '\n'; std::flat_map<std::string, int, std::greater<>> d; d["x"] = 1; d["y"] = 2; std::cout << d.begin()->first << d.find("x")->second << '\n'; }
    { std::vector<int> v{1, 2}; v.append_range(rv::iota(3, 5)); v.insert_range(v.begin(), std::array{9, 8}); for (int x : v) std::cout << x; v.assign_range(rv::iota(0, 3)); std::cout << v.size(); std::deque<int> d(std::from_range, v); d.prepend_range(v); std::cout << d.size(); std::string s("ab"); s.append_range(std::string("cd")); s.replace_with_range(s.begin(), s.begin() + 1, std::string("XY")); std::cout << s; std::set<int> st; st.insert_range(v); std::cout << st.size(); std::priority_queue<int> q(std::from_range, v); q.push_range(v); std::cout << q.top() << q.size(); std::stack<int> k; k.push_range(v); std::cout << k.top(); std::map<int, int> m(std::from_range, rv::zip(v, v)); std::cout << m.size() << (v | rg::to<std::list>()).size() << (rv::zip(v, v) | rg::to<std::map<int, int>>()).size() << s.contains("bc") << '\n'; }
    { std::vector<int> v{1, 2, 3}; std::cout << rg::starts_with(v, rv::iota(1, 3)) << rg::ends_with(v, std::array{2, 3}) << rg::contains_subrange(v, std::array{2}) << rg::find_last(v, 3).size() << '\n';
      std::println("{} {} {}", v, std::vector<std::string>{"a", "b\n"}, std::map<int, char>{{1, 'x'}, {2, 'y'}}); std::println("{:n} {::02} {:*^12} {:n:x}", v, v, v, std::vector{255, 16}); std::println("{} {} {:?} {:?}", std::tuple(1, "t", 'c'), std::pair(1, 2.5), "q\"\t\u00e9", '\n'); std::println("{} {:s} {:?s}", std::set<char>{'a'}, std::vector{'h', 'i'}, std::vector{'h', '\n'}); std::println("{}", std::vector<std::vector<int>>{{1}, {}, {2, 3}}); std::println("{:m} {}", std::pair(1, 2), std::vector<bool>{true, false}); }
    { auto f = [](int x) -> std::expected<int, std::string> { if (x < 0) return std::unexpected("neg"); return x; }; std::cout << f(1).value() << f(-1).error() << f(-1).value_or(7) << f(2).and_then(f).transform([](int x) { return x * 2; }).value() << f(-1).or_else([&](auto) { return f(5); }).value() << f(-1).transform_error([](auto s) { return s.size(); }).error() << (f(1) == 1) << (f(-1) == std::unexpected("neg")) << (f(1) == f(1)) << std::bind_back(std::minus<>(), 1)(9) << f(-1).error_or("none") << f(3).error_or("none"); try { f(-1).value(); } catch (const std::bad_expected_access<std::string>& e) { std::cout << e.error(); } std::expected<void, int> v; std::cout << v.has_value(); v = std::unexpected(3); std::cout << v.error() << '\n'; }
}
