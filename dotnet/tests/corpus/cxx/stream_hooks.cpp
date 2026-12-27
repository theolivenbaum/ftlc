// What the library calls only when something asked for it: exceptions of streams, tied streams, buffers that throw.
#include <exception>
#include <iostream>
#include <sstream>
struct Bad : std::streambuf { int overflow(int) override { throw 5; } };
struct Upper : std::streambuf {
  std::streambuf* to;
  Upper(std::streambuf* t) : to(t) {}
  int overflow(int c) override { return to->sputc(c >= 'a' && c <= 'z' ? c - 32 : c); }
};
int main() {
  std::istringstream in("12 x");
  int k = 0;
  in >> k;
  in.exceptions(std::ios::failbit);
  try { in >> k; } catch (const std::ios_base::failure&) { std::cout << "failure " << k << '\n'; }
  Bad bad;
  std::ostream o(&bad);
  o << "text";
  std::cout << o.bad() << '\n';
  o.clear();
  o.exceptions(std::ios::badbit);
  try { o << "text"; } catch (int v) { std::cout << "int " << v << '\n'; }
  Upper up(std::cout.rdbuf());
  std::ostream u(&up);
  u << "upper " << 12 << std::endl;
  std::streambuf* was = std::cout.rdbuf(&up);
  std::cout << "through cout\n";
  std::cout.rdbuf(was);
  std::cerr.tie(nullptr);
  std::cout << (std::cin.tie() == &std::cout) << '\n';
}
