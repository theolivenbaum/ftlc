#include <unordered_map>
#include <type_traits>
#include <cstdio>
enum class ty { a, custom };
template <class T, class C> struct mtc { static constexpr ty value = std::is_class_v<T> ? ty::custom : ty::a; };
template <class C, class O, class T, class X = int> constexpr auto write(O o, const T& v) -> std::enable_if_t<std::is_class<T>::value && !std::is_same<T, C>::value && sizeof(T) == 1, O> { return o + 1; }
template <class C, class O, class T, class X = int> constexpr auto write(O o, const T& v) -> std::enable_if_t<mtc<T, X>::value == ty::custom && sizeof(T) != 1, O> { return o + 2; }
template <class C, class O, class T, class X = int> constexpr auto write(O o, const T& v) -> typename std::enable_if<mtc<T, X>::value != ty::custom, O>::type { return o + 3; }
struct A {}; struct B { int x; };
namespace nn { struct K { int k; }; template <class T> struct Q { T t; }; }
struct K2 { int k; };
namespace std { template <> struct hash<nn::K> { size_t operator()(const nn::K& k) const { return k.k; } }; template <> struct hash<K2> { size_t operator()(const K2& k) const { return k.k + 1; } }; template <class T> struct hash<nn::Q<T>> { size_t operator()(const nn::Q<T>& k) const { return k.t + 2; } }; }
int main() { printf("%d %d %d\n", write<char>(1, A()), write<char>(1, B()), write<char>(1, 5)); printf("%zu %zu %zu\n", std::hash<nn::K>()({4}), std::hash<K2>()({4}), std::hash<nn::Q<int>>()({4})); }
