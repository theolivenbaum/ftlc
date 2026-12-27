#pragma once
#include <cstdio>
#include <string>
#include <vector>
#include <typeinfo>
#include <stdexcept>
struct Loud { const char* n; Loud(const char* n):n(n){ printf("Loud %s\n", n);} ~Loud(){ printf("~Loud %s\n", n);} };
inline int counter = 5;
inline Loud loud("inline");
inline int next() { static int n = 0; return ++n; }
template<class T> int tnext() { static int n = 0; return ++n; }
template<class T> struct S { static int s; static inline int k = 1; static int inc() { return ++s; } };
template<class T> int S<T>::s = 10;
struct C { static inline int z = 3; int m() { static int q = 0; return ++q; } virtual ~C() {} virtual int v() { return 1; } };
struct D : C { int v() override; };
template<class T> inline T vt = T(7);
struct Err : std::runtime_error { using std::runtime_error::runtime_error; };
inline auto lam() { return []{ static int l = 0; return ++l; }; }
void b(); int other(const C&); std::vector<std::string> names(std::string);
namespace n { extern int shared; int over(int); int over(double); }
const std::type_info& tb();
extern Loud glob;
