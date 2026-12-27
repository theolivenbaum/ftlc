// An empty base shares its place with what stands before it: initializing it must not write there.
#include <cstdio>
#include <string>
#include <tuple>
#include <variant>

template <class... F> struct overloaded : F... { using F::operator()...; };
struct I {}; struct C { int t; };
struct E1 {}; struct E2 {}; struct E3 { E3() {} E3(const E3&) {} ~E3() {} };
static E2 make2() { return {}; }
static E2 make2b() { E2 e{}; return e; }
static E3 make3() { return E3(); }
struct Num { int v; constexpr Num(int v) : v(v) {} };
struct Agg : E1, Num, E2 { };
struct Agg3 : Num, E2, E3 { };
struct Ctor : Num, E2, E3 { Ctor(int v) : Num(v), E2(make2()), E3(make3()) {} };
struct Brace : Num, E1, E2 { Brace(int v) : Num{v}, E1{}, E2() {} };
struct Attr { int v; [[no_unique_address]] E1 a; [[no_unique_address]] E2 b; };
using State = std::variant<I, C, std::string>;
static State next(State s, int e)
{
    return std::visit(overloaded{[](I) -> State { return C{1}; }, [e](C c) -> State { if (e > 1) return I{}; return C{c.t + e}; }, [](auto o) -> State { return o; }}, s);
}
constexpr int folded(int e) { overloaded o{[](I) { return 1; }, [e](C c) { return e * 10 + c.t; }, [](auto) { return 3; }}; return o(C{5}); }
constexpr int based(int v) { Agg a{{}, v, {}}; return a.v; }

int main()
{
    int e = 0x1ff;
    auto keep = [e](C c) { return e + c.t; };
    overloaded o{[](I) { return 1; }, keep, [](auto) { return 3; }};
    std::printf("%d %d %d\n", o(I{}), o(C{5}), o(1));
    std::printf("%zu %zu %zu\n", next(I{}, 1).index(), next(C{1}, 2).index(), next(State("x"), 1).index());
    std::printf("%d %d %d %d\n", Agg{{}, e, {}}.v, Agg{{}, e, make2()}.v, Agg{{}, e, make2b()}.v, Agg3{e, {}, make3()}.v);
    std::printf("%d %d %d\n", Ctor(e).v, Brace(e).v, Attr{e, {}, make2()}.v);
    static_assert(folded(7) == 75 && based(511) == 511);
    std::printf("%d %d\n", folded(e), based(e));
    std::tuple<E1, int, E2> t(E1{}, e, E2{});
    std::printf("%d\n", std::get<1>(t));
}
