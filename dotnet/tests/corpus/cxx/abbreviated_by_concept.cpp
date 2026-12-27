// Functions with 'C auto' parameters are told apart, declared again and ordered by their concepts.
#include <concepts>
#include <cstdio>
namespace n { template <class T, int N> concept Wide = sizeof(T) >= N; }
int cc(std::integral auto);
int cc(std::integral auto) { return 1; }
int cc(std::signed_integral auto) { return 2; }
int cc(...) { return 3; }
int w(n::Wide<2> auto) { return 2; }
int w(n::Wide<8> auto) requires true { return 8; }
int two(std::integral auto, std::floating_point auto) { return 1; }
int two(std::floating_point auto, std::integral auto) { return 2; }
int main() { printf("%d%d%d %d %d%d\n", cc(1u), cc(1), cc(1.0), w('a' + 0), two(1, 1.0), two(1.0, 1)); }
