#include "units_incomplete.h"
#include <cstdio>
struct Later { int a; ~Later() { if (a) printf("~%d\n", a); } };
Holder::Holder() : one(new Later{7}) {}
Holder::~Holder() {}
void Holder::set(std::list<Later> l) { all = l; }
int count(const Holder& h);
int use() { Holder h; { std::list<Later> l; l.push_back(Later{0}); l.push_back(Later{0}); h.set(l); } return count(h); }
