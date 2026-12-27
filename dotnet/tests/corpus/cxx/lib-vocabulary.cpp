// optional, variant, any, tuple, pair, bitset, charconv, move_only_function, source_location, bit, compare, string_view.
#include <any>
#include <bit>
#include <bitset>
#include <charconv>
#include <compare>
#include <functional>
#include <iostream>
#include <limits>
#include <memory>
#include <optional>
#include <source_location>
#include <string>
#include <string_view>
#include <tuple>
#include <typeindex>
#include <utility>
#include <variant>
#include <vector>
using namespace std::literals;
struct Loud { bool operator<(const Loud& o) const { return v < o.v; } static inline int live = 0; int v; Loud(int x) : v(x) { ++live; } Loud(const Loud& o) : v(o.v) { ++live; } Loud(Loud&& o) noexcept : v(std::exchange(o.v, -1)) { ++live; } Loud& operator=(const Loud&) = default; ~Loud() { --live; } };
struct Circle { double r; }; struct Square { double s; }; struct Rect { double w, h; }; using Shape = std::variant<Circle, Square, Rect>;
template <class... F> struct overloaded : F... { using F::operator()...; };
enum class Err { Empty, Bad };
int line(std::source_location l = std::source_location::current()) { return l.line(); }
struct V { int a, b; auto operator<=>(const V&) const = default; };

