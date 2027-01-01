# A failed assertion says in which function it is, as GCC's does.
cat > a.c <<'X'
#include <assert.h>
static int checked(int n) { assert(n > 0 && "positive"); return n; }
int main(void) { return checked(0); }
X
cat > b.cpp <<'X'
#include <cassert>
struct Box {
  int n;
  bool full() const noexcept { assert(n > 0); return true; }
  template<class T> T as() const { assert(n == -1); return T(n); }
};
int main(int argc, char**) { Box b{argc - 2}; return argc > 1 ? b.full() : (b.as<long>(), b.full()); }
X
try a.c -o a
launch ./a
try b.cpp -o b
launch ./b
launch ./b x
