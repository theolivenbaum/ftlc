// Thread-local objects with constructors and destructors: made at first use in each thread, destroyed at its end.
#include <cstdio>
#include <string>
#include <thread>
static int made, gone;
struct T { int id; std::string s = "a string that is not short enough"; T() : id(++made) {} ~T() { gone++; } };
thread_local T t;
int use() { static thread_local T local; local.id += 100; return t.id * 1000 + local.id; }
int main() {
  printf("%d\n", made);
  printf("%d\n", use());
  for (int i = 0; i < 3; i++) { int r = 0; std::thread([&] { use(); r = use(); }).join(); printf("%d made %d gone %d\n", r, made, gone); }
  std::thread([] {}).join();
  printf("made %d gone %d\n", made, gone);
}
