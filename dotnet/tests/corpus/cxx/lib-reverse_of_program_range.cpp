#include <ranges>
#include <algorithm>
#include <cstdio>
#include <map>
#include <string>
// A class that is a range by its members begin() and end(), whose iterators compare by functions with const arguments.
struct J { int v[3]; struct It { using iterator_category = std::bidirectional_iterator_tag; using value_type = int; using difference_type = std::ptrdiff_t; using pointer = int*; using reference = int&; int* p = nullptr; int& operator*() const { return *p; } It& operator++() { ++p; return *this; } It operator++(int) { It t = *this; ++p; return t; } It& operator--() { --p; return *this; } It operator--(int) { It t = *this; --p; return t; } bool operator==(const It&) const = default; };
 struct RIt { It i; int operator*() const { return 9; } RIt& operator++() { --i; return *this; } bool operator==(const RIt&) const = default; }; RIt rbegin() { return {end()}; } RIt rend() { return {begin()}; }
 It begin() { return {v}; } It end() { return {v + 3}; } It begin() const { return {const_cast<int*>(v)}; } It end() const { return {const_cast<int*>(v) + 3}; } };
int main() { J a{{1, 2, 3}}, b{{3, 2, 1}}; auto r = a | std::views::reverse; printf("%d\n", std::ranges::equal(r, b)); }
struct B { B() { std::map<int, int> m{{1, 2}, {3, 4}}; for (auto [a, b] : m | std::views::reverse) printf("%d ", a * b); std::string s = "abc"; for (char c : s | std::views::reverse) putchar(c); puts(""); } } bb;
