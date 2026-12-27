// A literal format is read by the compiler: each way to write each type, and where the text goes.
#include <format>
#include <print>
#include <iostream>
#include <string>
#include <iterator>
#include <cstdint>
int main() {
  std::string s = "str"; std::string_view v = "view"; const char* c = "cstr"; char arr[8] = "arr"; const std::string cs = "const";
  int i = -42; unsigned u = 42; long long l = -1234567890123; unsigned long long ul = ~0ull; short sh = -7; unsigned char uc = 200; signed char sc = -5; bool b = true; char ch = 'x';
  float f = 1.1f; double d = 3.14159; long double ld = 2.5L; void* p = (void*)0x1234;
  std::println("{} {} {} {} {}", s, v, c, arr, cs);
  std::println("{} {} {} {} {} {} {} {} {}", i, u, l, ul, sh, uc, sc, b, ch);
  std::println("{} {} {} {} {}", f, d, ld, p, nullptr);
  std::println("[{:10}] [{:<10}] [{:>10}] [{:^10}] [{:*^10}] [{:.2}] [{:é>6}]", s, v, c, arr, cs, s, s);
  std::println("[{:10}] [{:<10}] [{:+}] [{:#x}] [{:#010x}] [{:b}] [{:#o}] [{:X}] [{: d}]", i, u, i, u, u, u, u, l, u);
  std::println("[{:d}] [{:x}] [{:5}] [{:<5}] [{:c}] [{:#b}] [{:05d}]", ch, ch, ch, b, ch, ch, ch);
  std::println("[{:s}] [{:7}] [{:>7}]", b, b, false);
  std::println("[{:.3f}] [{:10.2e}] [{:+g}] [{:a}] [{:010.3f}] [{:G}] [{:#.0f}] [{:<8}] [{:08}]", d, d, f, d, d, d, d, f, f);
  std::println("[{:.3f}] [{:10}] [{:+}]", ld, ld, ld);
  std::println("[{:p}] [{:12}] [{:<12}]", p, p, p);
  std::println("{1} {0} {1}", 1, "two"); std::println("{{}} {{{}}}", 5); std::println(""); std::print("no newline"); std::println("");
  std::println(stdout, "to file {}", 3); std::print(std::cout, "os {} ", 1.5); std::println(std::cout, "x"); std::cout.flush();
  std::string o; std::format_to(std::back_inserter(o), "{}-{}", 1, "b"); char buf[20]; char* e = std::format_to(buf, "{:04}", 7); *e = 0;
  auto r = std::format_to_n(buf + 5, 3, "{}{}", 12, 34567); *r.out = 0;
  std::println("{} {} {} {}", o, buf, buf + 5, r.size);
  std::println("{} {}", std::formatted_size("{:5}|{}", 1, "abc"), std::format("{:>{}}", 7, 5)); std::fflush(stdout);
  std::cout << std::format("{} {} {}\n", s, "q", ch) << std::format("plain") << std::endl;
  std::string big = std::format("{:>300}", "x"); std::println("{}", big.size() + std::format("{}{}", big, big).size());
  enum { E1 = 3 }; std::println("{} {} {}", (int)E1, 1 ? 2 : 3L, i++ + 1); std::println("{}", i);
  std::println("{} {}", true ? "yes" : "no", std::string("temp") + "!");
  std::println("{} {}", INT64_MIN, (std::int8_t)-128);
  std::println("extra {}", 1, 2);
}
