// The operators of std::string deduce their parameters: nothing that converts to a string or a pointer is an operand.
#include <string>
#include <string_view>
#include <type_traits>
#include <utility>
#include <cstdio>
template<class T, class U, class=void> struct lt : std::false_type{}; template<class T,class U> struct lt<T,U,std::void_t<decltype(std::declval<T>() < std::declval<U>())>> : std::true_type{};
template<class T, class=void> struct lt0 : std::false_type{}; template<class T> struct lt0<T,std::void_t<decltype(std::declval<T>() < 0)>> : std::true_type{};
template<class T, class=void> struct eq0 : std::false_type{}; template<class T> struct eq0<T,std::void_t<decltype(std::declval<T>() == 0)>> : std::true_type{};
template<class T, class=void> struct ne0 : std::false_type{}; template<class T> struct ne0<T,std::void_t<decltype(std::declval<T>() != 0)>> : std::true_type{};
template<class T, class=void> struct r0 : std::false_type{}; template<class T> struct r0<T,std::void_t<decltype(0 == std::declval<T>())>> : std::true_type{};
template<class T, class=void> struct pl : std::false_type{}; template<class T> struct pl<T,std::void_t<decltype(std::declval<T>() + 0)>> : std::true_type{};
template<class T, class=void> struct lp : std::false_type{}; template<class T> struct lp<T,std::void_t<decltype(0+std::declval<T>())>> : std::true_type{};
template<class T, class=void> struct en : std::false_type{}; template<class T> struct en<T,std::void_t<decltype(std::declval<T>() == nullptr)>> : std::true_type{};
struct ToS { operator std::string() const { return "q"; } };
struct ToC { operator const char*() const { return "q"; } };
int main() {
  printf("%d%d%d%d%d%d%d\n", lt0<std::string>::value, eq0<std::string>::value, ne0<std::string>::value, r0<std::string>::value, pl<std::string>::value, lp<std::string>::value, en<std::string>::value);
  printf("%d%d%d%d%d%d\n", lt0<std::wstring>::value, eq0<std::wstring>::value, ne0<std::wstring>::value, r0<std::wstring>::value, pl<std::wstring>::value, en<std::wstring>::value);
  printf("%d%d%d%d\n", lt0<std::string_view>::value, eq0<std::string_view>::value, ne0<std::string_view>::value, r0<std::string_view>::value);
  printf("%d%d%d%d\n", lt<std::string, const char*>::value, lt<std::string, std::string_view>::value, lt<std::string, ToS>::value, lt<std::string, ToC>::value);
  std::string a = "ab"; printf("%d%d%d%d%d\n", a == "ab", "ab" == a, a < "b", "b" > a, a != "c"); printf("%s\n", (a + "x" + 'y' + a + std::string("z")).c_str()); printf("%s\n", ("p" + a + 'c').c_str()); 
}
