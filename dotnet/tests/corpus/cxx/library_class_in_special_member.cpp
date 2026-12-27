// Classes of the library that are first needed while a special member function is made up.
#include <any>
#include <cstdio>
#include <deque>
#include <set>
#include <span>
#include <spanstream>
#include <string>
#include <tuple>
#include <utility>
struct Less { int k; bool operator()(int a, int b) const { return a % k < b % k; } };
struct Holder { std::set<int, Less> s; std::deque<std::any> d; std::tuple<std::any, std::string> t; };
int main() {
  Holder h{std::set<int, Less>(Less{10}), {1, 2}, {3, "x"}};
  Holder i = std::move(h), j = i;
  j.s = {12, 21, 2};
  j.d.emplace_back(std::tuple<std::any>(1));
  const char str[] = "7 8";
  std::ispanstream a(str);
  std::ispanstream b = std::move(a);
  int x, y;
  b >> x >> y;
  std::printf("%zu %zu %zu %s %d %d\n", i.s.size(), j.s.size(), j.d.size(), std::get<1>(j.t).c_str(), x, y);
}
