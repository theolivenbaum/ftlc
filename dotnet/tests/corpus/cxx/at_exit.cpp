// The order of destruction: static objects, functions of atexit(), local statics, objects made while the program ends.
#include <cstdio>
#include <cstdlib>
#include <iostream>
#include <map>
#include <string>
#include <vector>
struct N {
  const char* s;
  N(const char* s) : s(s) { std::printf("+%s\n", s); }
  ~N() { std::printf("-%s\n", s); }
};
struct M { std::string a = "a string that is too long for the object itself"; std::vector<N> v; };
N a("a");
std::string only_memory(100, 'x');
std::map<std::string, std::vector<int>> also{{"k", {1, 2}}};
M with;
struct Late { ~Late() { static N l("late"); std::puts("~Late"); } } late;
struct Reg { Reg() { std::atexit([] { std::puts("registered by a constructor"); }); } ~Reg() { std::puts("~Reg"); } } reg;
N b("b");
N& local() { static N x("local"); return x; }
struct Out { ~Out() { std::cout << "cout still works " << only_memory.size() << also["k"].size() << std::endl; } } out;
int main() {
  with.v.reserve(1);
  with.v.emplace_back("in a vector");
  std::atexit([] { std::puts("first"); });
  local();
  std::atexit([] { std::puts("second"); static N y("in a handler"); std::atexit([] { std::puts("from a handler"); }); });
  std::cout << "end of main\n";
}
