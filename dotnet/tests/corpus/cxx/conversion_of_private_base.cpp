// The conversion function of a private base is no conversion for others; the class itself has it.
#include <cstdio>
#include <type_traits>
template <class F> struct Act { int n; };
struct Pub { operator int() const { return 1; } operator Act<int>() const { return {1}; } };
struct Priv : private Pub { int in() const { const Priv& p = *this; return p; } };
struct Mid : Pub {};
template <class A> struct One { template <class F> operator Act<F>() && { return {2}; } };
template <class A, class B> struct Two : private One<B> {
    template <class F, std::enable_if_t<std::is_same_v<A, F>, int> = 0> operator Act<F>() && { return {3}; }
};
int main()
{
    printf("%d %d %d\n", std::is_convertible_v<Priv, int>, std::is_convertible_v<Mid, int>, std::is_convertible_v<Priv, Act<int>>);
    printf("%d %d\n", std::is_convertible_v<Two<int, int>, Act<int>>, std::is_convertible_v<Two<int, int>, Act<long>>);
    printf("%d %d %d\n", Priv().in(), (int)Mid(), Act<int>(Two<int, int>()).n);
}
