// Calls of the library that once failed: function<void()> of a lambda, a format string passed on, positions that are a
// literal 0, sorting many pairs, plain C structs.
#include <algorithm>
#include <cstdio>
#include <format>
#include <functional>
#include <iostream>
#include <string>
#include <sys/stat.h>
#include <time.h>
#include <vector>
static void run(const std::function<void()>& f) { f(); }
template <class... A> std::string fmt(std::format_string<A...> s, A&&... a) { return std::format(s, std::forward<A>(a)...); }
int main() {
  int n = 0; run([&] { n += 3; }); run([&] { return n += 4; }); std::cout << n << '\n';
  const char* p = "x"; std::string q = "yy"; std::cout << fmt("a {} {} {}", p, q, 3) << ' ' << std::format("{:>5}|{:<5}|{:05.2f}|{:#x}", 42, "ab", 3.14159, 255) << '\n';
  std::string s = "hello"; s.insert(0, 1, 'x'); s.insert(0, "ab"); s.insert(s.begin(), 'q'); s.insert(s.end(), 3, 'z'); s.insert(s.begin() + 1, {'1', '2'}); std::cout << s << '\n';
  s.erase(0, 1); s.erase(s.begin()); s.erase(s.end() - 1); s.replace(0, 2, "UV"); s.replace(0, 0, "W"); s.replace(s.begin(), s.begin() + 1, 2, 'm'); std::cout << s << '\n';
  std::vector<std::pair<int, int>> v; for (int i = 0; i < 5000; i++) v.push_back({(i * 7919) % 1000 - 500, i});
  std::sort(v.begin(), v.end()); std::cout << std::is_sorted(v.begin(), v.end()) << ' ' << v[0].first << ' ' << v[4999].second << '\n';
  struct stat st; struct timespec a, b; timespec c{}; std::cout << stat("/", &st) << S_ISDIR(st.st_mode); a = c; b = a; std::cout << b.tv_sec << '\n';
}
