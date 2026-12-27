// Attributes before the statement that an if, else or loop has: a block, an expression, a declaration.
#include <cstdio>
int f(int d, unsigned long n) {
  if (d > 0 && unsigned(d) < n) [[likely]] { return 1; }
  else [[unlikely]] { return 2; }
}
int main() {
  int s = 0;
  for (int i = 0; i < 3; i++) [[likely]] s += i;
  while (s > 1) [[unlikely]] { s--; }
  if (s) [[maybe_unused]] int unused = 3;
  if (s) [[likely]] std::printf("%d %d %d\n", f(1, 2), f(3, 2), s);
}
