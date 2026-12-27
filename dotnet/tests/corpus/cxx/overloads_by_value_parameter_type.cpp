#include <cstdio>
#include <type_traits>
template <class T> struct isp : std::is_integral<T> {};
template <class T, typename std::enable_if<!isp<T>::value, bool>::type = true> int f(const T&) { return 1; }
template <class T, typename std::enable_if<isp<T>::value, bool>::type = true> int f(const T&) { return 2; }
template <class P> struct H { int m = 3; template <class U = P, typename std::enable_if<isp<U>::value>::type* = nullptr> int n(int i) const { return m + i; } template <class U = P, typename std::enable_if<!isp<U>::value>::type* = nullptr> int n(int i) const { return m - i; } };
template <class T, class = std::enable_if_t<sizeof(T) == 4>> int g(T); template <class U, class> int g(U) { return 4; }
#define EIF(...) std::enable_if_t<(__VA_ARGS__), int> = 0
template <class C, class T, class... A, EIF(!isp<T>::value)> void h(C* p, const T&, const A&... a); 
template <class C, class T, class... A, EIF(isp<T>::value)> void h(C* p, const T&, const A&... a);
template <class C> void h(C*) { puts("end"); }
template <class C, class T, class... A, std::enable_if_t<(!isp<T>::value), int>> void h(C* p, const T&, const A&... a) { puts("no"); h(p, a...); }
template <class C, class T, class... A, std::enable_if_t<(isp<T>::value), int>> void h(C* p, const T&, const A&... a) { puts("yes"); h(p, a...); }
int main() { H<int> a; H<double> b; int z = 0; printf("%d %d %d %d %d\n", f(1), f(1.5), a.n(1), b.n(1), g(1)); h(&z, 1, 2.5, 'c'); }
