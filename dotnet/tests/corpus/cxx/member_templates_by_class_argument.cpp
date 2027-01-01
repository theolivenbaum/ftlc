// Member templates that an argument of the class around tells apart.
#include <cstdio>
#include <type_traits>
template<class T, bool D> struct St {
  ~St() { ex<T>(); }
  template<class U> void ex(std::enable_if_t<D, U>* = nullptr) { puts("on"); }
  template<class U> void ex(std::enable_if_t<!D, U>* = nullptr) { puts("off"); }
};

template<class T> struct Conv {
  template<class U> static int pick(std::enable_if_t<std::is_same_v<T, U>, U>) { return 1; }
  template<class U> static int pick(std::enable_if_t<!std::is_same_v<T, U>, U>) { return 2; }
  template<class U> static std::enable_if_t<(sizeof(T) > sizeof(U)), int> wide(U) { return 3; }
  template<class U> static std::enable_if_t<(sizeof(T) <= sizeof(U)), int> wide(U) { return 4; }
};
int main() {
  { St<int, true> a; }
  St<int, false> b;
  printf("%d %d %d %d\n", Conv<int>::pick<int>(1), Conv<int>::pick<long>(1), Conv<int>::wide('c'), Conv<int>::wide(1.0));
}
