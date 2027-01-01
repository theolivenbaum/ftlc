#include <cstdio>
struct L { const void* p; constexpr L() : p(nullptr) {} template <class T> explicit L(const T& t); template <class T> T get() const; template <class T> void put(T); };
int main() { int i = 4; L l(i); printf("%d\n", l.get<int>()); l.put(3); }
