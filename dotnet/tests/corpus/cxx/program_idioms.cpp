// Type erasure, detection, tuples, literals, bit-fields, structured bindings.
#include <cstdio>
#include <cstring>
#include <new>
#include <type_traits>
#include <utility>
#include <tuple>
#include <string_view>
// type-erased small function, tuple tricks, CRTP, policy, tag dispatch, SFINAE
template <class> class Fn; template <class R, class... A> class Fn<R(A...)> { alignas(16) unsigned char b[32]; struct VT { R (*call)(void*, A&&...); void (*mv)(void*, void*); void (*del)(void*); }; const VT* v = nullptr;
  template <class F> static constexpr VT vt{[](void* p, A&&... a) -> R { return (*static_cast<F*>(p))(std::forward<A>(a)...); }, [](void* d, void* s) { ::new (d) F(std::move(*static_cast<F*>(s))); static_cast<F*>(s)->~F(); }, [](void* p) { static_cast<F*>(p)->~F(); }}; public: Fn() = default;
  template <class F, class = std::enable_if_t<!std::is_same_v<std::decay_t<F>, Fn>>> Fn(F&& f) : v(&vt<std::decay_t<F>>) { static_assert(sizeof(std::decay_t<F>) <= 32); ::new (b) std::decay_t<F>(std::forward<F>(f)); } Fn(Fn&& o) noexcept : v(std::exchange(o.v, nullptr)) { if (v) v->mv(b, o.b); } ~Fn() { if (v) v->del(b); } R operator()(A... a) { return v->call(b, std::forward<A>(a)...); } explicit operator bool() const { return v; } };
template <class T, class = void> struct has_size : std::false_type {}; template <class T> struct has_size<T, std::void_t<decltype(std::declval<T>().size())>> : std::true_type {};
template <std::size_t... I, class T> constexpr int sum(std::index_sequence<I...>, const T& t) { return (0 + ... + std::get<I>(t)); }
template <class... T> constexpr int total(const std::tuple<T...>& t) { return sum(std::index_sequence_for<T...>{}, t); } static_assert(total(std::tuple{1, 2L, 'c'}) == 102);
template <class D> struct Eq { friend bool operator!=(const D& a, const D& b) { return !(a == b); } }; struct P : Eq<P> { int x; P(int x) : x(x) {} bool operator==(const P& o) const { return x == o.x; } };
template <int N> struct Fib { enum { v = Fib<N - 1>::v + Fib<N - 2>::v }; }; template <> struct Fib<1> { enum { v = 1 }; }; template <> struct Fib<0> { enum { v = 0 }; };
template <std::size_t N> struct Str { char s[N]; constexpr Str(const char (&a)[N]) { for (std::size_t i = 0; i < N; i++) s[i] = a[i]; } }; template <Str S> struct Named { static constexpr std::string_view name = S.s; }; template <Str S> constexpr auto operator""_n() { return Named<S>{}; }
constexpr unsigned long long operator""_kb(unsigned long long x) { return x * 1024; } enum class Color : unsigned char { R = 1, G, B }; constexpr Color operator|(Color a, Color b) { return Color(std::to_underlying(a) | std::to_underlying(b)); }
struct Bits { unsigned a : 3, b : 5; int : 0; signed c : 4; }; union U { float f; unsigned u; };
int main() { int calls = 0; { Fn<int(int, const char*)> f = [&calls, k = std::string_view("abc")](int n, const char* s) { calls++; return n + (int)k.size() + (int)std::strlen(s); }; auto g = std::move(f); printf("%d %d %d\n", g(1, "xy"), 0, (bool)f); }
  printf("%d%d %d %d %d\n", has_size<std::string_view>::value, has_size<int>::value, P(1) != P(2), Fib<20>::v, (int)(Color::R | Color::B)); auto n = "hello"_n; printf("%.*s %llu\n", (int)n.name.size(), n.name.data(), 4_kb); Bits b{5, 17, -3}; b.a += 5; printf("%u %u %d %zu\n", b.a, b.b, b.c, sizeof b); U u{1.0f}; printf("%x\n", u.u);
  int arr[] = {3, 1, 2}; auto [x, y, z] = arr; auto& [p, q, r] = arr; p = 9; printf("%d%d%d %d\n", x, y, z, arr[0]); if (auto [it, ok] = std::pair{5, true}; ok) printf("%d\n", it); goto end; end: switch (int k = calls; k) { case 1: { printf("one "); [[fallthrough]]; } case 2: puts("two"); break; default: puts("?"); } 
  return 0; }
