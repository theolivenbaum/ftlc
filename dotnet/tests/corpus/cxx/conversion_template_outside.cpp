// Member templates of explicit specializations, and conversions, defined outside; (u64(char(t))) << 8 is no cast.
#include <cstdio>
#include <type_traits>
typedef unsigned long long u64;
namespace n {
struct value { int v; template<class T> explicit operator T() noexcept(false); template<class T> T get(); operator char*() const; };
template<class E> struct res { int k; template<class T> operator T(); template<class T> T at(T); };
template<> struct res<value> { int k; template<class T> explicit operator T() noexcept(false); template<class T> T get(); template<class T, class U> T two(U); operator long() const; int plain(); };
template<class T> inline value::operator T() noexcept(false) { return T(v + 1); }
template<class T> inline T value::get() { return T(v + 2); }
inline value::operator char*() const { return nullptr; }
template<class T> inline res<value>::operator T() noexcept(false) { return T(k + 3); }
template<class T> inline T res<value>::get() { return T(k + 4); }
template<class T, class U> inline T res<value>::two(U u) { return T(k + u); }
inline res<value>::operator long() const { return 77; }
int res<value>::plain() { return k; }
template<class E> template<class T> res<E>::operator T() { return T(k * 2); }
template<class E> template<class T> T res<E>::at(T t) { return T(k * t); }
}
int main() {
  n::value a{1}; n::res<n::value> b{10}; n::res<int> c{20};
  printf("%d %d %d %d\n", int(a), (int)static_cast<char>(a), a.get<int>(), (char*)a == nullptr);
  printf("%d %d %d %ld %d\n", int(b), b.get<int>(), b.two<int>(5), (long)b, b.plain());
  int i = c; printf("%d %d\n", i, c.at(3));
  char t = 'a'; printf("%llu\n", (u64(char(t))) << 8);
  printf("%d\n", (int(t)) | 1);
}
