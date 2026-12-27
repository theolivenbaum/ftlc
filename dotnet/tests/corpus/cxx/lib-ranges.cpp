// <ranges> and views, <span>.
#include <algorithm>
#include <array>
#include <functional>
#include <iostream>
#include <list>
#include <map>
#include <numeric>
#include <ranges>
#include <span>
#include <sstream>
#include <string>
#include <string_view>
#include <vector>
namespace rv = std::views; namespace rg = std::ranges;
template <class R> void show(const char* n, R&& r) { std::cout << n << ':'; for (auto&& x : r) std::cout << ' ' << x; std::cout << '\n'; }
template <class R> void nested(const char* n, R&& r) { std::cout << n << ':'; for (auto&& x : r) { std::cout << " ["; for (auto&& y : x) std::cout << y << ' '; std::cout << ']'; } std::cout << '\n'; }
struct Item { std::string name; int price; bool operator==(const Item&) const = default; };
template <rg::view V> struct twice_view : rg::view_interface<twice_view<V>> {
    V v; twice_view() = default; explicit twice_view(V x) : v(std::move(x)) {}
    struct iterator { using value_type = int; using difference_type = std::ptrdiff_t; rg::iterator_t<V> i; int operator*() const { return *i * 2; } iterator& operator++() { ++i; return *this; } iterator operator++(int) { auto t = *this; ++i; return t; } bool operator==(const iterator&) const = default; };
    auto begin() { return iterator{rg::begin(v)}; } auto end() { return iterator{rg::end(v)}; }
};
template <class R> twice_view(R&&) -> twice_view<rv::all_t<R>>;
struct twice_fn : rg::range_adaptor_closure<twice_fn> { template <rg::viewable_range R> auto operator()(R&& r) const { return twice_view(rv::all(std::forward<R>(r))); } };
static int sum(std::span<const int> s) { return std::accumulate(s.begin(), s.end(), 0); }

