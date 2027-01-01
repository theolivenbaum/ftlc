// 'struct node' where a function has the same name: in an alias, in a member function of a class whose field is 'node'.
#include <cstdio>
struct node { long size; int mode; };
int node(const char* p, struct node* n) { n->size = p[0]; n->mode = 1; return 0; }
struct file { long size(); };
long file::size() { using Node = struct node; Node s = Node(); struct node t; if (::node("/", &t)) return -1; return s.size + (t.mode ? 1 : 0); }
struct G { int node; long size() { struct node q; return sizeof q; } };
int main() { printf("%ld %d\n", file().size(), G().size() == sizeof(struct node)); }
