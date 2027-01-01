#include <iterator>
#include <cstdio>
namespace f { template <class T> struct out { using container_type = T; out& operator=(T); out& operator*(); out& operator++(); out operator++(int); }; struct B { int b = 1; }; struct A; }
struct f::A : B { int k() { return b + B().b; } };
template <> struct std::iterator_traits<f::out<int>> { using iterator_category = output_iterator_tag; using value_type = void; using difference_type = int; using pointer = void; using reference = void; };
namespace std { template <class T> struct iterator_traits<f::out<T*>> { using iterator_category = output_iterator_tag; using value_type = void; using difference_type = short; using pointer = void; using reference = void; }; }
int main() { printf("%d %d %d %zu %d\n", std::output_iterator<f::out<int>, int>, std::output_iterator<f::out<int*>, int*>, std::output_iterator<f::out<long>, long>, sizeof(std::iter_difference_t<f::out<int*>>), f::A().k()); }
