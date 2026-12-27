// extern "C" before one declaration only declares: the variable is defined elsewhere, here below and in the C library.
#include <cstdio>
extern "C" int counter;
extern "C" char** environ;
extern "C" int with_value = 3;
extern "C" std::size_t size_too;
extern "C" { int in_block; }
std::size_t size_too = 5;
int read() { return counter + in_block; }
int counter = 41;
int main() { in_block++; std::printf("%d %d %d %d\n", (int)size_too, read(), with_value, environ != nullptr); }
