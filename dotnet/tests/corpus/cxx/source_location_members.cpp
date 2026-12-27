// source_location::current() in default member initializers and default arguments: the function and line of who constructs.
#include <source_location>
#include <cstdio>
struct A { int v; std::source_location at = std::source_location::current(); A(int x) : v(x) {} };
struct G { int v; std::source_location at = std::source_location::current(); };
struct W { std::source_location at; W(std::source_location l = std::source_location::current()) : at(l) {} };
struct H { W w; int k = 1; };
void show(const char* n, const std::source_location& l) { printf("%s %u %s\n", n, l.line(), l.function_name()); }
W f(W w = {}) { return w; }
int main() {
  show("ctor", A(1).at);
  G g{2}; show("aggregate", g.at);
  W w; show("default", w.at);
  show("temporary", W().at);
  show("braces", W{}.at);
  show("argument", f().at);
  auto l = [] { return W{}; };
  show("in a function", f(W()).at);
  W* p = new W; show("new", p->at); delete p;
  printf("%u\n", l().at.line());
}
