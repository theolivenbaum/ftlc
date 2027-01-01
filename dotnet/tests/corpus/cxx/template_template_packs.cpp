// Packs of template template parameters in partial specializations.
#include <cstdio>
#include <array>
#include <vector>
#include <tuple>
#include <typeinfo>
namespace {
template<typename...> struct TypeList {};
template<typename...Ts> constexpr auto get_wrapper() noexcept -> TypeList<Ts...> { return {}; }
template<template<typename...> class...> struct TemplateTypeList{};
template<template<typename...> class...Cs> constexpr auto get_wrapper() noexcept -> TemplateTypeList<Cs...> { return {}; }
template<typename...> struct append;
template<template<typename...> class, typename...> struct create;
template<typename...> struct rewrap;
template<typename T> struct append<T> { using type = T; };
template< template<typename...> class L1, typename...E1, template<typename...> class L2, typename...E2, typename...Rest>
struct append<L1<E1...>, L2<E2...>, Rest...> { using type = typename append<L1<E1...,E2...>, Rest...>::type; };
template< template<typename...> class Container, template<typename...> class List, typename...elems>
struct rewrap<TemplateTypeList<Container>, List<elems...>> { using type = TypeList<Container<elems...>>; };
template< template<typename...> class Container, template<typename...> class List, class...Elems, typename...Elements>
struct rewrap<TemplateTypeList<Container>, List<Elems...>, Elements...> { using type = typename append<TypeList<Container<Elems...>>, typename rewrap<TemplateTypeList<Container>, Elements...>::type>::type; };
template<template <typename...> class Final, template< typename...> class...Containers, typename...Types>
struct create<Final, TemplateTypeList<Containers...>, TypeList<Types...>> { using type = typename append<Final<>, typename rewrap<TemplateTypeList<Containers>, Types...>::type...>::type; };
template<typename T, size_t S> struct Nttp{};
template<template<typename T, size_t S> class...> struct NList{};
template<template<typename T, size_t S> class...Cs> constexpr auto get_wrapper() noexcept -> NList<Cs...> { return {}; }
template< template<typename T, size_t S> class Container, template<typename T, size_t S> class List, typename T, size_t S>
struct rewrap<NList<Container>, List<T, S>> { using type = TypeList<Container<T, S>>; };
template< template<typename T, size_t S> class Container, template<typename T, size_t S> class List, typename T, size_t S, typename...Elements>
struct rewrap<NList<Container>, List<T, S>, Elements...> { using type = typename append<TypeList<Container<T, S>>, typename rewrap<NList<Container>, Elements...>::type>::type; };
template<template <typename...> class Final, template<typename T, size_t S> class...Containers, typename...Types>
struct create<Final, NList<Containers...>, TypeList<Types...>> { using type = typename append<Final<>, typename rewrap<NList<Containers>, Types...>::type...>::type; };
template<typename T, size_t S> struct Bar { T x[S + 1]; };
// Packs of templates: counted, applied, in the order of specializations, in functions.
template<class T> struct count { static const int v = -1; };
template<template<typename...> class... C> struct count<TemplateTypeList<C...>> { static const int v = sizeof...(C); };
template<template<typename...> class C, template<typename...> class... D> struct count<TemplateTypeList<C, D...>> { static const int v = 100 + sizeof...(D); };
template<template<typename...> class... C> constexpr int sum(TemplateTypeList<C...>) { return (0 + ... + int(sizeof(C<short>))); }
template<class T, template<typename...> class... C> struct Made : C<T>... { static const int n = sizeof...(C); };
template<typename T> struct Foo { T x; };
template<typename... Ts> struct Out { static void go() { int k[] = {(printf("%zu ", sizeof(Ts)), 0)..., 0}; puts(""); (void)k; } };
}
int main() {
  using A = create<Out, decltype(get_wrapper<std::vector, Foo>()), TypeList<TypeList<int>, TypeList<double>>>::type;
  A::go();
  using B = create<Out, decltype(get_wrapper<std::tuple>()), TypeList<TypeList<int>, TypeList<int, double>, TypeList<int, double, char>>>::type;
  B::go();
  using C = create<Out, decltype(get_wrapper<std::array, Bar>()), TypeList<Nttp<int, 9>, Nttp<char, 42>>>::type;
  C::go();
  printf("%d %d %d %d\n", count<int>::v, count<TemplateTypeList<>>::v, count<TemplateTypeList<Foo>>::v, count<TemplateTypeList<Foo, std::tuple, std::vector>>::v);
  printf("%d\n", sum(TemplateTypeList<Foo, std::tuple, std::vector>{}));
  Made<int, Foo, std::vector> m;
  m.x = 4;
  m.push_back(3);
  printf("%d %d %zu\n", m.n, m.x, m.size());
}
