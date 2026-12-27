#include <type_traits>
#include <cstdio>
#include <utility>
template <class T> struct has : std::true_type {};
template <class T> constexpr bool hasc() { return true; }
struct un {}; struct unc {};
struct M {
  template <class T, class U = std::remove_cvref_t<T>> struct formattable : std::bool_constant<hasc<U>() || (has<U>::value && !std::is_const<std::remove_reference_t<T>>::value)> {};
  template <class T, std::enable_if_t<formattable<T>::value, int> = 0> constexpr auto do_map(T&& v) -> T& { return static_cast<T&>(v); }
  template <class T, std::enable_if_t<!formattable<T>::value, int> = 0> constexpr auto do_map(T&&) -> unc { return {}; }
  template <class T, class U = std::remove_cvref_t<T>, std::enable_if_t<std::is_class<U>::value && !std::is_same<U, un>::value && has<U>::value, int> = 0>
  constexpr auto map(T&& v) -> decltype(this->do_map(std::forward<T>(v))) { return do_map(std::forward<T>(v)); }
  auto map(...) -> un { return {}; }
};
struct S { int k = 3; };
int main() { S s; const S c; printf("%d %d %d\n", M().map(s).k, M().map(c).k, M().map(S()).k); }
