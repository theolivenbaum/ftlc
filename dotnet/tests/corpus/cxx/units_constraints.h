template <class T> struct V { static constexpr bool small = sizeof(T) < 4; T t; int how;
  V(T t) : t(t), how(0) {}
  V(const V& o) requires(small) : t(o.t), how(1) {}
  V(const V& o) requires(!small) : t(o.t), how(2) {}
  int f() requires(small) { return 10; }
  int f() requires(!small) { return 20; }
  template <class U> requires(sizeof(U) == 1) int g(U) { return 1; }
  template <class U> requires(sizeof(U) == 4) int g(U) { return 4; }
};
template <class T> requires(sizeof(T) == 1) int h(T) { return 1; }
template <class T> requires(sizeof(T) != 1) int h(T) { return 2; }
int other();
