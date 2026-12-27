#pragma once
#include <cstdio>
#include <thread>
#include <typeinfo>
#include <functional>
#include <map>
struct T { int v; T(int v):v(v){} ~T(){ printf("~T%d\n", v);} };
extern thread_local T tl; extern thread_local int ti; int side();
template<class F> int call(F f) { static int n = 0; n++; f(); return n; }
inline int both() { auto l = []{}; return call(l); }
inline int two() { return call([]{}) * 100 + call([]{}); }
inline auto local() { struct L { int g() { static int k = 0; return ++k; } }; return L{}; }
namespace { struct Anon { int x = 1; }; int priv = 5; }
template<class T> const char* nm() { static int c = 0; ++c; return c == 1 ? "first" : "again"; }
extern "C" int cppfun(int);
struct Reg { static std::map<int,int>& all() { static std::map<int,int> m; return m; } Reg(int k) { all()[k]++; } };
template<int N> struct Auto { static Reg r; Auto() { (void)&r; } }; template<int N> Reg Auto<N>::r(N);
struct Base { virtual ~Base(); virtual int id() const = 0; static Base* make(int); }; 
template<class T> struct Holder { static T* inst; static T& get() { if (!inst) inst = new T(); return *inst; } }; template<class T> T* Holder<T>::inst = nullptr;
enum class Col { R, G }; std::function<int(int)> adder(int); const char* cname(Col); constexpr int K = 4; extern const int EK;
template<class T> int exp1(T); extern template int exp1<int>(int);
