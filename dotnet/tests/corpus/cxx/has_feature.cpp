// What __has_feature answers in C++, as libraries ask for it.
#include <cstdio>
#if __has_feature(cxx_strong_enums) && __has_feature(cxx_rvalue_references) && __has_extension(cxx_variadic_templates)
enum class E { a = 5 };
int main() { std::printf("%d\n", (int)E::a); }
#else
int main() { std::puts("no"); }
#endif
