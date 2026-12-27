#include <stdexcept>
#include <map>
#include <set>
#include <unordered_map>
#include <unordered_set>
#include <string>
#include <cstdio>
int main() {
  std::map<int, std::string> m{{3, "c"}, {1, "a"}}; m[2] = "b"; m.insert({4, "d"}); m.emplace(5, "e"); m.erase(3);
  for (auto& [k, v] : m) printf("%d=%s ", k, v.c_str()); printf("%zu %d\n", m.size(), (int)m.count(3));
  auto it = m.find(4); if (it != m.end()) printf("%s\n", it->second.c_str()); it = m.lower_bound(2); printf("%d\n", it->first);
  std::set<std::string> s{"x", "y", "a"}; s.insert("b"); for (const auto& x : s) printf("%s ", x.c_str()); printf("%d\n", s.contains("y"));
  std::unordered_map<std::string, int> u; for (int i = 0; i < 100; i++) u["k" + std::to_string(i % 10)] += i; int t = 0; for (auto& p : u) t += p.second; printf("%zu %d %d\n", u.size(), t, u.at("k3"));
  std::unordered_set<int> us{1, 2, 3, 2, 1}; printf("%zu %d\n", us.size(), (int)us.count(2)); std::multimap<int, int> mm; mm.insert({1, 2}); mm.insert({1, 3}); printf("%zu\n", mm.count(1));
  try { u.at("nope"); } catch (const std::out_of_range& e) { printf("oor\n"); }
  std::multiset<int> ms{3, 1, 3}; for (int x : ms) printf("%d ", x); printf("\n");
}
