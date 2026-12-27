#include <cstdio>
#include <type_traits>
#include <utility>
// In an unevaluated operand nothing is copied into a call's ellipsis, and a returned class need not be complete.
struct N { N(const N&) = delete; };
struct Incomplete;
Incomplete make(...);
template <class T> std::false_type has(...);
template <class T> auto has(int, T& t) -> decltype(t.f(), std::true_type());
int main() {
    printf("%d %d\n", (int)decltype(has<N>(0, std::declval<N&>()))::value, (int)std::is_same_v<decltype(has<N>(std::declval<N&>())), std::false_type>);
    printf("%d\n", (int)std::is_same_v<decltype(make(std::declval<N&>())), Incomplete>);
}
