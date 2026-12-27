// The names of types: substitutions, the library's inner namespace, nested classes, function types.
#include <cstdio>
#include <string>
#include <vector>
#include <list>
#include <map>
#include <memory>
#include <functional>
#include <typeinfo>
#include <sstream>
#include <set>
#include <tuple>
struct U { struct V {}; }; template <class T, int N> struct Q {}; namespace a::b { template <class> struct R {}; enum class E { x }; }
#define P(...) puts(typeid(__VA_ARGS__).name())
int main() { P(std::string); P(std::vector<std::string>); P(std::map<std::string, std::vector<int>>); P(std::list<int>); P(std::unique_ptr<U::V>); P(std::function<void(const std::string&, int*)>); P(std::stringstream); P(Q<std::string, 3>); P(a::b::R<a::b::E>); P(std::pair<std::string, std::string>); P(std::tuple<int, char, U>); P(std::set<std::string>*); P(std::string (*)(std::string, const std::string&)); P(std::allocator<int>); P(std::shared_ptr<a::b::R<int>>); P(std::vector<std::allocator<char>>); }
