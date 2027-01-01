#include <cstdio>
struct L { const void* p; constexpr L() : p(nullptr) {} template <class T> explicit L(const T& t); template <class T> T get() const; template <class T> void put(T); };
template <class T> L::L(const T& t) : p(&t) {} template <class T> auto L::get() const -> T { return *(const T*)p; } template <class T> void L::put(T t) { printf("%d\n", (int)t); }
template L::L(const int&); template auto L::get<int>() const -> int; template void L::put(int);
