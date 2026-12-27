// A length that wraps around when it is added to that of the string is too long.
#include <string>
#include <cstdio>
#include <stdexcept>
#include <new>
template <class F> void t(F f) { try { f(); std::puts("ok"); } catch (const std::length_error&) { std::puts("length"); } catch (const std::bad_alloc&) { std::puts("alloc"); }  catch (const std::out_of_range&) { std::puts("range"); } }
int main() {
  t([] { std::string v("abc"); v.append(size_t(-1), 'x'); printf("%zu ", v.size()); });
  t([] { std::string v("abc"); v.assign(size_t(-1), 'x'); printf("%zu ", v.size()); });
  t([] { std::string v("abc"); v.insert(1, size_t(-1), 'x'); printf("%zu ", v.size()); });
  t([] { std::string v("abc"); v.insert(v.begin(), size_t(-1), 'x'); printf("%zu ", v.size()); });
  t([] { std::string v("abc"); v.replace(0, 1, size_t(-1), 'x'); printf("%zu ", v.size()); });
  t([] { std::string v(size_t(-1), 'x'); printf("%zu ", v.size()); });
  t([] { std::string v; v.resize(size_t(-1), 'x'); printf("%zu ", v.size()); });
  t([] { std::string v("abc"); v.append("abc", size_t(-1)); printf("%zu ", v.size()); });
  t([] { std::string v("abc"); v += std::string("abc").substr(1, size_t(-1)); printf("%zu ", v.size()); });
  t([] { std::string v("abc"); v = std::string("abc", size_t(-1)); printf("%zu ", v.size()); });
}
