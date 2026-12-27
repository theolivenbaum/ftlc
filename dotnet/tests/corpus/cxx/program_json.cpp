// JSON, LRU cache, tensors, dates, text wrapping.
#include <iostream>
#include <fstream>
#include <sstream>
#include <string>
#include <vector>
#include <map>
#include <memory>
#include <variant>
#include <optional>
#include <algorithm>
#include <functional>
#include <numeric>
#include <ranges>
#include <span>
#include <chrono>
#include <iomanip>
#include <cmath>
#include <type_traits>
#include <utility>
#include <stdexcept>
#include <unordered_map>
#include <bitset>
#include <deque>
#include <tuple>
#include <list>
#include <queue>
#include <array>
#include <cstdint>
// JSON, tensors, dates, event queue, INI, LRU, matrix determinant, text wrap, big loops
struct Json; using Arr = std::vector<Json>; using Obj = std::map<std::string, Json>; struct Json : std::variant<std::nullptr_t, bool, double, std::string, Arr, Obj> { using variant::variant; Json(int i) : variant(double(i)) {} Json(const char* s) : variant(std::string(s)) {} const Json& operator[](const std::string& k) const { return std::get<Obj>(*this).at(k); } const Json& operator[](std::size_t i) const { return std::get<Arr>(*this)[i]; } }; void write(std::ostream& o, const Json& j, int ind = 0) { auto pad = [&](int n) -> std::ostream& { return o << '\n' << std::string(n * 2, ' '); }; std::visit([&]<class T>(const T& v) { if constexpr (std::is_same_v<T, std::nullptr_t>) o << "null"; else if constexpr (std::is_same_v<T, bool>) o << (v ? "true" : "false"); else if constexpr (std::is_arithmetic_v<T>) o << v; else if constexpr (std::is_same_v<T, std::string>) o << std::quoted(v); else if constexpr (std::is_same_v<T, Arr>) { o << '['; for (bool f = true; auto& x : v) { if (!std::exchange(f, false)) o << ", "; write(o, x, ind + 1); } o << ']'; } else { o << '{'; bool f = true; for (auto& [k, x] : v) { if (!f) o << ','; f = false; pad(ind + 1) << std::quoted(k) << ": "; write(o, x, ind + 1); } pad(ind) << '}'; } }, static_cast<const Json::variant&>(j)); }
struct JP { std::istream& s; char peek() { return char((s >> std::ws).peek()); } void need(char c) { if (char g; !(s >> g) || g != c) throw std::invalid_argument(std::string("want ") + c); } Json val() { switch (char c = peek()) { case '{': { Obj o; need('{'); if (peek() == '}') { need('}'); return o; } do { auto k = str(); need(':'); o.emplace(k, val()); } while (peek() == ',' && s.get()); need('}'); return o; } case '[': { Arr a; need('['); if (peek() != ']') do a.push_back(val()); while (peek() == ',' && s.get()); need(']'); return a; } case '"': return str(); case 't': word("true"); return true; case 'f': word("false"); return false; case 'n': word("null"); return nullptr; default: { double d; if (!(s >> d)) throw std::invalid_argument(std::string("bad char ") + c); return d; } } } std::string str() { std::string r; if (peek() != '"') throw std::invalid_argument("want string"); s >> std::quoted(r); return r; } void word(std::string_view w) { for (char c : w) if (s.get() != c) throw std::invalid_argument("bad word"); } };
template <class K, class V> class Lru { std::list<std::pair<K, V>> l; std::unordered_map<K, typename std::list<std::pair<K, V>>::iterator> m; std::size_t cap; public: explicit Lru(std::size_t c) : cap(c) {} template <class F> V& get(const K& k, F make) { if (auto i = m.find(k); i != m.end()) { l.splice(l.begin(), l, i->second); return i->second->second; } if (l.size() == cap) { m.erase(l.back().first); l.pop_back(); } l.emplace_front(k, make(k)); m[k] = l.begin(); return l.front().second; } std::string keys() const { std::ostringstream o; for (auto& [k, v] : l) o << k << ' '; return o.str(); } };
template <std::size_t R> struct Tensor { std::array<std::size_t, R> dim; std::vector<double> d; template <class... I> requires(sizeof...(I) == R) explicit Tensor(I... i) : dim{std::size_t(i)...}, d((std::size_t(i) * ... * 1)) {} template <class... I> requires(sizeof...(I) == R) decltype(auto) operator()(this auto& self, I... i) { std::size_t at = 0, k = 0; ((at = at * self.dim[k++] + std::size_t(i)), ...); return (self.d[at]); } }; double det(std::vector<std::vector<double>> m) { double r = 1; for (std::size_t i = 0; i < m.size(); i++) { auto p = std::ranges::max_element(m | std::views::drop(i), {}, [i](auto& row) { return std::abs(row[i]); }); auto q = std::size_t(&*p - m.data()); if (q != i) { std::swap(m[i], m[q]); r = -r; } if (m[i][i] == 0) return 0; r *= m[i][i]; for (auto j = i + 1; j < m.size(); j++) { double f = m[j][i] / m[i][i]; for (auto k = i; k < m.size(); k++) m[j][k] -= f * m[i][k]; } } return r; }
std::vector<std::string> wrap(std::string_view t, std::size_t w) { std::vector<std::string> r; std::string l; std::istringstream is{std::string(t)}; for (std::string x; is >> x;) { if (!l.empty() && l.size() + 1 + x.size() > w) r.push_back(std::exchange(l, {})); if (!l.empty()) l += ' '; l += x; } if (!l.empty()) r.push_back(l); return r; } struct Event { double t; int id; bool operator<(const Event& o) const { return t > o.t; } };
int main() { std::istringstream in(R"({"name": "a\"b", "list": [1, 2.5, true, null, []], "o": {"x": {}, "y": -3e2}})"); Json j = JP{in}.val(); write(std::cout, j); std::cout << '\n' << std::get<double>(j["o"]["y"]) << ' ' << std::get<Arr>(j["list"]).size() << '\n'; for (auto s : {"[1, }", "{\"a\" 1}", "trux", ""}) { std::istringstream b(s); try { JP{b}.val(); std::cout << "ok\n"; } catch (std::invalid_argument& e) { std::cout << e.what() << '\n'; } } Lru<int, std::string> c(2); int made = 0; auto mk = [&](int k) { made++; return std::string(k, '*'); }; for (int k : {1, 2, 1, 3, 2}) c.get(k, mk); std::cout << c.keys() << made << c.get(3, mk) << '\n'; Tensor<3> t(2, 3, 4); for (int i = 0; i < 2; i++) for (int k = 0; k < 4; k++) t(i, 1, k) = i * 10 + k; const auto& ct = t; std::cout << ct(1, 1, 3) << ' ' << std::accumulate(t.d.begin(), t.d.end(), 0.0) << '\n'; std::cout << det({{2, 1, 3}, {0, 4, 1}, {5, 6, 0}}) << '\n'; for (auto& l : wrap("The quick brown fox jumps over the lazy dog and runs away", 16)) std::cout << '|' << std::left << std::setw(16) << l << "|\n"; using namespace std::chrono; auto d = year{2024} / February / 28; auto s = sys_days{d}; for (int i = 0; i < 3; i++, s += days{1}) { year_month_day y{s}; std::cout << int(y.year()) << '-' << unsigned(y.month()) << '-' << unsigned(y.day()) << ' ' << weekday{s}.iso_encoding() << ' '; } std::cout << (sys_days{2025y / 1 / 1} - sys_days{2024y / 1 / 1}).count() << '\n'; std::priority_queue<Event> q; for (int i = 0; i < 5; i++) q.push({std::fmod(i * 7.3, 5), i}); while (!q.empty()) { std::cout << q.top().id; q.pop(); } std::cout << '\n'; std::bitset<64> sieve; sieve.set(); for (int i = 2; i < 64; i++) if (sieve[i]) for (int k = i * i; k < 64; k += i) sieve.reset(k); std::cout << sieve.count() - 2 << ' ' << (sieve >> 50).to_string().substr(50) << '\n'; std::uint64_t x = 88172645463325252ull, acc = 0; for (int i = 0; i < 1000000; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; acc += x >> 60; } std::cout << acc << '\n'; }