int main() {
    std::vector<int> v{1, 2, 3, 4, 5, 6, 7, 8, 9, 10}; auto even = [](int x) { return x % 2 == 0; }; auto sq = [](int x) { return x * x; };
    show("filter|transform", v | rv::filter(even) | rv::transform(sq)); show("iota", rv::iota(1, 6)); show("iota inf", rv::iota(3) | rv::take(3)); show("take_while", v | rv::take_while([](int x) { return x < 4; })); show("drop", v | rv::drop(7)); show("drop_while", v | rv::drop_while([](int x) { return x < 8; })); show("reverse", v | rv::reverse | rv::take(3));
    show("single", rv::single(7)); show("empty", rv::empty<int>); show("counted", rv::counted(v.begin() + 1, 3)); show("common", v | rv::take_while(even) | rv::common); show("elements", std::map<int, char>{{1, 'a'}, {2, 'b'}} | rv::values); show("keys", std::map<int, char>{{1, 'a'}, {2, 'b'}} | rv::keys);
    std::string text = "the quick  brown fox"; nested("split", text | rv::split(' ')); for (auto w : text | rv::split(std::string_view("  "))) std::cout << std::string_view(w) << '|'; nested("\nlazy_split", text | rv::lazy_split(' ')); std::vector<std::vector<int>> vv{{1}, {}, {2, 3}}; show("join", vv | rv::join); show("join str", std::vector<std::string>{"ab", "cd"} | rv::join);
    show("join_with", std::vector<std::string>{"ab", "cd"} | rv::join_with('-')); nested("chunk", v | rv::chunk(4)); nested("slide", v | rv::slide(8)); nested("chunk_by", std::vector{1, 1, 2, 3, 3} | rv::chunk_by(rg::equal_to{})); show("stride", v | rv::stride(3)); show("adjacent_transform", v | rv::adjacent_transform<2>(std::plus<>())); show("as_rvalue", std::vector<std::string>{"m"} | rv::as_rvalue);
    show("repeat", rv::repeat('x', 3)); std::cout << "zip:"; for (auto [a, b] : rv::zip(v, text)) std::cout << a << b << ' '; std::cout << "\nenumerate:"; for (auto [i, c] : text | rv::take(3) | rv::enumerate) std::cout << i << c << ' '; std::cout << "\ncartesian:"; for (auto [a, b] : rv::cartesian_product(rv::iota(0, 2), std::string("ab"))) std::cout << a << b << ' '; std::cout << '\n'; show("zip_transform", rv::zip_transform(std::multiplies<>(), v, v | rv::drop(1)));
    std::cout << "pairwise:"; for (auto [a, b] : v | rv::pairwise | rv::take(2)) std::cout << a << b << ' '; std::cout << '\n'; for (auto&& [a, b] : rv::zip(v, v | rv::reverse) | rv::take(2)) std::swap(a, b); show("swapped", v); rg::sort(v);
    auto cp = v | rv::filter(even) | rg::to<std::vector>(); show("to", cp); auto ls = rv::iota(0, 4) | rv::transform([](int i) { return std::to_string(i); }) | rg::to<std::list<std::string>>(); show("to list", ls); auto m = rv::zip_transform([](int a, std::string b) { return std::pair(a, b); }, cp, ls) | rg::to<std::vector>(); std::cout << m.size() << m[1].second << '\n'; std::cout << rg::to<std::string>(text | rv::reverse) << '\n';
    std::istringstream is("5 6 7"); show("istream", rv::istream<int>(is)); auto pipeline = rv::drop(1) | rv::transform(std::negate<>()) | rv::take(2); show("closure", v | pipeline); show("own", v | twice_fn{} | rv::take(3)); show("own2", v | (rv::take(2) | twice_fn{}));
    auto sub = rg::subrange(v.begin() + 2, v.begin() + 5); std::cout << sub.size() << sub.front() << sub.back() << sub[1] << sub.empty() << bool(sub) << '\n'; auto [f, l] = sub; std::cout << l - f << '\n'; auto tv = v | rv::transform(sq); std::cout << tv[3] << tv.size() << tv.back() << rg::distance(v | rv::filter(even)) << '\n';
    static_assert(rg::random_access_range<decltype(tv)> && !rg::contiguous_range<decltype(tv)> && rg::sized_range<decltype(tv)> && rg::view<decltype(tv)> && rg::borrowed_range<std::span<int>> && rg::bidirectional_range<std::list<int>> && !rg::random_access_range<std::list<int>> && rg::common_range<std::vector<int>> && std::same_as<rg::range_value_t<decltype(tv)>, int>);
    std::vector<Item> items{{"b", 3}, {"a", 1}, {"c", 2}}; rg::sort(items, rg::less{}, &Item::price); for (auto& i : items) std::cout << i.name << i.price << ' '; std::cout << rg::max_element(items, {}, &Item::name)->price << rg::count(items, 2, &Item::price) << rg::find(items, "a", &Item::name)->price << (rg::find_if(v, [](int x) { return x > 50; }) == v.end()) << '\n';
    auto it = rg::next(v.begin(), 3); std::cout << *it << *rg::prev(it) << rg::size(v) << rg::empty(v) << *rg::data(v) << (rg::end(v) - rg::begin(v)) << (rg::cbegin(v) == v.cbegin()) << '\n'; int arr[]{3, 1, 2}; rg::sort(arr); show("arr", arr); rg::reverse(arr); show("arr", arr | rv::as_const); auto [mn, mx] = rg::minmax(arr); std::cout << mn << mx << '\n';
    for (int& x : v | rv::filter(even)) x = 0; show("written", v); auto r = rg::remove(v, 0); v.erase(r.begin(), r.end()); show("removed", v); std::vector<int> w; rg::copy(v | rv::take(2), std::back_inserter(w)); w.push_back(20); show("w", w); auto [i1, i2] = rg::mismatch(v, std::vector{1, 3, 6}); std::cout << *i1 << '\n';

    int a[6]{1, 2, 3, 4, 5, 6}; std::span<int> s(a); std::span<int, 6> fx = a; std::cout << sum(s) << sum(a) << sum(v) << ' ' << s.size() << s.size_bytes() << s.front() << s.back() << s[2] << ' ' << sum(s.first(2)) << sum(s.last<2>()) << sum(s.subspan(1, 3)) << sum(s.subspan(4)) << sum(fx.subspan<2, 2>()) << ' ' << fx.extent << (s.extent == std::dynamic_extent) << sizeof fx << s.empty() << '\n';
    for (auto i = s.rbegin(); i != s.rend(); ++i) std::cout << *i; auto by = std::as_bytes(s); auto wb = std::as_writable_bytes(s.first(1)); wb[0] = std::byte{9}; std::cout << ' ' << by.size() << a[0] << (int)by[4] << '\n'; std::span<const int> cs = s; std::span<int> none; std::cout << (cs.data() == a) << none.empty() << (none.data() == nullptr) << '\n'; std::array<int, 3> ar{1, 2, 3}; std::span sa(ar); static_assert(std::is_same_v<decltype(sa), std::span<int, 3>>); std::cout << sum(sa) << '\n';
}
