#include <string>
#include <string_view>
#include <iostream>
#include <vector>
#include <map>
#include <algorithm>
int main() {
  std::string s = "hello"; s += ", world"; std::cout << s << ' ' << s.size() << '\n';
  std::map<std::string, int> m; for (auto w : {"a", "b", "a", "c", "a"}) m[w]++;
  for (auto& [k, v] : m) std::cout << k << "=" << v << ' '; std::cout << std::endl;
  std::vector<int> v{5, 2, 8, 1}; std::sort(v.begin(), v.end()); for (int x : v) std::cout << x << ' '; std::cout << '\n';
  std::string_view sv = s; std::cout << sv.substr(7) << ' ' << s.find("world") << '\n';
}
