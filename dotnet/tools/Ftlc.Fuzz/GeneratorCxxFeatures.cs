namespace Ftlc.Fuzz;

/// <summary>Statements each about one feature of the language or the library, with the program's own classes in them.</summary>
public sealed partial class GeneratorCxx
{
    private Node Feature(Scope s)
    {
        Class c = Pick(_classes), d = Pick(_classes.FindAll(x => x.Copies) is { Count: > 0 } l ? l : _classes);
        string C = c.Name, D = d.Name, a = "a" + c.Index, id = New("z"), done = $"ev({++_event}, r); }}";
        bool copies = d.Copies;
        int n = _r.Next(2, 7), m = _r.Next(1, 30), k = _r.Next(3);
        Node x = Pure(s, 1), y = Pure(s, 1);
        switch (_r.Next(copies ? 40 : 26))
        {
            // Arrays from new, a constructor in the middle of which may throw.
            case 0: return St($"{{ u32 r = 0; {C}* p = new {C}[{n}]; for (int i = 0; i < {n}; i++) r = r * 3 + p[i].get(); delete[] p; {done}");
            case 1: return St($"{{ u32 r = 0; auto p = std::make_unique<{C}[]>({n}); p[{n - 1}].{a} = ", x, $"; for (int i = 0; i < {n}; i++) r += p[i].{a}; {done}");
            case 2: return St($"{{ alignas({C}) unsigned char m[sizeof({C})]; {C}* p = new (m) {C}(", x, $"); u32 r = p->get(); p->~{C}(); {done}");
            // Members by pointer.
            case 3: return St($"{{ u32 {C}::*p = &{C}::{a}; u32 ({C}::*f)() const = &{C}::get; {C} o(", x, $"); o.*p += {m}; {C}* q = &o; u32 r = (o.*f)() + (q->*f)() + std::invoke(f, o) + std::invoke(p, q); {done}");
            case 4 when c.Own.Count > 0: { Virtual v = Pick(c.Own); if (v.Index >= s.Virtuals) goto default; return St($"{{ u32 ({C}::*f)(u32) = &{C}::{v.Name}; std::unique_ptr<{C}> o(new {C}(", x, ")); u32 r = (o.get()->*f)(", y, $"); {done}"); }
            // Lifetimes: extended through members, kept to the end of the full expression.
            case 5: return St($"{{ const u32& q = {C}(", x, $").{a}; u32 r = q; {Ev("r")} {done}");
            case 6: return St($"{{ struct W {{ const {C}& o; u32 k; }}; W w{{{C}(", x, $"), 3}}; u32 r = w.o.get() * w.k; {done}");
            case 7: return St($"{{ u32 r = {C}(", x, $").get() ? {m} : {C}({m + 1}).get(); {Ev("r")} r += ({C}({m}), 5); {done}");
            case 8: return St($"{{ u32 r = 0; if ({C} o(", x, $"); o.get() % {n} == 0) r = o.{a}; else {{ {C} q({m}); r = q.get() + o.get(); }} while (u32 t = {C}(r % 4).{a}) {{ r = r * 2 + t; if (r % 5 < 3) break; }} {done}");
            case 9: return St($"{{ u32 r = 0; switch ({C} o(", x, $"); o.get() % 4) {{ case 0: r = 1; [[fallthrough]]; case 1: {{ {C} q({m}); r += q.{a}; break; }} default: r = o.{a}; }} {done}");
            case 10: return St($"{{ u32 r = 0; for ({C} o({m}); r < {n}; r++) {{ {C} q(r); if (q.get() % 2) continue; {Ev("r")} }} {done}");
            // Exceptions kept, nested, passed on, out of a function's try block.
            case 11: return St($"{{ u32 r = 0; std::exception_ptr p; try {{ {C} o(", x, $"); throw E0{{o.{a}}}; }} catch (...) {{ p = std::current_exception(); }} try {{ std::rethrow_exception(p); }} catch (const E0& e) {{ r = e.v; }} catch (const EX& e) {{ r = e.x(); }} {done}");
            case 12: return St($"{{ u32 r = 0; auto f = [&](u32 q) noexcept(false) {{ {C} o(q); if (q % 2) throw E1{{{{q}}, 3}}; return o.get(); }}; for (u32 i = 0; i < {n}; i++) try {{ r += f(i); }} catch (E1& e) {{ r = r * 5 + e.w; }} catch (E0 e) {{ r ^= e.v; }} {done}");
            case 13: return St($"{{ struct T {{ {C} o; u32 k; T(u32 q) try : o(q), k(q) {{ if (q % 3 == 0) throw E0{{q}}; }} catch (E0& e) {{ ev(3, e.v); throw E0{{e.v + 1}}; }} }}; u32 r = 0; try {{ T t(", x, $" % {n}); r = t.k; }} catch (E0& e) {{ r = e.v; }} {done}");
            case 14: return St($"{{ u32 r = std::uncaught_exceptions(); struct G {{ u32& r; ~G() {{ r += std::uncaught_exceptions() * 7; }} }}; try {{ G g{{r}}; {C} o({m}); G h{{r}}; if (", Cond(s), $") throw 1; }} catch (int) {{ r++; }} {done}");
            case 15: return St($"{{ u32 r = 0; try {{ try {{ throw std::runtime_error(\"in\"); }} catch (...) {{ {C} o({m}); std::throw_with_nested(std::logic_error(\"out\")); }} }} catch (const std::logic_error& e) {{ r = e.what()[0]; try {{ std::rethrow_if_nested(e); }} catch (const std::exception& i) {{ r = r * 31 + i.what()[0]; }} }} {done}");
            // Local classes, inherited constructors, CRTP, conversions, default arguments.
            case 16: return St($"{{ struct L : {C} {{ using {C}::{C}; u32 extra = {m}; operator u32() const {{ return get() + extra; }} }}; L o(", x, $"); u32 r = o; r += L(); {done}");
            case 17: return St($"{{ auto f = [](auto self, u32 q) -> u32 {{ if (q == 0) return 1; {C} o(q); return self(self, q - 1) * 3 + o.{a}; }}; u32 r = f(f, {n}); {done}");
            case 18: return St("{ auto f = [", $"k = std::make_unique<{C}>(", x, $"), n = 0u](u32 q) mutable {{ n += q; return k->get() + n; }}; u32 r = f(1); r = r * 7 + f(2); auto g = std::move(f); r = r * 7 + g(3); {done}");
            case 19: return St($"{{ union U {{ u32 a; {C} o; U() : a(0) {{}} ~U() {{}} }} u; new (&u.o) {C}(", x, $"); u32 r = u.o.get(); u.o.~{C}(); u.a = r; r += u.a; {done}");
            case 20: return St($"{{ struct S {{ u32 a : {_r.Next(1, 20)}; int b : {_r.Next(2, 30)}; bool c : 1; u64 d : {_r.Next(1, 60)}; bool operator==(const S&) const = default; }}; S p{{.a = 1, .b = -1, .d = 5}}, q{{}}; q.b = ", x, "; q.a = ", y, $"; q.d = ~0ul; q.c = q.b > 0; u32 r = q.a * 3 + q.b * 5 + q.c + q.d + (p == q); auto [i, j, k, l] = q; r += i + j + k + l; {done}");
            case 21: return St($"{{ static thread_local u32 t = {m}; t += ", x, $" % 5; static const {C}* p = nullptr; {C} o(t); p = &o; u32 r = p->get(); {done}");
            case 22: return St($"{{ u32 r = 0; std::unique_ptr<{C}, void (*)({C}*)> p(new {C}(", x, $"), []({C}* q) {{ ev({++_event}, q->{a}); delete q; }}); r = p->get(); p.reset(); std::shared_ptr<{C}> q(new {C}({m})), t = q; std::shared_ptr<u32> al(q, &q->{a}); q.reset(); t.reset(); r += *al + al.use_count(); {done}");
            case 23: return St("{ u32 r = 0; std::string_view v = \"alpha,be,,gamma,delta\"; for (auto p : std::views::split(v, ',')) { std::string_view w(p.begin(), p.end()); r = r * 7 + w.size(); if (w.starts_with(\"be\")) r += ", x, $"; }} {{ auto w = v.substr({m % 20}, {n}); r += w.find('a') == w.npos ? 1 : w.find('a'); }} {done}");
            case 24: return St($"{{ u32 r = 0; for (u32 i : std::views::iota(0u, {m}u) | std::views::filter([&](u32 q) {{ return q % {n} != 1; }}) | std::views::transform([](u32 q) {{ return q * q; }}) | std::views::reverse | std::views::take({n + 2})) r = r * 31 + i; r ^= ", x, $"; {done}");
            case 25: return St($"{{ std::string t = std::format(\"{{:>{n + 4}}}|{{:#x}}|{{:<5}}|{{:08.3f}}|{{}}\", ", x, ", ", y, $", \"ab\", ({m}) / 7.0, 'c'); u32 r = 0; for (char q : t) r = r * 31 + q; std::ostringstream o; o << std::hex << (r & 0xffff) << ' ' << std::dec << {m} << ' ' << {m} / 3.0; for (char q : o.str()) r = r * 31 + q; std::istringstream in(o.str()); in >> std::hex >> r; int z = 0; in >> std::dec >> z; r += z; {done}");
            // From here on with a class that can be copied.
            case 26: return St($"{{ {D} o(", x, $"); auto f = [o](u32 q) {{ return o.get() + q; }}; auto g = f; std::function<u32(u32)> h = g; u32 r = f(1) + g(2) + h(3); {done}");
            case 27: return St($"{{ struct P {{ {D} a; u32 k; {D} b; }}; P p{{{D}(", x, $"), 4, {D}({m})}}; P q = p; q.k++; p = q; P t = std::move(q); auto& [i, j, k] = t; u32 r = i.get() + j + k.get() + p.k; {done}");
            case 28: return St($"{{ auto f = [&](u32 q) -> std::optional<{D}> {{ if (q % 3 == 0) return std::nullopt; return {D}(q); }}; u32 r = 0; for (u32 i = 0; i < {n}; i++) if (auto o = f(i)) r = r * 7 + o->get(); {done}");
            case 29: return St($"{{ std::variant<u32, {D}, std::string> v; v.emplace<1>(", x, $"); auto w = v; u32 r = std::get<1>(w).get() + std::holds_alternative<{D}>(v); v = 5u; v.swap(w); r += v.index() * 3 + w.index(); if (auto* p = std::get_if<{D}>(&v)) r += p->get(); {done}");
            case 30: return St($"{{ {D} o(", x, $"); std::pair<{D}, u32> p(o, 3), q = p; q.second++; std::swap(p.second, q.second); auto [i, j] = p; u32 r = i.get() + j + q.second; std::tuple<{D}, const {D}&> t({D}({m}), o); r += std::get<0>(t).get() + std::get<1>(t).get(); {done}");
            case 31: return St($"{{ std::array<{D}, 2> v{{{D}(", x, $"), {D}({m})}}; auto w = v; w[0] = v[1]; u32 r = w[0].get() + w.back().get() + v.size(); for (auto& o : v) r = r * 3 + o.get(); {done}");
            case 32: return St($"{{ {D} o(", x, $"), q({m}); std::swap(o, q); u32 r = o.get() * 3 + q.get(); {D} t = ", Cond(s), $" ? o : q; r += t.get(); const {D}& z = ", Cond(s), $" ? {D}(4) : {D}(o); r += z.get(); {done}");
            case 33: return St($"{{ std::list<Cnt> v; std::priority_queue<Cnt> h; for (u32 i = 0; i < {m}; i++) {{ v.push_back(i * 7 % 13); h.push(Cnt(i * 5 % 17)); }} v.sort(); v.unique(); v.reverse(); u32 r = 0; for (auto& o : v) r = r * 31 + o.v; while (!h.empty()) {{ r = r * 31 + h.top().v; h.pop(); }} {done}");
            case 34: return St($"{{ std::array<u32, {n}> v{{}}; std::span<u32> p(v); for (u32& q : p.subspan(1)) q = ", x, $"; std::bitset<40> b(v[{n - 1}]); b.flip({m}); u32 r = b.count() + b.test(3) + p.size() + b.to_ulong() % 1001; {done}");
            case 35: return St("{ char t[40]; auto [p, e] = std::to_chars(t, t + 40, ", x, $", {_r.Next(2, 20)}); u32 r = p - t, b = 0; for (char* q = t; q < p; q++) r = r * 31 + *q; std::from_chars(t, p, b, 16); r += b + (e == std::errc()); {done}");
            case 36: return St($"{{ auto f = []<class... T>(T&&... t) {{ return (0u + ... + u32(t.get())) * sizeof...(T); }}; {D} o(", x, $"); u32 r = f(o, {D}({m}), std::as_const(o)); r += [](auto... t) {{ return (t.get() ^ ...); }}(o, {D}(o)); {done}");
            case 37: return St($"{{ std::map<std::string, {D}> v; v.try_emplace(\"a\", ", x, $"); v.insert_or_assign(\"b\", {D}({m})); v.try_emplace(\"a\", 77); auto h = v.extract(\"a\"); h.key() = \"c\"; v.insert(std::move(h)); u32 r = v.size(); for (auto& [i, o] : v) r = r * 31 + i[0] + o.get(); {done}");
            case 38: return St($"{{ std::initializer_list<{D}> v = {{{D}(", x, $"), {D}({m}), {D}({n})}}; u32 r = v.size(); for (auto& o : v) r = r * 3 + o.get(); {done}");
            case 39: return St($"{{ struct N {{ std::unique_ptr<N> l, r; {D} o; N(u32 q) : l(q > 1 ? new N(q / 2) : nullptr), r(q > 2 ? new N(q - 2) : nullptr), o(q) {{}} u32 sum() const {{ return o.get() + (l ? l->sum() * 3 : 0) + (r ? r->sum() * 5 : 0); }} }}; u32 r = N({n}).sum(); {done}");
            default: return St($"{{ u32 r = 0; u32 i = 0; again{id}: {{ {C} o(i); r = r * 3 + o.get(); if (++i < {n}) goto again{id}; }} {done}");
        }
    }
}