int main() {
    { std::optional<Loud> o; std::cout << o.has_value() << !o << o.value_or(3).v; o = Loud(4); o.emplace(5); auto p = o; std::cout << o->v << (*p).v << Loud::live; auto q = std::move(o); std::cout << o->v << q->v; o.reset(); std::cout << o.has_value() << (o < q) << (o == std::nullopt); try { o.value(); } catch (const std::bad_optional_access&) { std::cout << "empty"; } std::cout << '\n';
      std::optional<int> a = 5, b; std::cout << a.and_then([](int x) { return x > 3 ? std::optional(x * 2) : std::nullopt; }).value() << a.transform([](int x) { return std::to_string(x) + "!"; }).value() << b.or_else([] { return std::optional(1); }).value() << (a > b) << (a == 5) << std::make_optional<std::string>(3, 'z').value(); std::swap(a, b); std::cout << a.has_value() << *b << '\n'; }
    std::cout << Loud::live << '\n';
    { std::vector<Shape> s{Circle{1}, Square{2}, Rect{2, 3}}; for (auto& x : s) std::cout << std::visit(overloaded{[](const Circle& c) { return c.r * 3; }, [](const Square& q) { return q.s * q.s; }, [](const Rect& r) { return r.w * r.h; }}, x) << ' ' << x.index() << ' '; std::cout << std::holds_alternative<Circle>(s[0]) << (std::get_if<Rect>(&s[0]) == nullptr) << std::get<2>(s[2]).h; try { std::get<Circle>(s[1]); } catch (const std::bad_variant_access& e) { std::cout << "bad"; } s[0].emplace<Rect>(1, 9); std::cout << std::get<Rect>(s[0]).h << std::variant_size_v<Shape> << '\n';
      std::variant<int, std::string, std::monostate> v = "text", w = 3; std::cout << v.index() << (w < v) << (v == v); v.swap(w); std::cout << std::get<int>(v) << std::visit([](auto&&... z) { return sizeof...(z); }, v, w) << std::visit<long>([](auto& x) { if constexpr (requires { x.size(); }) return x.size(); else return 0; }, w); v = std::monostate{}; std::cout << v.index() << v.valueless_by_exception() << '\n'; }
    { std::any a = 1; std::cout << std::any_cast<int>(a) << (a.type() == typeid(int)); a = "str"s; std::cout << std::any_cast<std::string&>(a) << (std::any_cast<int>(&a) == nullptr); try { std::any_cast<double>(a); } catch (const std::bad_any_cast&) { std::cout << "nocast"; } a.emplace<std::vector<int>>({1, 2, 3}); auto b = a; a.reset(); std::cout << a.has_value() << std::any_cast<std::vector<int>>(b).size() << std::any_cast<Loud>(std::make_any<Loud>(6)).v << '\n'; }
    { auto t = std::make_tuple(1, "two"s, 3.5); auto& [a, b, c] = t; a = 10; std::cout << std::get<0>(t) << std::get<std::string>(t) << std::tuple_size_v<decltype(t)>; int x; double y; std::tie(x, std::ignore, y) = t; std::cout << x << y << std::get<3>(std::tuple_cat(t, std::pair(7, 8))) << std::apply([](auto... z) { return sizeof...(z); }, t) << std::make_from_tuple<std::string>(std::tuple(3, 'q')) << (std::tuple(1, 2) < std::tuple(1, 3)) << '\n'; std::pair p(1, "x"s), q = std::make_pair(1, "y"s); std::cout << (p < q) << std::get<1>(p) << std::pair<int, std::string>(std::piecewise_construct, std::tuple(5), std::tuple(2, 'w')).second; std::swap(p, q); std::cout << p.second << std::exchange(p.first, 8) << p.first << std::as_const(p).first << std::cmp_less(-1, 1u) << std::in_range<signed char>(300) << std::to_underlying(Err::Bad) << '\n'; }
    { std::bitset<10> b("1011"), c(6); std::cout << b << ' ' << b.count() << b.any() << b.all() << b.none() << b[0] << b.test(2) << ' ' << (b & c) << (b ^ c).to_ulong() << (~b).count() << (b << 2) << (b >> 1).to_string('.', '#') << b.set(9).flip(0).reset(1) << b.size() << (b == c); try { b.test(10); } catch (const std::out_of_range&) { std::cout << "range"; } std::cout << '\n'; }
    { char buf[64]; auto to = [&](auto... a) { auto r = std::to_chars(buf, buf + 64, a...); return std::string_view(buf, r.ptr); }; std::cout << to(-123) << ' '; std::cout << to(255, 16) << ' ' << std::endl; std::cout << to(0.1) << ' '; std::cout << to(1e300) << ' '; std::cout << to(3.14159, std::chars_format::fixed, 2) << ' '; std::cout << to(1234.5, std::chars_format::scientific) << ' '; std::cout << to(1.0f / 3) << ' '; std::cout << to(2.5, std::chars_format::hex) << ' '; std::cout << to(5e-324) << ' ' << (std::to_chars(buf, buf + 1, 100).ec == std::errc::value_too_large);
      double d; auto s = "3.25e2xyz"sv; auto r = std::from_chars(s.data(), s.data() + s.size(), d); unsigned u; auto r2 = std::from_chars(s.data() + 4, s.data() + 5, u, 16); std::cout << ' ' << d << *r.ptr << u << (r2.ec == std::errc()) << (std::from_chars(s.data() + 6, s.data() + 9, u).ec == std::errc::invalid_argument) << '\n'; }
    { std::move_only_function<int(int)> f = [p = std::make_unique<int>(5)](int x) { return *p + x; }; auto g = std::move(f); std::cout << g(1) << !f; std::move_only_function<int() const noexcept> h = [] noexcept { return 2; }; std::cout << h(); std::function<int(int, int)> add = std::plus<>(), none; std::cout << add(2, 3) << !none; try { none(1, 2); } catch (const std::bad_function_call&) { std::cout << "nofn"; } std::cout << std::bind(add, std::placeholders::_1, 10)(1) << std::invoke(&V::b, V{1, 2}) << std::mem_fn(&V::a)(V{3, 4}) << std::bind_front(add, 1)(1) << std::not_fn(std::less<>())(1, 2); int n = 1; std::reference_wrapper r = n; r.get() = 4; std::cout << n << std::ref(n) + 1 << std::hash<int>()(7) << (std::hash<std::string>()("a") == std::hash<std::string_view>()("a")) << '\n'; }
    { auto l = std::source_location::current(); std::cout << (l.line() == line()) << l.function_name()[0] << std::string_view(l.file_name()).ends_with(".cpp") << '\n'; std::cout << (std::type_index(typeid(int)) == typeid(int)) << (std::type_index(typeid(int)) == typeid(long)) << '\n'; }
    std::cout << std::popcount(0xffu) << std::countl_zero(1u) << std::countr_zero(8u) << std::countl_one(0xf0000000u) << std::bit_ceil(5u) << std::bit_floor(5u) << std::bit_width(5u) << std::has_single_bit(4u) << std::rotl(1u, 31) << std::rotr(1u, 1) << std::byteswap(0x1234) << std::bit_cast<unsigned>(1.0f) << (std::endian::native == std::endian::little) << '\n';
    std::cout << (V{1, 2} < V{1, 3}) << (V{1, 2} == V{1, 2}) << ((1.0 <=> std::numeric_limits<double>::quiet_NaN()) == std::partial_ordering::unordered) << std::is_eq(1 <=> 1) << (std::strong_order(1, 2) < 0) << (std::compare_three_way()("a"sv, "b"sv) < 0) << std::is_same_v<std::common_comparison_category_t<std::strong_ordering, std::partial_ordering>, std::partial_ordering> << '\n';
    auto sv = "  the string view "sv; std::cout << sv.find("string") << sv.rfind(' ') << sv.find_first_not_of(' ') << sv.find_last_of("aeiou") << sv.substr(2, 3) << sv.starts_with("  ") << sv.contains("view") << (sv.compare("a") < 0) << sv.front() << "x"sv.back() << '\n'; sv.remove_prefix(2); sv.remove_suffix(1); std::cout << '[' << sv << ']' << sv.size() << '\n';
}
