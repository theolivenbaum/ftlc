// A string constant still converts to char*, with a warning.
#include <cstdio>
#include <string>
#include <type_traits>
struct S { char* name; int v; } table[] = {{"a", 1}, {(char*)"b", 2}, {("c"), 3}};
template <class T> void t(T x) { char* p = "in template"; puts(p); (void)x; }
int main() { puts(table[2].name); t(1); wchar_t* w = L"w"; printf("%d %d\n", (int)w[0], std::is_convertible_v<const char(&)[2], char*>); auto a = "abc"; (void)a; }
