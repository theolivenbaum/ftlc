// An alias over a pack in a function type, Act<void(Arg<P>...)>: also where a template is tried for it.
#include <cstdio>
#include <type_traits>
template <class F> struct Act { int n; };
template <class T> using Arg = std::conditional_t<std::is_scalar_v<T>, T, const T&>;
template <class T> using Ref = const T&;
template <class... P> int f(P...) { Act<void(Ref<P>...)> x{4}; return x.n + sizeof...(P); }
template <class... P, class Q = Act<void(Arg<P>...)>> int g(Act<int(P...)>) { return std::is_same_v<Q, Act<void(bool, const Act<int>&)>>; }
template <class... P> int g(...) { return 7; }
int main() { printf("%d %d %d\n", f(), f(1, 2L), g(Act<int(bool, Act<int>)>())); }
