// R(A...) as a template argument when A is empty is a type; a literal operator template that takes a class.
#include <cstdio>
#include <functional>
#include <string_view>
template <class> struct Task;
template <class R, class... A> struct Task<R(A...)> { std::function<R(A...)> f; };
template <unsigned long N> struct Str { char s[N]; constexpr Str(const char (&a)[N]) { for (unsigned long i = 0; i < N; i++) s[i] = a[i]; } };
template <Str S> struct Named { static constexpr std::string_view name = S.s; };
template <Str S> constexpr auto operator""_n() { return Named<S>{}; }
int main() {
    Task<int()> t{[] { return 3; }}; Task<int(int)> u{[](int x) { return x; }}; Task<void()> v{[] { puts("void"); }};
    v.f();
    printf("%d %s\n", t.f() + u.f(4), "hello"_n.name.data());
}
