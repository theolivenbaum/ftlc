#include <iostream>
#include <unistd.h>
#include <sstream>
#include <iomanip>
#include <fstream>
#include <format>
#include <print>
#include <string>
#include <vector>
struct V { int x, y; friend std::ostream& operator<<(std::ostream& o, const V& v) { return o << '(' << v.x << ", " << v.y << ')'; } };
int main() {
  std::cout << 1 << ' ' << 2.5 << ' ' << true << std::boolalpha << true << ' ' << 'c' << ' ' << V{1, 2} << '\n'; std::cout << std::hex << 255 << std::dec << ' ' << std::setw(6) << std::setfill('0') << 42 << ' ' << std::fixed << std::setprecision(3) << 3.14159 << '\n';
  std::istringstream is("12 abc 3.5\nline two"); int a; std::string s; double d; is >> a >> s >> d; std::cout << a << s << d << '\n'; std::getline(is, s); std::getline(is, s); std::cout << s << '\n'; std::ostringstream os; os << "x=" << 5; std::cout << os.str() << '\n';
  std::cout << std::format("{} {:>5} {:.2f} {:#x} {}", 1, "ab", 2.345, 255, true) << '\n'; std::println("hi {} {:05d}", "there", 42); std::print("{0} {1} {0}\n", 1, 2); std::stringstream ss; ss << "1 2 3"; int t = 0, x; while (ss >> x) t += x; std::cout << t << '\n';
  std::string file = "/tmp/ftlc-lib-io-" + std::to_string(getpid()); { std::ofstream f(file); f << "file " << 7 << '\n'; } std::ifstream f(file); std::getline(f, s); std::remove(file.c_str()); std::cout << s << '\n'; std::cerr << "err\n"; std::cout << std::vector<int>{1, 2}.size() << std::endl;
}
