#include <type_traits>
template <class C, template <class...> class M> struct bv { };
template <class T> struct neg : std::bool_constant<!T::value> {};
template <class...> struct conj : std::true_type {};
template <class A, class B> struct ex : std::false_type {};
template <bool B, class T> using en = typename std::enable_if<B, T>::type;
template <class T, class C, template <class...> class M> en<conj<ex<T, int>, neg<ex<T, bv<C, M>>>>::value, T> get(const bv<C, M>&);
template <class T, class C, template <class...> class M> en<conj<ex<T, int>, neg<ex<T, bv<C, M>>>>::value, T> get(const bv<C, M>&) { return 0; }
template <class T, class C, template <class...> class M> en<conj<ex<T, int>, /* c */ neg<
      ex<T, bv<C, M>>>
      >::value, T>
 get(const bv<C, M>& v);
template <class T, class C> en<conj<ex<T, int>, neg<ex<T, C>>>::value, T> g2(const C&);
template <class T, class C> en<conj<ex<T, int>, neg<ex<T, C>>>::value, T> g2(const C&) { return 0; }
template <class...> struct tm;
int main() { return get<int>(bv<int, tm>()) + g2<int>(2); }
