// The library's functions in constant expressions, and consteval constructors that check a string.
#include <algorithm>
#include <array>
#include <cstdio>
#include <string_view>
constexpr std::string_view s = "linux";
static_assert(s.size() == 5 && s[0] == 'l' && s.substr(1, 2) == "in" && s.find('n') == 2 && s.starts_with("li") && s < "macos" && s == "linux");
constexpr std::array<int, 3> q{3, 1, 2};
constexpr int m = std::max({1, 5, 2}) + *std::max_element(q.begin(), q.end());
void too_many_holes();
template <class... A> struct Fmt {
  const char* text; int holes;
  consteval Fmt(const char* s) : text(s), holes(0) { while (*s) if (*s++ == '%') holes++; if (holes != sizeof...(A)) too_many_holes(); }
};
template <class T> struct Same { using type = T; };
template <class... A> void say(typename Same<Fmt<A...>>::type f, A... a) { printf(f.text, a...); printf(" (%d)\n", f.holes); }
int main() { printf("%d\n", m); say("none"); say("%d and %s", 5, "text"); say("%d", 6); }
