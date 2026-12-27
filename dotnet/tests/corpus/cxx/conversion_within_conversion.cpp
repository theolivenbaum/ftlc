// A constructor template whose parameter is a class with a computed argument: "a" does not convert to It<true> through It<false>.
// tsl::robin_map has it: erase(const_iterator) and erase(const key_type&).
#include <cstdio>
#include <string>
#include <type_traits>
template <class K> struct H {
  template <bool C> struct It { friend struct H; typedef int* node;
   private: It(node n) noexcept : p(n) {}
   public: It() noexcept {} template <bool TC = C, typename std::enable_if<TC>::type* = nullptr> It(const It<!TC>& o) noexcept : p(o.p) {}
    int* p; };
  int erase(It<true> i) { return 1; } int erase(const K&) { return 2; }
};
template <bool C> struct J { J(int* p) {} };
int g(J<true>) { return 1; } int g(const std::string&) { return 2; }
int main() { H<std::string> h; printf("%d %d\n", h.erase("a"), g("a")); }
