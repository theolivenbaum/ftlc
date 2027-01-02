#include "part.h"
int give(Box& b) { std::unique_ptr<Part>& q = b.p; return q && q.get() == &*b.p ? 1 : 0; }
