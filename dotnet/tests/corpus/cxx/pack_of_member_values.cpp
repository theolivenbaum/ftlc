#include <cstdio>
#include <type_traits>
namespace c { namespace d {
template <typename T, typename U = T> struct sw;
struct fn {
  template <class T, class U> struct nt { static constexpr bool value = true; };
  template <typename T, typename U> constexpr auto operator()(T&& t, U&& u) const noexcept(nt<T, U>::value) -> std::enable_if_t<sw<T, U>::value, int> { return 1; }
  template <typename... Ts, typename... Us> constexpr std::enable_if_t<std::conjunction_v<std::bool_constant<sw<Ts, Us>::value>...>, int> operator()(void (*)(Ts...), void (*)(Us...)) const noexcept(std::conjunction_v<nt<Ts, Us>...>) { return 2; }
};
template <typename T, typename U> struct sw { static constexpr bool value = sizeof(T) == sizeof(U); };
} }
template <bool... B> struct and_c { static constexpr bool value = (B && ...); };
template <bool B> using if_c = std::enable_if_t<B>;
struct G { template <class... T, class... U> if_c<and_c<c::d::sw<T, U>::value...>::value> operator()(void (*)(T...), void(*)(U...)) const noexcept(and_c<c::d::sw<T, U>::value...>::value) { puts("g"); } };
int main() { printf("%d\n", c::d::fn()(1, 2)); G()((void (*)(int, char))nullptr, (void (*)(int, bool))nullptr); }
