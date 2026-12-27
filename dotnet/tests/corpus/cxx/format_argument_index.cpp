// Indexes of format arguments past the end, also those that are negative or wrap around as a long.
#include <cstdio>
#include <format>
#include <stdexcept>
#include <string>
#include <vector>
struct P { int at; };
template <> struct std::formatter<P> {
  size_t n = 0;
  constexpr auto parse(std::format_parse_context& c) { return c.begin(); }
  auto format(const P& p, std::format_context& c) const { return std::format_to(c.out(), "{}{}", bool(c.arg(size_t(p.at))), bool(c.arg(1))); }
};
template <class F> void t(F f) {
  try { f(); std::puts("ok"); } catch (const std::length_error&) { std::puts("length"); } catch (const std::bad_alloc&) { std::puts("alloc"); } catch (const std::format_error&) { std::puts("format"); } catch (const std::out_of_range&) { std::puts("range"); }
}
int main() {
  int a = 1, b = 2;
  auto s = std::make_format_args(a, b);
  std::format_args args = s;
  for (size_t i : {size_t(0), size_t(1), size_t(2), size_t(-1), ~size_t(0) / 2 + 1, ~size_t(0) / 2 + 2}) std::printf("%d", bool(args.get(i)));
  P p{-1}, q{0};
  std::printf(" %s %s\n", std::vformat("{}{}", std::make_format_args(p, a)).c_str(), std::vformat("{}{}", std::make_format_args(q, a)).c_str());
  for (const char* f : {"{18446744073709551617}", "{9223372036854775808}", "{4294967297}", "{:{18446744073709551617}}", "{0:{4294967297}}", "{2}", "{1}"})
    t([&] { std::puts(std::vformat(f, args).c_str()); });
  t([] { std::vector<int> v; v.reserve(size_t(-1)); });
  t([] { std::vector<int> v; v.resize(size_t(-1)); });
  t([] { std::vector<char> v(3); v.reserve(~size_t(0) / 2 + 1); });
  t([] { std::string v; v.reserve(size_t(-1)); });
  t([] { std::string v; v.resize(size_t(-1)); });
  t([] { std::string v("abc"); v.insert(size_t(-1), "x"); });
  t([] { std::string v("abc"); v.erase(size_t(-1)); });
  t([] { std::string v("abc"); (void)v.at(size_t(-1)); });
  t([] { std::vector<int> v(3); (void)v.at(size_t(-1)); });
  t([] { std::string v("abc"); v.append(size_t(-1), 'x'); });
  t([] { std::vector<int> v(3); v.assign(size_t(-1), 1); });
}
