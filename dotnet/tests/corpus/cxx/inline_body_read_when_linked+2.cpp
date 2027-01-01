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
int& Counter::at(int i) { return a[i]; }
const int& Counter::at(int i) const { return a[i]; }
int Counter::limit = 4;
int Counter::run() { int k = 0; while (!full()) { at(1)++; k++; } return k + n; }
Counter::~Counter() { printf("~Counter %d\n", n); }
Source::~Source() = default;
Array::~Array() = default;
int Array::get() const { return n; }
