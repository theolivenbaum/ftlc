#include <memory>
#include <optional>
#include <variant>
#include <tuple>
#include <any>
#include <utility>
#include <string>
#include <cstdio>
struct N { int v; std::unique_ptr<N> next; ~N() { printf("~%d ", v); } }; struct Base { virtual ~Base() { printf("~B "); } virtual int f() { return 1; } }; struct D : Base { int f() override { return 2; } ~D() { printf("~D "); } };
template <class... F> struct Ov : F... { using F::operator()...; };
int main() {
  { auto n = std::make_unique<N>(); n->v = 1; n->next = std::make_unique<N>(); n->next->v = 2; std::unique_ptr<Base> b = std::make_unique<D>(); printf("%d ", b->f()); } printf("\n");
  std::shared_ptr<Base> s = std::make_shared<D>(); std::weak_ptr<Base> w = s; auto s2 = s; printf("%ld ", s.use_count()); s.reset(); s2 = nullptr; printf("%d\n", w.expired());
  std::optional<std::string> o; printf("%d %s ", o.has_value(), o.value_or("none").c_str()); o = "yes"; printf("%s\n", o->c_str()); std::variant<int, double, std::string> v = 3.5; printf("%zu ", v.index()); v = std::string("str"); std::visit(Ov{[](int) { printf("int"); }, [](double) { printf("dbl"); }, [](const std::string& s) { printf("%s", s.c_str()); }}, v); printf("\n");
  try { (void)std::get<int>(v); } catch (std::bad_variant_access& e) { printf("%s\n", e.what()); } auto t = std::make_tuple(1, 2.5, std::string("z")); auto& [a, b, c] = t; a = 5; printf("%d %g %s %d\n", std::get<0>(t), std::get<double>(t), c.c_str(), (int)std::tuple_size_v<decltype(t)>);
  std::any x = 42; printf("%d\n", std::any_cast<int>(x)); auto p = std::pair{1, 'c'}; printf("%d %c\n", p.first, p.second); int i = 1; std::tie(i, std::ignore) = p; printf("%d\n", std::apply([](auto... q) { return (0 + ... + (int)(sizeof(q)>0)); }, t));
  if (auto* q = std::get_if<std::string>(&v)) printf("%s %d\n", q->c_str(), std::holds_alternative<int>(v));
}
