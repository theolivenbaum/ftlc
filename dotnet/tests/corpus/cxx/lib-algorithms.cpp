// Every algorithm of <algorithm> and <numeric>, as calls on small data.
#include <algorithm>
#include <functional>
#include <iostream>
#include <iterator>
#include <list>
#include <numeric>
#include <random>
#include <string>
#include <vector>
using V = std::vector<int>;
static void show(const char* n, const V& v) { std::cout << n << ':'; for (int x : v) std::cout << ' ' << x; std::cout << '\n'; }
template <class T> static void say(const char* n, const T& v) { std::cout << n << '=' << v << '\n'; }

int main() {
    const V a{3, 1, 4, 1, 5, 9, 2, 6, 5, 3}; V v = a, o; auto odd = [](int x) { return x % 2 != 0; };
    auto b = a.begin(), e = a.end();
    say("all", std::all_of(b, e, [](int x) { return x > 0; })); say("any", std::any_of(b, e, [](int x) { return x > 8; })); say("none", std::none_of(b, e, [](int x) { return x > 9; }));
    say("count", std::count(b, e, 5)); say("count_if", std::count_if(b, e, odd)); say("find", std::find(b, e, 9) - b); say("find_if", std::find_if(b, e, [](int x) { return x > 4; }) - b); say("find_if_not", std::find_if_not(b, e, odd) - b);
    int pat[] = {1, 5}, two[] = {5, 3};
    say("search", std::search(b, e, pat, pat + 2) - b); say("find_end", std::find_end(b, e, two, two + 2) - b); say("find_first_of", std::find_first_of(b, e, two, two + 2) - b); say("adjacent", std::adjacent_find(b, e) == e); say("search_n", std::search_n(b, e, 1, 4) - b);
    say("equal", std::equal(b, e, a.begin())); V a2 = a; a2[4] = 0; auto [m1, m2] = std::mismatch(b, e, a2.begin()); say("mismatch", *m1 * 10 + *m2);
    say("lex", std::lexicographical_compare(a2.begin(), a2.end(), b, e)); say("perm", std::is_permutation(b, e, V{1, 1, 2, 3, 3, 4, 5, 5, 6, 9}.begin()));
    int sum = 0; std::for_each(b, e, [&](int x) { sum += x; }); say("for_each", sum); std::for_each_n(b, 3, [&](int x) { sum -= x; }); say("for_each_n", sum);
    o.clear(); std::copy(b, e, std::back_inserter(o)); std::copy_if(b, e, std::back_inserter(o), odd); std::copy_n(b, 2, std::front_inserter(*new std::list<int>)); show("copy", o);
    v = a; std::copy_backward(v.begin(), v.begin() + 5, v.begin() + 7); show("copy_backward", v); v = a; std::move_backward(v.begin(), v.begin() + 5, v.begin() + 6); std::move(v.begin() + 5, v.end(), v.begin()); show("move", v);
    v = a; std::swap_ranges(v.begin(), v.begin() + 3, v.begin() + 5); std::iter_swap(v.begin(), v.end() - 1); show("swap_ranges", v);
    std::transform(b, e, v.begin(), [](int x) { return x * x; }); show("transform", v); std::transform(b, e, b + 0, v.begin(), std::plus<>{}); show("transform2", v);
    v = a; std::replace(v.begin(), v.end(), 5, 50); std::replace_if(v.begin(), v.end(), odd, 0); show("replace", v); std::replace_copy(b, e, v.begin(), 1, 7); std::replace_copy_if(b, b + 4, v.begin(), odd, 8); show("replace_copy", v);
    std::fill(v.begin(), v.end(), 1); std::fill_n(v.begin(), 3, 2); int g = 0; std::generate(v.begin() + 4, v.end(), [&] { return g++; }); std::generate_n(v.begin(), 2, [&] { return g--; }); show("fill", v);
    v = a; v.erase(std::remove(v.begin(), v.end(), 5), v.end()); v.erase(std::remove_if(v.begin(), v.end(), [](int x) { return x > 5; }), v.end()); show("remove", v); std::erase(v, 1); std::erase_if(v, odd); show("erase", v);
    o.clear(); std::remove_copy(b, e, std::back_inserter(o), 1); std::remove_copy_if(b, e, std::back_inserter(o), odd); show("remove_copy", o);
    v = {1, 1, 2, 2, 2, 3, 1, 1}; v.erase(std::unique(v.begin(), v.end()), v.end()); show("unique", v); o.clear(); std::unique_copy(v.begin(), v.end(), std::back_inserter(o), [](int x, int y) { return x % 2 == y % 2; }); show("unique_copy", o);
    v = a; std::reverse(v.begin(), v.end()); show("reverse", v); std::reverse_copy(b, e, v.begin()); std::rotate(v.begin(), v.begin() + 3, v.end()); show("rotate", v); std::rotate_copy(b, b + 2, e, v.begin()); show("rotate_copy", v);
    v = a; std::shift_left(v.begin(), v.end(), 2); v.resize(8); show("shift_left", v); v = a; std::shift_right(v.begin(), v.end(), 3); v.erase(v.begin(), v.begin() + 3); show("shift_right", v);
    std::mt19937 rng(42); v = a; std::shuffle(v.begin(), v.end(), rng); say("shuffle", std::is_permutation(v.begin(), v.end(), b)); o.clear(); std::sample(b, e, std::back_inserter(o), 4, rng); say("sample", o.size());
    v = a; auto p = std::stable_partition(v.begin(), v.end(), odd); show("stable_partition", v); say("point", p - v.begin()); say("is_part", std::is_partitioned(v.begin(), v.end(), odd)); say("ppoint", std::partition_point(v.begin(), v.end(), odd) - v.begin());
    v = a; say("partition", std::partition(v.begin(), v.end(), odd) - v.begin()); V t(10), f(10); auto pc = std::partition_copy(b, e, t.begin(), f.begin(), odd); say("partition_copy", (pc.first - t.begin()) * 10 + (pc.second - f.begin()));
    v = a; std::sort(v.begin(), v.end()); show("sort", v); std::sort(v.begin(), v.end(), std::greater<int>()); show("sort>", v); say("is_sorted", std::is_sorted(v.begin(), v.end())); say("until", std::is_sorted_until(b, e) - b);
    std::vector<std::pair<int, char>> pv{{2, 'a'}, {1, 'b'}, {2, 'c'}, {1, 'd'}}; std::stable_sort(pv.begin(), pv.end(), [](auto& x, auto& y) { return x.first < y.first; }); for (auto& [k, c] : pv) std::cout << k << c; std::cout << '\n';
    v = a; std::partial_sort(v.begin(), v.begin() + 4, v.end()); v.resize(4); show("partial_sort", v); v.assign(3, 0); std::partial_sort_copy(b, e, v.begin(), v.end(), std::greater<>()); show("partial_sort_copy", v); v = a; std::nth_element(v.begin(), v.begin() + 5, v.end()); say("nth", v[5]);
    v = a; std::sort(v.begin(), v.end()); auto [lo, hi] = std::equal_range(v.begin(), v.end(), 5); say("bounds", (lo - v.begin()) * 100 + (hi - v.begin())); say("lower", std::lower_bound(v.begin(), v.end(), 4) - v.begin()); say("upper", std::upper_bound(v.begin(), v.end(), 4) - v.begin()); say("bsearch", std::binary_search(v.begin(), v.end(), 7));
    V x{1, 2, 2, 4, 6}, y{2, 3, 4}; auto sets = [&](const char* n, auto fn) { o.clear(); fn(x.begin(), x.end(), y.begin(), y.end(), std::back_inserter(o)); show(n, o); };
    sets("merge", [](auto... q) { std::merge(q...); }); sets("union", [](auto... q) { std::set_union(q...); }); sets("inter", [](auto... q) { std::set_intersection(q...); }); sets("diff", [](auto... q) { std::set_difference(q...); }); sets("sym", [](auto... q) { std::set_symmetric_difference(q...); });
    say("includes", std::includes(x.begin(), x.end(), y.begin(), y.begin() + 1)); v = {1, 4, 7, 2, 3, 9}; std::inplace_merge(v.begin(), v.begin() + 3, v.end()); show("inplace_merge", v);
    v = a; std::make_heap(v.begin(), v.end()); say("heap", v.front()); v.push_back(12); std::push_heap(v.begin(), v.end()); say("push", v.front()); std::pop_heap(v.begin(), v.end()); say("pop", v.back()); v.pop_back(); say("is_heap", std::is_heap(v.begin(), v.end())); std::sort_heap(v.begin(), v.end()); show("sort_heap", v); say("heap_until", std::is_heap_until(b, e) - b);
    say("min", std::min(3, 2)); say("max", std::max({3, 8, 2})); auto [mn, mx] = std::minmax({5, 2, 9}); say("minmax", mn * 10 + mx); say("min_el", std::min_element(b, e) - b); say("max_el", std::max_element(b, e) - b); auto mm = std::minmax_element(b, e); say("mm_el", (mm.first - b) * 10 + (mm.second - b)); say("clamp", std::clamp(15, 0, 10));
    v = {1, 2, 3}; int perms = 0; std::string all; do { ++perms; for (int q : v) all += char('0' + q); } while (std::next_permutation(v.begin(), v.end())); say("next", all); say("n", perms); v = {3, 1, 2}; std::prev_permutation(v.begin(), v.end()); show("prev", v);
    say("lex3", std::lexicographical_compare_three_way(b, e, a2.begin(), a2.end()) > 0);

    say("accumulate", std::accumulate(b, e, 0)); say("acc*", std::accumulate(b, b + 5, 1L, std::multiplies<>())); say("reduce", std::reduce(b, e)); say("inner", std::inner_product(b, e, b, 0)); say("treduce", std::transform_reduce(b, e, 0, std::plus<>(), [](int q) { return q * 2; }));
    v = a; std::partial_sum(b, e, v.begin()); show("partial_sum", v); std::adjacent_difference(b, e, v.begin()); show("adj_diff", v); std::exclusive_scan(b, e, v.begin(), 100); show("exclusive", v); std::inclusive_scan(b, e, v.begin(), std::plus<>(), 1); show("inclusive", v);
    std::transform_exclusive_scan(b, e, v.begin(), 0, std::plus<>(), odd); show("texcl", v); std::transform_inclusive_scan(b, e, v.begin(), std::plus<>(), [](int q) { return -q; }); show("tincl", v); std::iota(v.begin(), v.end(), -3); show("iota", v);
    say("gcd", std::gcd(12, 18)); say("lcm", std::lcm(4, 6)); say("mid", std::midpoint(2, 7)); say("midd", std::midpoint(1.0, 2.0));

    namespace r = std::ranges; v = a; r::sort(v, {}, [](int q) { return -q; }); show("r::sort", v); say("r::find", r::find(a, 9) - b); say("r::count", r::count_if(a, odd)); say("r::max", r::max(a)); say("r::contains", r::contains(a, 6));
    say("fold_left", r::fold_left(a, 0, std::minus<>())); auto fr = r::fold_right(std::vector<std::string>{"a", "b"}, std::string("z"), std::plus<>()); say("fold_right", fr); say("fold1", *r::fold_left_first(a, std::plus<>())); say("find_last", r::find_last(a, 1).begin() - b); r::iota(v, 5); show("r::iota", v);
    auto cr = r::copy(a, v.begin()); say("r::copy", (cr.in == e) + (cr.out == v.end())); auto rr = r::unique(v); say("r::unique", rr.size()); auto [i1, o1] = r::transform(a, v.begin(), std::negate<>()); say("r::transform", *(o1 - 1)); say("all_of", r::all_of(v, [](int q) { return q < 0; })); struct P { int id; std::string n; }; std::vector<P> ps{{2, "b"}, {1, "a"}}; r::sort(ps, {}, &P::n); say("proj", ps[0].id); say("minp", r::min(ps, {}, &P::id).n); say("eq", r::equal(ps, ps, {}, &P::id, &P::id));
}
