#include "units.h"
Loud glob("glob");
void b() { counter++; next(); tnext<int>(); S<int>::inc(); S<int>::k++; C::z++; C c; c.m(); vt<int>++; lam()();
 printf("b %d %d %d %d %d %d %d %d %d\n", counter, next(), tnext<int>(), S<int>::inc(), S<int>::k, C::z, c.m(), vt<int>, lam()()); }
int D::v() { return 42; }
int other(const C& c) { if (dynamic_cast<const D*>(&c)) throw Err("D " + std::to_string(const_cast<C&>(c).v())); throw Err("C"); }
std::vector<std::string> names(std::string s) { return {s, s + "y"}; }
namespace n { int shared = 9; int over(int) { return 1; } int over(double) { return 2; } }
const std::type_info& tb() { return typeid(S<int>); }
