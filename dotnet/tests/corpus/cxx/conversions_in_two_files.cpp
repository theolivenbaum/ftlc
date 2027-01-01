// Several conversion functions of a class that two files have: each is a function of its own.
#include <cstdio>
struct Any {
  int v;
  operator bool() const { return v != 0; }
  operator const char*() const { return v ? "text" : "none"; }
  explicit operator double() const { return v / 2.0; }
  template<class T> explicit operator T*() const { static T x; x = T(v + sizeof(T)); return &x; }
};
int other(const Any&);
int main() {
  Any a{7};
  const char* s = a;
  bool b = a;
  printf("%s %d %g %d %ld\n", s, b, double(a), *static_cast<int*>(a), *static_cast<long*>(a));
  printf("%d\n", other(a));
}
