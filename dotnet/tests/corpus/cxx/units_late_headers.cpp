// Functions of a header that a file without that header's own headers, the last, is not to hide names from.
#include "units_late_headers.h"
int b(), c();
int main() { Timer t; return b() + c() + (t.d.count() != 1500); }
