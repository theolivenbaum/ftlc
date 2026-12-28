// A class whose members are all defined in another file: constructors, operators, and the destructor, which has a type of its own.
#include "destructor_in_other_file.h"
struct Holder { Tracked t; Tracked u{7}; };
int main() {
    { Tracked a; Tracked b(3); b = a; }
    Tracked(4);
    { Tracked* p = new Derived(5); delete p; }
    Holder* h = new Holder; delete h;
    Tracked* many = new Tracked[2]; delete[] many;
    std::printf("%d %d\n", limit, step);
}
