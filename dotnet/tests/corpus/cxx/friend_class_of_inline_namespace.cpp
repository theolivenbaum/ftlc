#include <cstdio>
#include <string>
namespace n { inline namespace abi {
template <class S> class jp;
template <class T = int, class S = std::string> class bj {
  using fr = int;
  template <typename R> friend class ::n::jp;
 public:
  using json_pointer = ::n::jp<S>;
  int at(const json_pointer& p) const;
  using json_value = int;
};
template <class S> class jp { S s; template <typename, typename> friend class bj; template <typename> friend class jp; public: explicit jp(const S& x = "") : s(x) {} int z() const { return s.size(); } 
  template <typename B> friend bool operator==(const jp<B>& a, const jp<B>& b) noexcept; };
template <class B> bool operator==(const jp<B>& a, const jp<B>& b) noexcept { return a.s == b.s; }
template <class T, class S> int bj<T, S>::at(const json_pointer& p) const { return p.z(); }
using json = bj<>;
inline namespace lits { inline n::json::json_pointer operator""_jp(const char* s, std::size_t n) { return n::json::json_pointer(std::string(s, n)); } }
}
}
using namespace n::lits;
int main() { auto p = "abc"_jp; printf("%d\n", n::json().at(p)); }
