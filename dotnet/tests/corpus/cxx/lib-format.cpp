// std::format and std::print: every presentation type, width, fill, chrono, ranges by hand, user formatters.
#include <chrono>
#include <cstdint>
#include <format>
#include <iostream>
#include <iterator>
#include <limits>
#include <list>
#include <print>
#include <string>
#include <vector>

struct Point { int x, y; };
template <> struct std::formatter<Point> {
    char style = 'p';
    constexpr auto parse(std::format_parse_context& c) {
        auto it = c.begin();
        if (it != c.end() && (*it == 'p' || *it == 'b')) style = *it++;
        if (it != c.end() && *it != '}') throw std::format_error("bad style");
        return it;
    }
    auto format(const Point& p, std::format_context& c) const {
        return style == 'p' ? std::format_to(c.out(), "({}, {})", p.x, p.y) : std::format_to(c.out(), "[{}|{}]", p.x, p.y);
    }
};
enum class Level { Low, High };
template <> struct std::formatter<Level> : std::formatter<std::string_view> {
    auto format(Level l, auto& c) const { return std::formatter<std::string_view>::format(l == Level::Low ? "low" : "high", c); }
};
template <class T> struct Box { T v; };
template <class T> struct std::formatter<Box<T>> : std::formatter<T> {
    template <class C> auto format(const Box<T>& b, C& c) const { auto o = c.out(); *o++ = '<'; c.advance_to(o); o = std::formatter<T>::format(b.v, c); *o++ = '>'; return o; }
};
template <class... A> std::string log(std::format_string<A...> f, A&&... a) { return "log: " + std::format(f, std::forward<A>(a)...); }

int main() {
    std::cout << std::format("{} {} {}\n", 1, "two", 3.0);
    std::cout << std::format("{1} {0} {1}\n", 'a', true);
    std::cout << std::format("{{}} {:}\n", std::string("str"));
    std::cout << std::format("[{:5}] [{:<5}] [{:>5}] [{:^5}] [{:05}] [{:+}] [{: }]\n", 42, 42, 42, 42, 42, 42, 42);
    std::cout << std::format("[{:*^9}] [{:->9}] [{:_<9}]\n", "mid", "right", "left");
    std::cout << std::format("{:d} {:x} {:X} {:o} {:b} {:B} {:#x} {:#X} {:#o} {:#b} {:c}\n", 255, 255, 255, 255, 5, 5, 255, 255, 8, 5, 65);
    std::cout << std::format("{:#010x} {:+#o} {:>+8d} {:08.3f}\n", -255, 8, 7, -3.14159);
    std::cout << std::format("{} {} {} {}\n", INT64_MIN, UINT64_MAX, (signed char)-5, (unsigned short)65535);
    std::cout << std::format("{} {:.3} {:.3f} {:e} {:.2E} {:g} {:G} {:a} {:.10g}\n", 0.1, 3.14159, 2.0 / 3, 12345.678, 0.00012, 1e20, 1e-10, 1.5, 1.0 / 3);
    std::cout << std::format("{} {} {} {:#} {:#.0f}\n", 1e100, 1.0f / 3, -0.0, 1.0, 3.0);
    double inf = std::numeric_limits<double>::infinity();
    std::cout << std::format("{} {:F} {:+} {:06} {:<6}|\n", inf, -inf, inf, inf, std::numeric_limits<double>::quiet_NaN());
    std::cout << std::format("{:.3} [{:10.2}] [{:>{}}] [{:.{}f}] [{:{}.{}f}]\n", "abcdef", "xyz", "w", 6, 2.71828, 2, 3.14159, 9, 3);
    std::cout << std::format("[{0:>{1}}] [{0:.{2}}]\n", "dyn", 8, 2);
    std::cout << std::format("{} {:s} {:d} {:>6}\n", true, false, true, false);
    std::cout << std::format("{} {:p}\n", (void*)nullptr, nullptr);
    std::cout << std::format("[{:4}] [{:>4}] [{:^4}]\n", "\u00e9", "\u4e2d", "\U0001F600");
    std::cout << std::format("{} {:b} {:>4b}\n", Point{1, 2}, Point{3, 4}, 2);
    std::cout << std::format("[{:>6}] [{:*<6}] {} {:.2f}\n", Level::Low, Level::High, Box<int>{4}, Box<double>{2.5});
    std::cout << log("{}-{}", 1, "x") << '\n';
    std::cout << std::format("{:.3Lf} {:L} {:Ld}\n", 1234.5, 1234567, 1000);

    std::string s;
    std::format_to(std::back_inserter(s), "{}/{}", 1, 2);
    char buf[8];
    auto r = std::format_to_n(buf, sizeof buf, "{}", "a long string");
    std::list<char> l;
    std::format_to(std::back_inserter(l), "{:03}", 7);
    std::cout << s << ' ' << std::string_view(buf, r.out) << ' ' << r.size << ' ' << std::formatted_size("{:10}", 1) << ' ' << l.size() << '\n';
    int n = 5; std::string who = "me";
    std::cout << std::vformat("{} {:>4} {}\n", std::make_format_args(n, n, who));
    for (const char* bad : {"{", "}", "{:d}", "{1}", "{:.f}", "{:10000000000}", "{0} {}"}) {
        try { std::string x = std::vformat(bad, std::make_format_args(who)); std::cout << "ok " << x << '\n'; }
        catch (const std::format_error&) { std::cout << "error for " << bad << '\n'; }
    }
    std::wstring w = std::format(L"{} {:>5} {:#x}", 1, L"w", 255);
    std::cout << w.size() << '\n';

    using namespace std::chrono;
    using namespace std::chrono_literals;
    auto day = sys_days{2024y / February / 29};
    auto t = day + 13h + 4min + 5s + 678ms;
    std::cout << std::format("{:%Y-%m-%d %H:%M:%S} {:%F %T} {:%d.%m.%y %I:%M %p} {}\n", t, floor<seconds>(t), t, day);
    std::cout << std::format("{:%A %a %B %b %j %U %W %V %G %u %w %C %e %D %R %r}\n", floor<seconds>(t));
    std::cout << std::format("{} {} {} {} {}\n", 5s, 1500ms, 3h, duration<double>(2.5), duration<int, std::ratio<3>>(4));
    std::cout << std::format("{:%Q%q} {:%H:%M:%S} {:>8} {:%j}\n", 42us, 3725s, 5min, 49h);
    std::cout << std::format("{} {} {} {} {}\n", 2024y, March, 5d, Tuesday, 2024y / 3 / 5);
    std::cout << std::format("{} {} {} {}\n", 2024y / March, March / 5, Friday[2], 2024y / March / Friday[last]);
    std::cout << std::format("{} {}\n", hh_mm_ss{3661s}, hh_mm_ss{-90min});
    std::cout << t << ' ' << day << ' ' << 7ms << '\n';

    std::print("{} {}\n", "print", 1);
    std::println("{:>8}", "println");
    std::println(stdout, "{}", Point{9, 8});
    std::print(std::cout, "{}\n", 2.5);
}
