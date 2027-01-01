// What a template's body sees is what stands before its definition, not before its first declaration.
#include <cstdio>
#include <string>
template <class T> struct P;
template <class T> struct P<T*>;
template <class T> void q(const T& v);
template <class T> void show(const T&) { puts("any"); }
void show(const std::string& s) { puts(s.c_str()); }
void show(int) { puts("int"); }
template <class T> struct P { static void print(const T& v) { show(v); } struct In { void f(const T& v) { show(v); } }; void m(const T&); };
template <class T> struct P<T*> { static void print(const T& v) { show(v); } };
template <class T> void q(const T& v) { show(v); }
template <class T> void P<T>::m(const T& v) { show(v); }
void show(long) { puts("too late"); }
int main() { P<std::string>::print("a"); P<int>::print(1); P<std::string*>::print("b"); q(std::string("c")); q(2); P<int>::In().f(3); P<long>::print(1); q(1L); P<int>().m(1); P<long>().m(1); }
