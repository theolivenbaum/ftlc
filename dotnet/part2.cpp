#include "part.h"
#include <cstdio>
struct Part { int n = 7; ~Part() { printf("gone %d\n", n); } };
Box::Box() : p(new Part) {}
Box::~Box() = default;
int use(Box& b) { Hold<Part> h{new Part{3}}; return b.p->n; }
