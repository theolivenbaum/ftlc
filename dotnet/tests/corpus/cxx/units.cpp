#include "units.h"
int main() { counter++; next(); tnext<int>(); S<int>::inc(); S<int>::k++; C::z++; C c; c.m(); vt<int>++; lam()(); b();
 printf("a %d %d %d %d %d %d %d %d %d\n", counter, next(), tnext<int>(), S<int>::inc(), S<int>::k, C::z, c.m(), vt<int>, lam()());
 try { other(c); } catch (const Err& e) { printf("caught %s\n", e.what()); }
 D d; try { other(d); } catch (std::exception& e) { printf("caught2 %s\n", e.what()); }
 for (auto& s : names("x")) puts(s.c_str());
 printf("%d %d %d %d\n", n::shared, n::over(1), n::over(1.5), tb() == typeid(S<int>)); puts(glob.n); }
