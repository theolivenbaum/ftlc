#include <filesystem>
#include <iostream>
int main() { std::filesystem::path p(std::u8string_view(u8"a/b")); std::wstring_view w = L"c\u00e9"; std::u16string_view h = u"z"; p /= std::filesystem::path(w); p /= h; p += std::u8string_view(u8"!"); std::cout << p << p.string().size() << "\n"; p = std::u32string_view(U"n"); std::cout << p << "\n"; }
