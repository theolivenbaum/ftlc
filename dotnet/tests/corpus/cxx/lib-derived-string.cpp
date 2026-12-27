// A class derived from string moves, vectors of what cannot be assigned or only copied, tail padding, bounds.
#include <string>
#include <vector>
#include <cstdio>
#include <format>
#include <algorithm>
#include <memory>
struct Name : std::string { using std::string::string; int tag = 0; };
struct Fixed { const int v; Fixed(int x) : v(x) {} };
struct CopyOnly { int v; CopyOnly(int x) : v(x) {} CopyOnly(const CopyOnly& o) : v(o.v) { copies++; } CopyOnly& operator=(const CopyOnly&) = default; static int copies; };
int CopyOnly::copies;
struct Throws { int v; Throws(int x) : v(x) {} Throws(const Throws& o) : v(o.v) { copies++; } Throws(Throws&& o) : v(o.v) { moves++; } static int copies, moves; };
int Throws::copies, Throws::moves;
int main() {
  Name a("a string that is longer than any small buffer"); a.tag = 3;
  const char* where = a.data();
  Name b = std::move(a); printf("%d %d %d\n", b.data() == where, (int)a.size(), b.tag);
  std::vector<Name> v; v.push_back(std::move(b)); printf("%d\n", v[0].data() == where);
  std::string s = std::move(v[0]); printf("%d %s\n", s.data() == where, s.c_str());
  std::vector<Fixed> f; for (int i = 0; i < 9; i++) f.emplace_back(i); f.pop_back(); printf("%d %d\n", (int)f.size(), f[7].v);
  std::vector<std::unique_ptr<int>> u(3); u.resize(5); u[4] = std::make_unique<int>(8); printf("%d\n", *u.back());
  std::vector<CopyOnly> c; c.reserve(2); c.emplace_back(1); c.emplace_back(2); CopyOnly::copies = 0; c.emplace_back(3); printf("%d %d\n", CopyOnly::copies, c[2].v);
  std::vector<Throws> t; t.reserve(2); t.emplace_back(1); t.emplace_back(2); t.reserve(10); printf("%d %d\n", Throws::copies, Throws::moves);
  int x = 5; auto args = std::make_format_args(x);
  std::format_args all = args; printf("%d%d%d\n", (bool)all.get(0), (bool)all.get(1), (bool)all.get((size_t)-1));
  auto kept = std::make_wformat_args(x); std::wformat_args wide = kept; std::wstring ws = std::vformat(L"<{:4}>", wide); printf("%ls\n", ws.c_str());
}
