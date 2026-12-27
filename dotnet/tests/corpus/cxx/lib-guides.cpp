// Class template argument deduction for the library's templates.
#include <array>
#include <atomic>
#include <complex>
#include <deque>
#include <forward_list>
#include <functional>
#include <iostream>
#include <list>
#include <map>
#include <memory>
#include <mutex>
#include <optional>
#include <queue>
#include <ranges>
#include <regex>
#include <set>
#include <shared_mutex>
#include <span>
#include <stack>
#include <string>
#include <string_view>
#include <thread>
#include <tuple>
#include <typeinfo>
#include <unordered_map>
#include <unordered_set>
#include <valarray>
#include <vector>
template <class T, class U> constexpr bool is = std::is_same_v<T, U>;
#define IS(e, ...) static_assert(is<decltype(e), __VA_ARGS__>)
int twice(int x) { return 2 * x; }
struct Base { virtual ~Base() = default; }; struct Der : Base {};
int main() {
    int raw[]{3, 1, 2}; std::string s = "text"; auto cmp = [](int a, int b) { return a > b; }; auto hash = [](int x) { return std::size_t(x); };
    std::array a{1, 2, 3}; IS(a, std::array<int, 3>); std::vector v{1, 2}; IS(v, std::vector<int>); std::vector v2(3, 'x'); IS(v2, std::vector<char>); std::vector v3(raw, raw + 3); IS(v3, std::vector<int>); std::vector v4(v); IS(v4, std::vector<int>); std::vector v5{v}; IS(v5, std::vector<int>); std::vector v6{v, v}; IS(v6, std::vector<std::vector<int>>); std::vector v7(s.begin(), s.end()); IS(v7, std::vector<char>); std::vector v8{std::string("a")}; IS(v8, std::vector<std::string>);
    std::deque d{1.5}; IS(d, std::deque<double>); std::deque d2(2, 7); IS(d2, std::deque<int>); std::list l{1, 2}; IS(l, std::list<int>); std::list l2(l.begin(), l.end()); IS(l2, std::list<int>); std::forward_list f{1}; IS(f, std::forward_list<int>);
    std::set st{3, 1}; IS(st, std::set<int>); std::set st2({3, 1}, cmp); IS(st2, std::set<int, decltype(cmp)>); std::set st3(raw, raw + 3); IS(st3, std::set<int>); std::multiset ms{1, 1}; IS(ms, std::multiset<int>); std::map m{std::pair{1, 'a'}, std::pair{2, 'b'}}; IS(m, std::map<int, char>); std::map m2(m.begin(), m.end()); IS(m2, std::map<int, char>); std::multimap mm{std::pair{1, 1}}; IS(mm, std::multimap<int, int>);
    std::unordered_map um{std::pair{1, 2.0}}; IS(um, std::unordered_map<int, double>); std::unordered_set us{1, 2}; IS(us, std::unordered_set<int>); std::unordered_set us2({1}, 8, hash); IS(us2, std::unordered_set<int, decltype(hash)>); std::stack sk(d); IS(sk, std::stack<double, std::deque<double>>); std::queue q(l); IS(q, std::queue<int, std::list<int>>); std::priority_queue pq(cmp, v); IS(pq, std::priority_queue<int, std::vector<int>, decltype(cmp)>); std::priority_queue pq2(raw, raw + 3); IS(pq2, std::priority_queue<int>);
    std::pair p{1, "x"}; IS(p, std::pair<int, const char*>); std::tuple t{1, 'c', s}; IS(t, std::tuple<int, char, std::string>); std::tuple t2(p); IS(t2, std::tuple<int, const char*>); std::optional o{5}; IS(o, std::optional<int>); std::optional o2(o); IS(o2, std::optional<int>); std::string_view sv(s); std::basic_string_view bs("lit"); IS(bs, std::string_view); std::basic_string str(L"wide"); IS(str, std::wstring); std::basic_string str2(sv); IS(str2, std::string);
    std::unique_ptr<Der> up(new Der); std::shared_ptr sp(std::move(up)); IS(sp, std::shared_ptr<Der>); std::weak_ptr wp(sp); IS(wp, std::weak_ptr<Der>); std::shared_ptr sp2(wp); IS(sp2, std::shared_ptr<Der>); int n = 0; std::reference_wrapper r(n); IS(r, std::reference_wrapper<int>); std::function fn(twice); IS(fn, std::function<int(int)>); std::function fl = [](double x, int) { return x; }; IS(fl, std::function<double(double, int)>);
    std::mutex mu; std::shared_mutex sm; { std::lock_guard g(mu); IS(g, std::lock_guard<std::mutex>); std::shared_lock sl(sm); IS(sl, std::shared_lock<std::shared_mutex>); } { std::unique_lock ul(mu); IS(ul, std::unique_lock<std::mutex>); } { std::scoped_lock sc(mu, sm); IS(sc, std::scoped_lock<std::mutex, std::shared_mutex>); } std::atomic at(5); IS(at, std::atomic<int>);
    std::complex c(1.0f, 2.0f); IS(c, std::complex<float>); std::valarray va{1, 2}; IS(va, std::valarray<int>); std::span sn(raw); IS(sn, std::span<int, 3>); std::span sn2(v); IS(sn2, std::span<int>); std::span sn3(raw, 2); IS(sn3, std::span<int>); std::ranges::subrange sr(v.begin(), v.end()); IS(sr, std::ranges::subrange<std::vector<int>::iterator>); std::ranges::iota_view iv(1, 4); IS(iv, std::ranges::iota_view<int, int>); std::ranges::take_view tv(v, 1); IS(tv, std::ranges::take_view<std::ranges::ref_view<std::vector<int>>>);
    std::reverse_iterator ri(v.end()); IS(ri, std::reverse_iterator<std::vector<int>::iterator>); std::move_iterator mi(v.begin()); IS(mi, std::move_iterator<std::vector<int>::iterator>); std::back_insert_iterator bi(v); IS(bi, std::back_insert_iterator<std::vector<int>>); std::basic_regex re("a+"); IS(re, std::regex); std::integer_sequence<int, 1, 2> is_; std::less<> le; (void)is_, (void)le;
    std::cout << a.size() + v.size() + v2.size() + v3.size() + st.size() + st2.size() + m.size() + um.size() << *st2.begin() << sk.top() << q.front() << pq.top() << pq2.top() << *o << str2 << fn(4) << at << c << sn.size() << sr.size() << tv.size() << *ri << std::regex_match("aa", re) << '\n';
}
