// Operators of strings of other characters, and of classes derived from strings, with literals, pointers and arrays.
#include <string>
#include <cstdio>
#include <type_traits>
struct D : std::string { using std::string::string; };
int main(){ std::wstring w = L"ab";
  const wchar_t* p = L"ab"; wchar_t a[] = L"ab";
 printf("%d\n", w == L"ab"); printf("%d\n", w == p); printf("%d\n", w == a); printf("%d\n", std::basic_string<wchar_t>(L"ab") == L"ab");
 printf("%zu\n", (w + L'c' + L"de" + w).size());
 std::u16string u = u"xy"; printf("%d %d %zu\n", u == u"xy", u"xz" > u, (u + u'c').size()); std::u8string v = u8"xy"; printf("%d\n", v == u8"xy");
 D d("q"); printf("%d %d %zu\n", d == "q", d == std::string("q"), (d + 'c' + d).size()); char b[9] = "q"; printf("%d %d\n", d == b, b == d); const std::string c = "k"; printf("%d %d\n", c == "k", std::string("k") == c); }
