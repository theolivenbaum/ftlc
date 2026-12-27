#include <cstdio>
template <class A, class B> constexpr bool cv = true;
template <class... Ts> struct P { int n; explicit(!(cv<const Ts&, Ts> && ...)) P(const Ts&... a) : n(sizeof...(a)) {} };
template <class... Ts> struct Q { int n; constexpr Q(); explicit(!(cv<const Ts&, Ts> && ...)) Q(const Ts&... a) noexcept((cv<Ts, Ts> && ...)) requires(sizeof...(Ts) > 0): n(sizeof...(a)) {} };
int main() { P<int, char> p{1, 'a'}; P<int, char> p2 = {1, 'a'}; Q<int, char> q = {1, 'a'}; printf("%d\n", p.n + p2.n + q.n); }
