#include <sys/stat.h>
#include <cstdio>
struct file { long size(); };
long file::size() { using Stat = struct stat; Stat s = Stat(); struct stat t; if (::stat("/", &t)) return -1; return s.st_size + (S_ISDIR(t.st_mode) ? 1 : 0); }
struct G { int stat; long size() { struct stat q; return sizeof q; } };
int main() { printf("%ld %d\n", file().size(), G().size() == sizeof(struct stat)); }
