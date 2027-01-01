// A body of a header that is read after all files looks for '::name' in its own file, not in the last.
#include "units_late_global.h"
#include <cstdio>
int b();
int unused(const Reader* r) { return r != nullptr; }
int main() { std::printf("%d %d\n", b(), unused(nullptr)); }
