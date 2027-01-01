#include <cstdio>
#include <utility>
template<int K> struct P { ~P() noexcept(false) { if (K == 1) throw K; } };
struct Q { ~Q() noexcept(false) { throw 2; } };
struct B : P<1> {};
struct C { Q q; };
struct D : Q { ~D() {} };
int main() { setbuf(stdout, 0);
  printf("%d %d %d %d\n", noexcept(std::declval<B&>().~B()), noexcept(std::declval<C&>().~C()), noexcept(std::declval<D&>().~D()), noexcept(std::declval<P<1>&>().~P()));
  try { C t; } catch (int i) { printf("C %d\n", i); }
  try { D t; } catch (int i) { printf("D %d\n", i); }
  try { B t; } catch (int i) { printf("B %d\n", i); }
}
