// What an inline function needs that only another file calls; a destructor defaulted outside of its class, in another file.
#include <cstdio>
struct Counter {
  Counter(int n) : n(n) {}
  ~Counter();
  bool full() const { return at(1) > limit; }
  int run();
  int& at(int i);
  const int& at(int i) const;
  static int limit;
  int n, a[2] = {1, 2};
};
struct Source { virtual ~Source(); virtual int get() const = 0; };
struct Array : Source { Array(int n) : n(n) {} ~Array() override; int get() const override; Counter c{1}; int n; };
int main() {
  Counter c(3);
  printf("%d\n", c.run());
  Array a(4);
  const Source& s = a;
  printf("%d\n", s.get());
  Source* p = new Array(5);
  delete p;
}
