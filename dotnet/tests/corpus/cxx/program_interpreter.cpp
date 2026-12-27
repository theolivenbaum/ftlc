// A small language: a tree of variants, closures, errors with positions.
#include <cstring>
#include <iostream>
#include <memory>
#include <string>
#include <variant>
#include <vector>
#include <map>
#include <sstream>
#include <cctype>
#include <stdexcept>
#include <optional>
#include <functional>
#include <utility>
// a small language: lexer, parser, tree of variants, evaluator with closures
namespace lang
{
struct Error : std::runtime_error { int pos; Error(int p, const std::string& m) : std::runtime_error(m + " at " + std::to_string(p)), pos(p) {} };
struct Value; struct Env; using EnvP = std::shared_ptr<Env>;
struct Node; using NodeP = std::shared_ptr<const Node>;
struct Closure { std::vector<std::string> params; NodeP body; EnvP env; };
using List = std::vector<Value>; using Native = std::function<Value(const List&)>;
struct Value { std::variant<std::monostate, double, std::string, List, std::shared_ptr<Closure>, Native> v; Value() = default; Value(double d) : v(d) {} Value(std::string s) : v(std::move(s)) {} Value(List l) : v(std::move(l)) {} Value(std::shared_ptr<Closure> c) : v(std::move(c)) {} Value(Native n) : v(std::move(n)) {} bool truthy() const { if (auto d = std::get_if<double>(&v)) return *d != 0; return v.index() != 0; } friend std::ostream& operator<<(std::ostream& o, const Value& x); };
template <class... F> struct Over : F... { using F::operator()...; }; template <class... F> Over(F...) -> Over<F...>;
std::ostream& operator<<(std::ostream& o, const Value& x) { std::visit(Over{[&](std::monostate) { o << "nil"; }, [&](double d) { o << d; }, [&](const std::string& s) { o << '"' << s << '"'; }, [&](const List& l) { o << '['; const char* sep = ""; for (auto& e : l) { o << sep << e; sep = ", "; } o << ']'; }, [&](const auto&) { o << "<fn>"; }}, x.v); return o; }
struct Env { std::map<std::string, Value, std::less<>> m; EnvP up; Value* find(std::string_view n) { for (Env* e = this; e; e = e->up.get()) if (auto i = e->m.find(n); i != e->m.end()) return &i->second; return nullptr; } };
struct Num { double v; }; struct Str { std::string s; }; struct Name { std::string n; }; struct Bin { char op; NodeP l, r; }; struct Call { NodeP f; std::vector<NodeP> a; }; struct Fn { std::vector<std::string> p; NodeP b; }; struct Let { std::string n; NodeP v, in; }; struct If { NodeP c, t, e; }; struct Lst { std::vector<NodeP> e; };
struct Node { int pos; std::variant<Num, Str, Name, Bin, Call, Fn, Let, If, Lst> k; };
class Parser
{
    std::string s; std::size_t i = 0;
    void ws() { while (i < s.size() && std::isspace((unsigned char)s[i])) ++i; }
    bool eat(char c) { ws(); if (i < s.size() && s[i] == c) { ++i; return true; } return false; }
    void need(char c) { if (!eat(c)) throw Error((int)i, std::string("expected ") + c); }
    std::string word() { ws(); auto b = i; while (i < s.size() && (std::isalnum((unsigned char)s[i]) || s[i] == '_')) ++i; return s.substr(b, i - b); }
    bool kw(std::string_view w) { auto b = i; if (word() == w) return true; i = b; return false; }
    template <class T> NodeP mk(int p, T t) { return std::make_shared<const Node>(Node{p, std::move(t)}); }
    NodeP prim() { ws(); int p = (int)i; if (eat('(')) { auto e = expr(); need(')'); return e; } if (eat('[')) { Lst l; if (!eat(']')) { do l.e.push_back(expr()); while (eat(',')); need(']'); } return mk(p, std::move(l)); } if (eat('"')) { auto b = i; while (s.at(i) != '"') ++i; return mk(p, Str{s.substr(b, i++ - b)}); } if (i < s.size() && std::isdigit((unsigned char)s[i])) { std::size_t n; double d = std::stod(s.substr(i), &n); i += n; return mk(p, Num{d}); } if (kw("fn")) { Fn f; need('('); if (!eat(')')) { do f.p.push_back(word()); while (eat(',')); need(')'); } f.b = expr(); return mk(p, std::move(f)); } auto w = word(); if (w.empty()) throw Error(p, "expected expression"); return mk(p, Name{w}); }
    NodeP post() { auto e = prim(); while (eat('(')) { Call c{e, {}}; if (!eat(')')) { do c.a.push_back(expr()); while (eat(',')); need(')'); } e = mk(e->pos, std::move(c)); } return e; }
    NodeP bin(int lv) { static const char* const ops[] = {"<=", "+-", "*/"}; if (lv == 3) return post(); auto l = bin(lv + 1); for (;;) { ws(); if (i >= s.size() || !std::strchr(ops[lv], s[i])) return l; char o = s[i++]; int at = (int)i; auto r = bin(lv + 1); l = mk(at, Bin{o, l, r}); } }

public:
    explicit Parser(std::string t) : s(std::move(t)) {}
    NodeP expr() { ws(); int p = (int)i; if (kw("let")) { auto n = word(); need('='); auto v = expr(); if (!kw("in")) throw Error((int)i, "expected in"); return mk(p, Let{n, v, expr()}); } if (kw("if")) { auto c = expr(); if (!kw("then")) throw Error((int)i, "expected then"); auto t = expr(); if (!kw("else")) throw Error((int)i, "expected else"); return mk(p, If{c, t, expr()}); } return bin(0); }
    NodeP all() { auto e = expr(); ws(); if (i != s.size()) throw Error((int)i, "trailing input"); return e; }
};
Value eval(const Node& n, const EnvP& env);
Value apply(const Value& f, const List& a, int pos) { if (auto n = std::get_if<Native>(&f.v)) return (*n)(a); auto c = std::get_if<std::shared_ptr<Closure>>(&f.v); if (!c) throw Error(pos, "not a function"); auto& k = **c; if (k.params.size() != a.size()) throw Error(pos, "arity"); auto e = std::make_shared<Env>(Env{{}, k.env}); for (std::size_t i = 0; i < a.size(); ++i) e->m[k.params[i]] = a[i]; return eval(*k.body, e); }
Value eval(const Node& n, const EnvP& env) { struct V { const Node& n; const EnvP& env; Value operator()(const Num& x) const { return x.v; } Value operator()(const Str& x) const { return x.s; } Value operator()(const Name& x) const { if (auto* v = env->find(x.n)) return *v; throw Error(n.pos, "unbound " + x.n); } Value operator()(const Bin& b) const { Value l = eval(*b.l, env), r = eval(*b.r, env); if (auto *x = std::get_if<double>(&l.v), *y = std::get_if<double>(&r.v); x && y) switch (b.op) { case '+': return *x + *y; case '-': return *x - *y; case '*': return *x * *y; case '/': return *x / *y; case '<': return double(*x < *y); case '=': return double(*x == *y); } if (auto *x = std::get_if<std::string>(&l.v), *y = std::get_if<std::string>(&r.v); x && y && b.op == '+') return *x + *y; throw Error(n.pos, std::string("bad operands of ") + b.op); } Value operator()(const Call& c) const { List a; for (auto& e : c.a) a.push_back(eval(*e, env)); return apply(eval(*c.f, env), a, n.pos); } Value operator()(const Fn& f) const { return std::make_shared<Closure>(f.p, f.b, env); } Value operator()(const Let& l) const { auto e = std::make_shared<Env>(Env{{}, env}); e->m[l.n] = {}; e->m[l.n] = eval(*l.v, e); return eval(*l.in, e); } Value operator()(const If& i) const { return eval(eval(*i.c, env).truthy() ? *i.t : *i.e, env); } Value operator()(const Lst& l) const { List r; r.reserve(l.e.size()); for (auto& e : l.e) r.push_back(eval(*e, env)); return r; } }; return std::visit(V{n, env}, n.k); }
}
int main() { using namespace lang; auto g = std::make_shared<Env>(); g->m["map"] = Native([](const List& a) -> Value { List r; for (auto& x : std::get<List>(a.at(1).v)) r.push_back(apply(a[0], {x}, 0)); return r; }); g->m["len"] = Native([](const List& a) -> Value { return (double)std::get<List>(a.at(0).v).size(); }); for (std::string src : {"1 + 2 * 3 - 4 / 2", "let fib = fn(n) if n < 2 then n else fib(n - 1) + fib(n - 2) in fib(15)", "map(fn(x) x * x, [1, 2, 3.5])", "let add = fn(a) fn(b) a + b in add(\"x\")(\"y\")", "len([1, [2], \"s\"])", "[1, foo]", "1 + \"a\"", "(1", "map(1)", "let k = fn(a, b) a in k(1)", "map"}) { try { std::cout << eval(*Parser(src).all(), g) << '\n'; } catch (const Error& e) { std::cout << "error: " << e.what() << '\n'; } catch (const std::exception& e) { std::cout << "exception\n"; } } }
