// A library function whose first use is in a generic lambda or a template's body.
#include <iostream>
#include <iomanip>
#include <string>
#include <variant>
void w(std::ostream& o, const std::variant<int, std::string>& j) { std::visit([&]<class T>(const T& v) { if constexpr (std::is_same_v<T, int>) o << v; else o << std::quoted(v); }, j); }
int main() { w(std::cout, std::string("a")); w(std::cout, 3); }
