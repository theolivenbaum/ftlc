// Nothing in this program catches; what it throws ends it, what is not thrown costs nothing.
#include <cstdio>
#include <vector>
#include <string>
#include <exception>
#include <cstdlib>
struct T { ~T() { puts("not reached"); } };
int main() {
  std::set_terminate([] { puts("terminated"); fflush(stdout); _Exit(0); });
  std::vector<std::string> v{"a", "b"}; v.insert(v.begin(), std::string(40, 'c'));
  for (auto& s : v) puts(s.c_str());
  puts(v.at(2).c_str());
  T t;
  puts(v.at(3).c_str());
}
