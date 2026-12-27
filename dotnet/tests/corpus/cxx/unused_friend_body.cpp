// The body of a friend in a class template is read only when it is used, also where its functions would have an error.
#include <cstdio>
#include <unordered_map>
template <class T> struct Box {
  T t;
  friend int twice(Box& b) { return b.t.nothing(); }
  friend int once(Box& b) { return b.t; }
};
int main() {
  std::unordered_map<int, int> m;
  m.insert(std::make_pair(1, 2));
  std::pair<const int, int> p{3, 4};
  m.insert(p);
  Box<int> b{5};
  std::printf("%d %d %d\n", m[1], m[3], once(b));
}
