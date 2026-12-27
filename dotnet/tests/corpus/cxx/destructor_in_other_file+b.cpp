#include "destructor_in_other_file.h"
Tracked::Tracked() : v(1) { std::printf("make %d\n", v); }
Tracked::Tracked(int v) : v(v) { std::printf("make %d\n", v); }
Tracked& Tracked::operator=(const Tracked& o) & { std::printf("%d = %d\n", v, o.v); v = o.v; return *this; }
Tracked::~Tracked() { std::printf("drop %d\n", v); }
Derived::Derived(int v) : Tracked(v) {}
Derived::~Derived() { std::printf("derived\n"); }
volatile const int limit = 6;
const int step = 8;
