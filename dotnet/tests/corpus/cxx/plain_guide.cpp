// A deduction guide that is no template.
#include <chrono>
#include <cstdio>
#include <iostream>
#include <string>
template <class T> struct Box {
  T v;
  Box(T v) : v(v) {}
  Box() : v() {}
};
Box() -> Box<long>;
Box(const char*) -> Box<std::string>;
Box(int, int) -> Box<double>;
int main() {
  Box a;
  Box b("text");
  Box c(3);
  static_assert(std::is_same_v<decltype(a), Box<long>>);
  static_assert(std::is_same_v<decltype(b), Box<std::string>>);
  static_assert(std::is_same_v<decltype(c), Box<int>>);
  std::cout << b.v << c.v << ' ' << std::chrono::seconds(4) << std::endl;
}
