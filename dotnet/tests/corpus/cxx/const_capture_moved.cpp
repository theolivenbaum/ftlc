#include <functional>
#include <cstdio>
#include <string>
struct SM { const char* a = "z"; bool m = false; };
struct R { SM s[2]; const SM n; const SM& at(int i) const { return i < 2 ? s[i] : n; } SM t; const SM& bt(int i) const { return i < 2 ? s[i] : t; } };
using F = std::function<std::string(std::string)>;
std::function<std::string(std::string&)> wrap(const F& func, int k) { return std::function<std::string(std::string&)>([func](std::string& v) { v = func(v); return std::string{}; }); }
std::function<std::string(std::string&)> wrap2(const F func) { return [func](std::string& v) { v = func(v); return std::string{}; }; }
int main() { R r; printf("%s%s\n", r.at(3).a, r.bt(3).a); std::string s = "x"; wrap([](std::string q) { return q + "!"; }, 1)(s); wrap2([](std::string q) { return q + "?"; })(s); puts(s.c_str()); }
