// A class with list<T> and unique_ptr<T>: this file only declares T, and the one that defines it has the functions.
#include "units_incomplete.h"
#include <cstdio>
int use();
int count(const Holder& h) { return h.n(); }
int main() { printf("%d\n", use()); }
