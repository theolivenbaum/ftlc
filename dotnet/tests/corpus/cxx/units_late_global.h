#pragma once
namespace conf { extern int level; int twice(int); }
struct Reader { int get() const { return ::conf::level + ::conf::twice(4); } };
