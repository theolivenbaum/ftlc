// Small rules that programs which use much of the library lean on.
#include <cstdio>
#include <functional>
#include <memory>
#include <optional>
#include <string>
#include <type_traits>
#include <vector>

// Constructors inherited through an alias.
template <class T> struct Base { T t; Base(T t) : t(t) {} Base() : t(7) {} };
struct Derived : Base<int> { using B = Base<int>; using B::B; };
// '<::' is '<' and '::'; names of the program with those of the library.
int global = 1;
struct tm2 { int v; };
std::vector<::tm2> tms{{4}};
// Conversion operators, explicit ones where a cast is written.
struct Number { explicit operator int() const { return 5; } operator std::string() const { return "five"; } };
template <class T> T made(const Number& n) { return T(n); }
template <class T> T braced(const Number& n) { return T{n}; }
struct OnlyBool { explicit operator bool() const { return true; } };
static_assert(!std::is_constructible_v<int*, OnlyBool> && std::is_constructible_v<bool, OnlyBool> && !std::is_convertible_v<OnlyBool, bool>);
// Constants of other character types; an alias that divides.
constexpr char16_t wide = u'\u20ac';
template <class P, int N> using Halves = std::integral_constant<int, P::den / N>;
struct Six { static constexpr int den = 6; };
// A constant with a destructor.
struct Noisy { int n; ~Noisy() { std::printf("~%d\n", n); } };
const Noisy noisy{3};
// A base with a virtual base, made from nothing.
struct Root { int r = 9; };
struct Mid : virtual Root { int m; };
struct Leaf : Mid { int l; };
int root(const Root& r) { return r.r; }
// The hidden friend that is more specialized; noexcept(N) as a pattern.
template <class T> struct Wrap {
  T t;
  template <class U> friend int which(const Wrap&, U) { return 1; }
  friend int which(const Wrap&, int) { return 2; }
};
template <class F> struct Sig;
template <class R, class... A, bool N> struct Sig<R(A...) noexcept(N)> { static constexpr bool nothrow = N; static constexpr int count = sizeof...(A); };
// The requirement after the parameters names them.
auto sum(auto a, auto b) -> decltype(a + b) requires(sizeof(a) == sizeof(b)) { return a + b; }
// Empty packs of a lambda's parameters.
template <class... T> int count(T... t) { return [](T... u) { return int(sizeof...(u)); }(t...); }
// A member template that deduces its class's arguments through a guide.
template <class A, class B> struct Pairing { A a; B b; };
template <class A, class B> Pairing(A, B) -> Pairing<A, B>;
constexpr unsigned long long operator""_kb(unsigned long long n) { return n * 1024; }

int main() {
  Derived d, e(8);
  std::printf("%d %d %d\n", d.t, e.t, ::global + tms<:0:>.v);
  Number n;
  std::printf("%d %d %s %d\n", made<int>(n), braced<int>(n), made<std::string>(n).c_str(), (int)wide);
  std::printf("%d %llu\n", Halves<Six, 2>::value, 4_kb);
  Leaf l{};
  Leaf* p = &l;
  std::printf("%d %d %d\n", l.m + l.l, root(l), static_cast<Root*>(p)->r);
  std::printf("%d %d\n", which(Wrap<int>{1}, 'c'), which(Wrap<int>{1}, 2));
  std::printf("%d %d %d\n", Sig<int(int, char) noexcept>::nothrow, Sig<void()>::nothrow, Sig<int(int, char) noexcept>::count);
  std::printf("%d %d %d\n", sum(1, 2), count(), count(1, 'c'));
  Pairing q{1, 2.5};
  std::printf("%d %.1f\n", q.a, q.b);
  std::string s = "abc";
  std::printf("%c %c\n", *--s.end(), *--std::vector<char>{'x', 'y'}.end());
  std::unique_ptr<int> up(std::make_unique<int>(int(3)));       // not a function
  std::optional<int> o(std::optional<int>(4));
  const int c = 6;
  std::printf("%d %d %d\n", *up, *o, (const int&)c);
  for (int i = 0; i < 2; i++) std::string unused(3, 'x');
}
