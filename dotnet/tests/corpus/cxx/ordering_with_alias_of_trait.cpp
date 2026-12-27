#include <iterator>
#include <type_traits>
#include <cstdio>
struct app { int* p; };
template <class T> struct buf {};
template <class T> using bapp = std::conditional_t<std::is_same<T, char>::value, app, std::back_insert_iterator<buf<T>>>;
template <class T, class O> constexpr T* tp(O, size_t) { return nullptr; }
template <class T> T* tp(bapp<T> it, size_t n) { static T x[4]{'q'}; return x; }
int main() { if (auto p = tp<char>(app{}, 3)) puts(p); int i; printf("%d\n", tp<char>(&i, 3) == nullptr); }
