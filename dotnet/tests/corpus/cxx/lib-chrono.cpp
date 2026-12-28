// <chrono>: durations, time points, the calendar, rounding, clocks that go forward.
#include <chrono>
#include <compare>
#include <iostream>
#include <sstream>
#include <thread>
using namespace std::chrono;
using namespace std::chrono_literals;

template <class D> constexpr auto weeks_in(D d) { return duration_cast<weeks>(d).count(); }

int main() {
    static_assert(1h == 60min && 1min == 60s && 1s == 1000ms && 1ms == 1000us && 1us == 1000ns);
    static_assert(weeks_in(15 * 24h) == 2);
    static_assert(floor<seconds>(-1500ms) == -2s && ceil<seconds>(-1500ms) == -1s && round<seconds>(2500ms) == 2s && round<seconds>(3500ms) == 4s && abs(-3s) == 3s);
    auto d = 2h + 30min;
    std::cout << d.count() << ' ' << duration_cast<hours>(d).count() << ' ' << duration<double, std::ratio<3600>>(d).count() << '\n';
    d += 5min; d -= 1h; d *= 2; d /= 3; d %= 60min;
    std::cout << d.count() << ' ' << (d++).count() << ' ' << (--d).count() << ' ' << (-d).count() << ' ' << 7s / 2s << ' ' << (7s % 2s).count() << ' ' << (1.5 * 2s).count() << '\n';
    std::cout << (1s < 1001ms) << (1min <=> 59s > 0) << (duration<double>(0.5) == 500ms) << '\n';
    std::cout << std::is_same_v<std::common_type_t<seconds, milliseconds>, milliseconds> << duration_values<int>::max() << ' ' << (seconds::min() < seconds::zero()) << treat_as_floating_point_v<double> << '\n';

    constexpr year_month_day birthday = 1990y / November / 23d;
    static_assert(birthday.ok() && birthday.year() == 1990y && birthday.month() == November && birthday.day() == 23d);
    sys_days sd = birthday;
    std::cout << sd.time_since_epoch().count() << ' ' << weekday{sd}.iso_encoding() << ' ' << weekday{sd}.c_encoding() << '\n';
    std::cout << (2023y).is_leap() << (2024y).is_leap() << (1900y).is_leap() << (2000y).is_leap() << (2023y / 2 / 29).ok() << (2024y / 2 / 29).ok() << '\n';
    auto end = 2024y / January / 31 + months{1};
    std::cout << end << ' ' << end.ok() << ' ' << year_month_day{end.year() / end.month() / last} << ' ' << 2024y / 1 / 31 + years{1} << '\n';
    for (year_month ym = 2023y / November; ym < 2024y / March; ym += months{1}) {
        year_month_day_last l = ym / last;
        std::cout << ym << ' ' << unsigned(l.day()) << ' ' << weekday{sys_days{ym / 1}} << ' ' << year_month_day{ym / Monday[1]} << ' ' << year_month_day{sys_days{ym / Friday[last]}} << '\n';
    }
    std::cout << (December + months{2}) << ' ' << (January - December).count() << ' ' << (Sunday - Monday).count() << ' ' << (Saturday + days{2}) << ' ' << (sys_days{2024y / 12 / 25} - sys_days{2024y / 7 / 4}).count() << '\n';
    year_month_weekday ymw{sys_days{2024y / July / 4}};
    std::cout << ymw << ' ' << ymw.index() << ' ' << (month_day{February / 29}).ok() << ' ' << month_day_last{February / last} << '\n';
    std::cout << (2024y / 5 / 1 < 2024y / 5 / 2) << (2024y / 5 / 1 <=> 2023y / 5 / 1 == std::strong_ordering::greater) << (weekday{7} == Sunday) << '\n';

    sys_time<milliseconds> tp = sys_days{2001y / September / 9} + 1h + 46min + 40s + 123ms;
    std::cout << tp.time_since_epoch().count() << ' ' << system_clock::to_time_t(tp) << '\n';
    auto dp = floor<days>(tp);
    hh_mm_ss time{tp - dp};
    std::cout << year_month_day{dp} << ' ' << time.hours().count() << ':' << time.minutes().count() << ':' << time.seconds().count() << '.' << time.subseconds().count() << ' ' << time << '\n';
    std::cout << make12(15h).count() << is_am(3h) << is_pm(15h) << make24(3h, true).count() << '\n';
    local_days ld = local_days{2024y / 1 / 1}; local_seconds ls = ld + 5h;
    std::cout << ls << ' ' << sys_days{ld.time_since_epoch()} << '\n';
    auto a = steady_clock::now();
    std::this_thread::sleep_for(2ms);
    auto b = steady_clock::now();
    std::cout << (b - a >= 2ms) << (b - a < 10s) << (system_clock::now() > sys_days{2024y / 1 / 1}) << (high_resolution_clock::now().time_since_epoch().count() != 0) << steady_clock::is_steady << '\n';
    std::cout << clock_cast<utc_clock>(sys_days{2020y / 1 / 1}).time_since_epoch().count() - sys_seconds{sys_days{2020y / 1 / 1}}.time_since_epoch().count() << '\n';
}
