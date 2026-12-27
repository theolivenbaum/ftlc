#include <cstdio>
#include <initializer_list>
struct S { int v; S(int v = 1) : v(v) {} ~S() { v = -1; } }; struct M { int a; mutable int b; };
inline int next() { static int n = 10; return n++; }
extern const int ea; extern const S es; extern const int& er; extern thread_local const int et; extern const M em;
inline const int ia = next(); inline const S is(next());
template <class T> struct H { static const int a; static const S s; static inline const int b = next(); };
template <class T> const int H<T>::a = next() + sizeof(T); template <class T> const S H<T>::s(next());
template <class T> const int tv = next();
extern template struct H<char>;
int other();
