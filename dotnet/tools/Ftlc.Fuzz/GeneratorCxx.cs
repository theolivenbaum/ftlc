namespace Ftlc.Fuzz;

/// <summary>
/// Random C++ programs: class hierarchies with virtual and multiple bases, whose special members leave a trace; exceptions
/// out of constructors, functions and loops; templates; lambdas; constant evaluation; the library's containers. A program
/// prints a hash of the events, so the order of construction and destruction counts. Kept out, because compilers may
/// differ: two operands with effects in one expression, a local returned by name, a copy of a thrown object, and how
/// often a container copies its elements.
/// </summary>
public sealed partial class GeneratorCxx(int seed)
{
    private readonly Random _r = new(seed);
    private readonly List<Node> _program = [];
    private readonly List<Class> _classes = [];
    private readonly List<Virtual> _virtuals = [];
    private readonly List<Function> _functions = [];
    private readonly List<string> _boxes = [], _constants = [];
    private int _n, _event, _depth;

    private sealed class Class
    {
        public required string Name;
        public required int Index;
        public List<(Class C, bool Virtual)> Bases = [];
        public List<Class> Members = [];
        /// <summary>Where each ancestor's object is: "!B" is the one object of a virtual base, "C/A" is the A in the C.</summary>
        public Dictionary<Class, string> Ancestors = [];
        public List<Virtual> Own = [];                      // those it says something about
        public List<Virtual> Virtuals = [];                 // those it can be asked
        public bool Throws, Copies = true;
        /// <summary>Whether making one can throw.</summary>
        public bool MayThrow => Throws || Members.Exists(m => m.MayThrow) || Ancestors.Keys.Any(a => a.Throws || a.Members.Exists(m => m.MayThrow));
        public bool Is(Class o) => this == o || Ancestors.ContainsKey(o);
        public bool HasVirtual(Class o) => Ancestors.TryGetValue(o, out string? at) && at == "!" + o.Name;
    }

    private sealed record Virtual(string Name, int Index);
    private enum Pass { Int, Const, Value, Move, Pointer }
    private sealed record Function(string Name, Class? Ret, List<(Pass How, Class? C)> Params);

    private sealed class Scope
    {
        public List<string> Ints = [], Writable = [], Calls = [];
        public List<(string Name, Class C, bool Const)> Objects = [];
        public Class? This;
        public int Virtuals = int.MaxValue, Functions = int.MaxValue;   // those that may be called: no recursion
        public Class? Returns;
        public bool InLoop, InHandler, Value;                           // Value: the function returns a number
        public Scope Inner() => new()
        {
            Ints = [.. Ints], Writable = [.. Writable], Calls = [.. Calls], Objects = [.. Objects], This = This, Virtuals = Virtuals, Functions = Functions,
            Returns = Returns, InLoop = InLoop, InHandler = InHandler, Value = Value,
        };
    }

    private bool Chance(double p) => _r.NextDouble() < p;
    private T Pick<T>(IReadOnlyList<T> l) => l[_r.Next(l.Count)];
    private string New(string p) => p + _n++;
    private string Ev(string v) => $"ev({++_event}, {v});";

    public const string Prelude = """
        #include <algorithm>
        #include <array>
        #include <bitset>
        #include <charconv>
        #include <format>
        #include <list>
        #include <memory_resource>
        #include <numeric>
        #include <queue>
        #include <ranges>
        #include <span>
        #include <sstream>
        #include <string_view>
        #include <cstdio>
        #include <cstdlib>
        #include <deque>
        #include <functional>
        #include <map>
        #include <memory>
        #include <numeric>
        #include <optional>
        #include <set>
        #include <stdexcept>
        #include <string>
        #include <tuple>
        #include <typeinfo>
        #include <unordered_map>
        #include <utility>
        #include <variant>
        #include <vector>
        typedef unsigned u32; typedef unsigned long u64;
        static u64 H; static long live;
        __attribute__((noinline)) void ev(u32 id, u64 v) {
          H = (H ^ v) * 0x100000001b3ul + id; H ^= H >> 29;
          static bool trace = getenv("TRACE"); if (trace) printf("%u %lu\n", id, v);
        }
        struct Fin { ~Fin() { printf("%lx %ld\n", H, live); } } fin;
        struct E0 { u32 v; }; struct E1 : E0 { u32 w; }; struct EX { virtual ~EX() {} virtual u32 x() const { return 1; } }; struct EY : E0, EX { EY(u32 k) : E0{k} {} u32 x() const override { return v; } };
        // For containers: its copies are not traced, only how many there are and what they hold.
        struct Cnt {
          u32 v; Cnt(u32 v = 0) : v(v) { live++; } Cnt(const Cnt& o) : v(o.v) { live++; } Cnt(Cnt&& o) noexcept : v(o.v) { o.v = 0; live++; }
          Cnt& operator=(const Cnt& o) { v = o.v; return *this; } Cnt& operator=(Cnt&& o) noexcept { u32 t = o.v; o.v = 0; v = t; return *this; } ~Cnt() { live--; }
          auto operator<=>(const Cnt&) const = default;
        };
        template <class T> concept HasGet = requires(const T& t) { { t.get() } -> std::convertible_to<u32>; };
        template <class T> constexpr u32 val(const T& t) { if constexpr (HasGet<T>) return t.get(); else return u32(t); }
        template <class... A> constexpr u32 sum(const A&... a) { return (0u + ... + val(a)); }
        template <class F, class... A> decltype(auto) pass(F&& f, A&&... a) { return std::forward<F>(f)(std::forward<A>(a)...); }

        """;

    public Node Generate()
    {
        for (int k = _r.Next(1, 3); k > 0; k--) MakeConstexpr();
        for (int k = _r.Next(3, 8); k > 0; k--) MakeClass();
        for (int k = _r.Next(0, 3); k > 0; k--) MakeBox();
        if (Pick(_classes) is { MayThrow: false } g) _program.Add(new Node(NodeKind.Statement, $"static {g.Name} glob({_r.Next(100)});\n"));
        for (int k = _r.Next(2, 7); k > 0; k--) MakeFunction();
        var s = new Scope { Value = true };
        int parts = _r.Next(3, 7);
        for (int k = 0; k < parts; k++) _program.Add(new Node(NodeKind.Fixed, $"static u32 part{k}() {{\n", Block(s.Inner(), _r.Next(4, 9)), "return 0;\n}\n"));
        _program.Add("int main() {\n");
        for (int k = 0; k < parts; k++)
            _program.Add(new Node(NodeKind.Statement, $"try {{ part{k}(); }} catch (const E0& e) {{ ", Ev("e.v"), " } catch (const EX& e) { ", Ev("e.x()"), " } catch (const std::exception& e) { ", Ev("7"), " }\nprintf(\"%lx %ld\\n\", H, live);\n"));
        _program.Add("}\n");
        return new Node(NodeKind.Fixed, [Prelude, .. _program]);
    }

    // ---- numbers: all unsigned int ----

    private Node Num(params object[] parts) => new(NodeKind.Int, parts) { Ty = CTy.U32, Lo = 0, Hi = uint.MaxValue };

    /// <summary>A number without effects.</summary>
    private Node Pure(Scope s, int depth = 2)
    {
        if (depth == 0 || Chance(0.3))
        {
            int k = _r.Next(10);
            if (k < 5 && s.Ints.Count > 0) return Num(Pick(s.Ints));
            if (k < 8 && s.Objects.Count > 0) { var (n, c, _) = Pick(s.Objects); return Num($"{n}.{(Chance(0.5) ? "get()" : "a" + Ancestor(c).Index)}"); }
            if (k == 8 && _constants.Count > 0) return Num($"{Pick(_constants)}({_r.Next(12)})");
            return Num(Chance(0.7) ? $"{_r.Next(20)}u" : $"{(uint)_r.NextInt64(uint.MaxValue)}u");
        }
        Node a = Pure(s, depth - 1), b = Pure(s, depth - 1);
        return _r.Next(12) switch
        {
            0 or 1 => Num("(", a, " + ", b, ")"), 2 => Num("(", a, " - ", b, ")"), 3 => Num("(", a, " * ", b, ")"), 4 => Num("(", a, " ^ ", b, ")"),
            5 => Num("(", a, " & ", b, ")"), 6 => Num("(", a, " >> (", b, " & 15))"), 7 => Num("(", a, " % (", b, " % 9 + 1))"),
            8 => Num("(", a, " < ", b, " ? ", a, " : ", Pure(s, 0), ")"), 9 => Num("std::max<u32>(", a, ", ", b, ")"), 10 => Num("sum(", a, ", ", b, ", 3)"),
            _ => Num("u32(", a, " == ", b, ")"),
        };
    }

    private Class Ancestor(Class c) { var l = c.Ancestors.Keys.Append(c).ToList(); return Pick(l); }

    private Node Cond(Scope s) => new Node(NodeKind.Fixed, "(", Pure(s, 1), $" & {Pick([1, 3, 7])}) {Pick(["==", "!=", "<", ">"])} {_r.Next(3)}");

    /// <summary>A number from something that may leave a trace or throw; nothing else in it does.</summary>
    private Node Effect(Scope s)
    {
        for (int k = 0; k < 4; k++)
            switch (_r.Next(6))
            {
                case 0 when s.Calls.Count > 0: return Num(Pick(s.Calls), "(", Pure(s), ")");
                case 1 or 2 when s.Objects.Count > 0:
                {
                    var (n, c, isConst) = Pick(s.Objects);
                    var l = c.Virtuals.FindAll(v => v.Index < s.Virtuals);
                    if (isConst || l.Count == 0) continue;
                    // Through a base, so that the table decides.
                    Virtual v = Pick(l);
                    var up = c.Ancestors.Keys.Where(b => b.Virtuals.Contains(v)).ToList();
                    string at = up.Count > 0 && Chance(0.6) ? $"static_cast<{Pick(up).Name}&>({n})" : n;
                    return Num($"{at}.{v.Name}(", Pure(s), ")");
                }
                case 3 when _boxes.Count > 0: return Num($"{Pick(_boxes)}(", Pure(s, 1), ").use(", Pure(s, 1), ")");
                default:
                    if (Call(s, _functions.FindAll(f => f.Ret == null)) is { } c2) return c2;
                    break;
            }
        return Pure(s);
    }

    private Node? Call(Scope s, List<Function> from)
    {
        from = from.FindAll(f => _functions.IndexOf(f) < s.Functions && f.Params.TrueForAll(p => p.C == null || s.Objects.Exists(o => o.C.Is(p.C) && !o.Const) || p.How == Pass.Value));
        if (from.Count == 0) return null;
        Function g = Pick(from);
        var parts = new List<object> { g.Name + "(" };
        bool effect = false;
        for (int k = 0; k < g.Params.Count; k++)
        {
            var (how, c) = g.Params[k];
            if (k > 0) parts.Add(", ");
            if (c == null) { parts.Add(Pure(s, 1)); continue; }
            var l = s.Objects.FindAll(o => o.C.Is(c) && !o.Const);
            var same = l.FindAll(o => o.C == c);
            switch (how)
            {
                case Pass.Value when !effect && (same.Count == 0 || Chance(0.4)): effect = true; parts.AddRange([$"{c.Name}(", Pure(s, 1), ")"]); break;
                case Pass.Value when !effect && c.Copies && same.Count > 0: effect = true; parts.Add(Chance(0.5) || g.Params.Count > 1 ? Pick(same).Name : $"std::move({Pick(same).Name})"); break;    // (The other arguments may be read after the move.)
                case Pass.Value: return null;
                case Pass.Pointer: parts.Add("&" + Pick(l).Name); break;
                case Pass.Move: parts.Add($"std::move({Pick(l).Name})"); break;
                default: parts.Add(Pick(l).Name); break;
            }
        }
        parts.Add(")");
        return Num([.. parts]);
    }

    // ---- declarations ----

    private void MakeConstexpr()
    {
        string n = New("ce");
        var s = new Scope { Ints = ["x", "r", "i"] };
        _program.Add(new Node(NodeKind.Statement, $"constexpr u32 {n}(u32 x) {{ u32 r = 1, t[4] = {{1, 2, 3, x}}; for (u32 i = 0; i < x + {_r.Next(1, 5)}; i++) {{ r += ", Pure(s), "; if (r % 7 == 3) continue; t[r & 3] ^= ", Pure(s), "; r ^= t[(i + r) & 3]; } return r; }\n"));
        _constants.Add(n);
    }

    private void MakeClass()
    {
        var c = new Class { Name = "C" + _classes.Count, Index = _classes.Count, Throws = Chance(0.35), Copies = Chance(0.9) };
        for (int k = _r.Next(3); k > 0 && _classes.Count > 0; k--)
        {
            Class b = Pick(_classes);
            bool v = Chance(0.35);
            string at = (v ? "!" : "") + b.Name;
            var add = b.Ancestors.Select(a => (a.Key, At: a.Value[0] == '!' ? a.Value : at + "/" + a.Value)).Append((b, at)).ToList();
            // No ancestor twice, unless it is the same object.
            if (c.Bases.Exists(o => o.C == b) || add.Exists(a => c.Ancestors.TryGetValue(a.Item1, out string? have) && have != a.Item2)) continue;
            c.Bases.Add((b, v));
            foreach (var (a, where) in add) c.Ancestors[a] = where;
            foreach (Virtual f in b.Virtuals) if (!c.Virtuals.Contains(f)) c.Virtuals.Add(f);
        }
        for (int k = _r.Next(3); k > 0 && _classes.Count > 0; k--) c.Members.Add(Pick(_classes));
        c.Copies &= c.Bases.TrueForAll(b => b.C.Copies) && c.Members.TrueForAll(m => m.Copies);
        var body = new List<object>();
        string bases = c.Bases.Count == 0 ? "" : " : " + string.Join(", ", c.Bases.Select(b => (b.Virtual ? "virtual " : "") + b.C.Name));
        string a0 = "a" + c.Index;
        body.Add($"struct {c.Name}{bases} {{\n  u32 {a0};{(Chance(0.3) ? $" char pad{c.Index};" : "")}\n");
        for (int k = 0; k < c.Members.Count; k++) body.Add($"  {c.Members[k].Name} m{c.Index}_{k};\n");
        var init = new List<string>();
        foreach (var (b, v) in c.Bases) if (!v || Chance(0.7)) init.Add($"{b.Name}(x + {_r.Next(9)})");
        foreach (Class v in c.Ancestors.Keys) if (c.Bases.TrueForAll(b => b.C != v) && Chance(0.5) && c.HasVirtual(v)) init.Add($"{v.Name}(x * 3)");
        init.Add($"{a0}(x)");
        for (int k = 0; k < c.Members.Count; k++) if (Chance(0.8)) init.Add($"m{c.Index}_{k}(x ^ {_r.Next(9)})");
        body.Add($"  {c.Name}(u32 x = {_r.Next(50)}) : {string.Join(", ", init)} {{ live++; {Ev("x")} {(c.Throws ? $"if (x % {_r.Next(3, 12)} == 1) {{ live--; throw {Pick(["E0{x}", "E1{{x}, 2}", "EY(x)"])}; }} " : "")}}}\n");
        string Each(string how, string field) => string.Join(", ", [.. c.Bases.Select(b => $"{b.C.Name}({string.Format(how, "o")})"), .. c.Ancestors.Keys.Where(v => c.HasVirtual(v) && c.Bases.TrueForAll(b => b.C != v)).Select(v => $"{v.Name}({string.Format(how, "o")})"),
            $"{a0}(o.{a0})", .. Enumerable.Range(0, c.Members.Count).Select(k => $"m{c.Index}_{k}({string.Format(how, $"o.m{c.Index}_{k}")})")]);
        if (!c.Copies) body.Add($"  {c.Name}(const {c.Name}&) = delete; {c.Name}& operator=(const {c.Name}&) = delete;\n");
        else
        {
            body.Add($"  {c.Name}(const {c.Name}& o) : {Each("{0}", "")} {{ live++; {Ev(a0)} }}\n");
            body.Add($"  {c.Name}({c.Name}&& o) noexcept : {Each("std::move({0})", "")} {{ live++; o.{a0} = 9; {Ev(a0)} }}\n");
            string assign = string.Concat(c.Bases.Where(b => !b.Virtual).Select(b => $"{b.C.Name}::operator=({{0}}); "));
            body.Add($"  {c.Name}& operator=(const {c.Name}& o) {{ {string.Format(assign, "o")}{a0} = o.{a0}; {Ev(a0)} return *this; }}\n");
            if (Chance(0.7)) body.Add($"  {c.Name}& operator=({c.Name}&& o) noexcept {{ {string.Format(assign, "std::move(o)")}{a0} = o.{a0}; {Ev(a0)} return *this; }}\n");
        }
        int own = _r.Next(3);
        bool poly = own > 0 || c.Virtuals.Count > 0 || c.Bases.Count > 0 || Chance(0.6);
        body.Add($"  {(poly ? "virtual " : "")}~{c.Name}() {{ live--; {Ev(a0)} }}\n");
        _classes.Add(c);
        body.Add($"  u32 get() const {{ return {a0}{string.Concat(c.Bases.Select(b => $" * 5 + {b.C.Name}::get()"))}{string.Concat(Enumerable.Range(0, c.Members.Count).Select(k => $" + m{c.Index}_{k}.get()"))}; }}\n");
        // Every function that two bases have in common needs a last word here.
        bool diamond = c.Bases.Count > 1;
        foreach (Virtual f in c.Virtuals) if (diamond || Chance(0.5)) Method(f, true);
        for (int k = own; k > 0; k--) { var f = new Virtual("v" + _virtuals.Count, _virtuals.Count); _virtuals.Add(f); Method(f, false); c.Virtuals.Add(f); }
        if (Chance(0.4)) body.Add($"  bool operator==(const {c.Name}& o) const {{ return get() == o.get(); }}\n  auto operator<=>(const {c.Name}& o) const {{ return {a0} <=> o.{a0}; }}\n");
        if (Chance(0.3)) body.Add($"  {c.Name}& operator+=(u32 k) {{ {a0} += k; return *this; }}\n  friend u32 operator+(const {c.Name}& p, const {c.Name}& q) {{ return p.{a0} + q.get(); }}\n");
        body.Add("};\n");
        _program.Add(new Node(NodeKind.Fixed, [.. body]));

        void Method(Virtual f, bool over)
        {
            c.Own.Add(f);
            var s = new Scope { Ints = ["x", a0], Writable = [a0], This = c, Virtuals = f.Index, Functions = 0, Value = true };
            for (int k = 0; k < c.Members.Count; k++) s.Objects.Add(($"m{c.Index}_{k}", c.Members[k], false));
            _depth = 2;
            body.Add(new Node(NodeKind.Fixed, $"  virtual u32 {f.Name}(u32 x){(over ? " override" : "")} {{\n", Block(s, _r.Next(1, 3)), "  return ", Effect(s), "; }\n"));
            _depth = 0;
        }
    }

    private void MakeBox()
    {
        string n = New("Box");
        Class c = Pick(_classes);
        int e = _event;
        _event += 6;
        _program.Add($"template <class T, int N = {_r.Next(1, 6)}> struct {n} {{\n  T t[2]; u32 k; static inline u32 made = 0;\n  {n}(u32 x) : t{{T(x), T(x + N)}}, k(N) {{ ev({e + 1}, ++made); }}\n  ~{n}() {{ ev({e + 2}, k); }}\n"
            + $"  u32 use(u32 y) {{ return sum(t[y & 1], k) + N; }}\n  template <class U> requires (sizeof(U) < 8) u32 as(U u) {{ return u + N; }}\n  template <class U> u32 as(U u) {{ return u * N; }}\n}};\n"
            + $"template <int N> struct {n}<u32, N> {{ u32 k; {n}(u32 x) : k(x) {{}} u32 use(u32 y) {{ ev({e + 3}, y); return k % N + y; }} template <class U> u32 as(U u) {{ return u; }} }};\n"
            + $"template <class T> struct {n}<T*, 2> {{ T t; {n}(u32 x) : t(x) {{}} u32 use(u32 y) {{ ev({e + 4}, y); return t.get(); }} template <class U> u32 as(U u) {{ return u + 1; }} }};\n");
        foreach (string t in (string[])[c.Name, "u32", "unsigned char", $"{Pick(_classes).Name}*, 2", $"{c.Name}, 9", $"{n}<u32, 3>"]) if (Chance(0.5) && !t.StartsWith(n, StringComparison.Ordinal)) _boxes.Add($"{n}<{t}>");
    }

    private void MakeFunction()
    {
        var ps = new List<(Pass How, Class? C)>();
        var s = new Scope { Functions = _functions.Count, Value = true };
        var text = new List<string>();
        for (int k = _r.Next(1, 4); k > 0; k--)
        {
            string n = New("p");
            Class? c = Chance(0.35) ? null : Pick(_classes);
            Pass how = c == null ? Pass.Int : (Pass)_r.Next(1, 5);
            if (how == Pass.Value && (!c!.Copies || ps.Exists(p => p.How == Pass.Value))) how = Pass.Const;
            ps.Add((how, c));
            text.Add(how switch { Pass.Int => $"u32 {n}", Pass.Const => $"const {c!.Name}& {n}", Pass.Value => $"{c!.Name} {n}", Pass.Move => $"{c!.Name}&& {n}", _ => $"{c!.Name}* {n}" });
            if (c == null) { s.Ints.Add(n); s.Writable.Add(n); }
            else s.Objects.Add((how == Pass.Pointer ? $"(*{n})" : n, c, how == Pass.Const));
        }
        Class? ret = Chance(0.3) ? Pick(_classes) : null;
        if (ret is { Copies: false }) ret = null;
        s.Returns = ret;
        s.Value = ret == null;
        string name = New("f");
        Node body = Block(s, _r.Next(2, 6));
        _program.Add(new Node(NodeKind.Fixed, $"{(Chance(0.3) ? "static " : "")}{(Chance(0.3) ? "__attribute__((noinline)) " : "")}{ret?.Name ?? "u32"} {name}({string.Join(", ", text)}) {{\n", body, "  ", Return(s), "\n}\n"));
        _functions.Add(new Function(name, ret, ps));
    }

    private Node Return(Scope s)
    {
        if (s.Returns is not { } c) return s.Value ? new Node(NodeKind.Fixed, "return ", Effect(s), ";") : ";";
        var l = s.Objects.FindAll(o => o.C == c && o.Name[0] != '(' && !o.Const);
        return l.Count > 0 && Chance(0.5) ? $"return std::move({Pick(l).Name});" : new Node(NodeKind.Fixed, $"return {c.Name}(", Pure(s), ");");
    }

    // ---- statements ----

    private Node Block(Scope s, int count)
    {
        _depth++;
        var l = new List<object>();
        for (int k = 0; k < count; k++) l.Add(Statement(s));
        _depth--;
        return new Node(NodeKind.Fixed, [.. l]);
    }

    private Node St(params object[] parts) => new(NodeKind.Statement, [.. parts, "\n"]);

    private Node Statement(Scope s)
    {
        for (; ; )
        {
            int k = _r.Next(40);
            switch (k)
            {
                case 0 or 1: { string n = New("n"); Node e = Effect(s); s.Ints.Add(n); s.Writable.Add(n); return St($"u32 {n} = ", e, ";"); }
                case 2 or 3 when s.Writable.Count > 0: return St(Pick(s.Writable), Pick([" = ", " += ", " ^= "]), Effect(s), ";");
                case 4 or 5 or 6 or 7: return Object(s);
                case 8: return St($"ev({++_event}, ", Effect(s), ");");
                case 9 or 10 when _depth < 4:
                {
                    Node a = Block(s.Inner(), _r.Next(1, 4));
                    return Chance(0.5) ? St("if (", Cond(s), ") {\n", a, "}") : St("if (", Cond(s), ") {\n", a, "} else {\n", Block(s.Inner(), _r.Next(1, 4)), "}");
                }
                case 11 or 12 when _depth < 4:
                {
                    string i = New("i");
                    Scope t = s.Inner();
                    t.InLoop = true;
                    t.Ints.Add(i);
                    return St($"for (u32 {i} = 0; {i} < {_r.Next(1, 5)}; {i}++) {{\n", Block(t, _r.Next(1, 4)), "}");
                }
                case 13 or 14 or 15 when _depth < 4: return Try(s);
                case 16 when !s.InHandler || Chance(0.5): return St("if (", Cond(s), ") throw ", Thrown(s), ";");
                case 17 when s.InLoop: return St("if (", Cond(s), Chance(0.5) ? ") break;" : ") continue;");
                case 18 when s.Returns != null || s.Value: return St("if (", Cond(s), ") { ", Return(s), " }");
                case 19 or 20: return Lambda(s);
                case 21 or 22: return Pointers(s);
                case 23 or 24 or 25 or 26: return Library(s);
                case > 31: return Feature(s);
                case 27: return St($"{{ constexpr u32 k = {Pick(_constants)}({_r.Next(9)}); {Ev("k")} volatile u32 v = {_r.Next(9)}; {Ev($"{Pick(_constants)}(v)")} }}");
                case 28 when _depth < 4:
                {
                    var l = new List<object> { "switch (", Pure(s, 1), " % 4) {\n" };
                    for (int c = 0; c < 3; c++) { l.Add(Chance(0.2) ? "default: {\n" : $"case {c}: {{\n"); if (l[^1] is "default: {\n") c = 3; l.Add(Block(s.Inner(), _r.Next(1, 3))); l.Add(Chance(0.7) ? "} break;\n" : "}\n"); }
                    return St([.. l, "}"]);
                }
                case 29 when _boxes.Count > 0:
                {
                    string n = New("b"), v = New("n");
                    Node a = Pure(s, 1), b = Pure(s, 1);
                    s.Ints.Add(v);
                    return St($"{Pick(_boxes)} {n}(", a, $"); u32 {v} = {n}.use(", b, $") + {n}.as({Pick(["(short)3", "7l", "'a'", "2u"])});");
                }
                case 30 when _depth < 4: return St("{\n", Block(s.Inner(), _r.Next(1, 4)), "}");
                case 31 when s.Objects.Count > 0 && _depth < 3:
                {
                    // A static object, made at the first pass, destroyed at the end.
                    Class c = Pick(_classes);
                    if (c.MayThrow) continue;
                    string n = New("st");
                    Node a = Pure(s, 1);
                    s.Objects.Add((n, c, false));
                    return St($"static {c.Name} {n}(", a, ");");
                }
            }
        }
    }

    private object Thrown(Scope s) => Pick(["E0{", "E1{{", "EY(", "std::runtime_error(std::to_string("]) switch
    {
        "E0{" => new Node(NodeKind.Fixed, "E0{", Pure(s, 1), "}"), "E1{{" => new Node(NodeKind.Fixed, "E1{{", Pure(s, 1), "}, 4}"),
        "EY(" => new Node(NodeKind.Fixed, "EY(", Pure(s, 1), ")"), _ => new Node(NodeKind.Fixed, "std::runtime_error(std::to_string(", Pure(s, 1), "))"),
    };

    private Node Try(Scope s)
    {
        var l = new List<object> { "try {\n", Block(s.Inner(), _r.Next(2, 5)), "}" };
        Scope t = s.Inner();
        t.InHandler = true;
        bool any = false;
        foreach (var (type, how) in (ReadOnlySpan<(string, string)>)[("E1&", "{0}.w"), ("const E0&", "{0}.v"), ("E0", "{0}.v"), ("EX&", "{0}.x()"), ("std::exception&", "std::string({0}.what()).size()")])
        {
            string x = New("e"), what = $"{type} {x}", e = string.Format(how, x);
            if (!Chance(0.4)) continue;
            any = true;
            Scope u = t.Inner();
            u.Ints.Add($"u32({e})");
            l.AddRange([$" catch ({what}) {{\n{Ev(e)}\n", Block(u, _r.Next(0, 3)), Chance(0.2) ? "throw;\n}" : "}"]);
        }
        if (!any || Chance(0.4)) l.AddRange([" catch (...) {\n", Block(t, _r.Next(0, 3)), Chance(0.15) ? "throw;\n}" : "}"]);
        return St([.. l]);
    }

    private Node Object(Scope s)
    {
        string n = New("o");
        Class c = Pick(_classes);
        var same = s.Objects.FindAll(o => o.C.Is(c));
        for (; ; )
            switch (_r.Next(9))
            {
                case 0 or 1: { Node e = Pure(s); s.Objects.Add((n, c, false)); return St($"{c.Name} {n}(", e, ");"); }
                case 2 when same.Count > 0 && c.Copies: { var o = Pick(same); s.Objects.Add((n, c, false)); return St($"{c.Name} {n} = {(o.Const || Chance(0.5) ? o.Name : $"std::move({o.Name})")};"); }
                case 3: { Node e = Pure(s); s.Objects.Add((n, c, true)); return St($"const {c.Name}& {n} = {c.Name}(", e, ");"); }
                case 4 when same.Count > 0: { var o = Pick(same); s.Objects.Add((n, c, o.Const)); return St($"{(o.Const ? "const " : "")}{c.Name}& {n} = {o.Name};"); }
                case 5 when Call(s, _functions.FindAll(f => f.Ret != null)) is { } call:
                {
                    string callee = ((string)call.Parts[0])[..^1];
                    Class r = _functions.Find(f => f.Name == callee)!.Ret!;
                    call = new Node(NodeKind.Fixed, call.Parts);
                    s.Objects.Add((n, r, false));
                    return St($"{r.Name} {n} = ", call, ";");
                }
                case 6 when same.Exists(o => !o.Const && o.C == c) && c.Copies:
                {
                    var o = Pick(same.FindAll(o => !o.Const && o.C == c));
                    return Chance(0.5) ? St($"{o.Name} = {c.Name}(", Pure(s, 1), ");") : St($"{o.Name} = {(Chance(0.5) ? Pick(same).Name : $"std::move({Pick(same.FindAll(x => !x.Const)).Name})")};");
                }
                case 7:
                {
                    Node a = Pure(s, 1), b = Pure(s, 1);
                    s.Objects.Add(($"{n}[1]", c, false));
                    return St($"{c.Name} {n}[{_r.Next(2, 4)}] = {{{c.Name}(", a, $"), {c.Name}(", b, ")};");
                }
                case 8: return St($"ev({++_event}, sum({c.Name}(", Pure(s, 1), "), ", Pure(s, 0), "));");
            }
    }

    private Node Lambda(Scope s)
    {
        string n = New("l"), how = Pick(["&", "=", "&"]);
        Scope t = s.Inner();
        if (how == "=") { if (s.Objects.Exists(o => !o.C.Copies)) how = "&"; else { t.Objects = [.. t.Objects.Select(o => (o.Name, o.C, true))]; t.Writable.Clear(); } }
        // Which captured objects are copied depends on what is named: by reference only, so that no copy is in doubt.
        if (how == "=") { t.Objects.Clear(); t.Calls.Clear(); }
        t.Ints.Add("arg");
        t.Writable.Add("arg");
        t.InLoop = false;
        t.Value = true;
        t.Returns = null;
        // What takes an address needs the object itself; an array's element is not captured by a name that is an expression.
        Node body = Block(t, _r.Next(1, 3)), r = Effect(t);
        s.Calls.Add(n);
        bool f = Chance(0.3);
        string self = s.This != null ? (how == "=" ? "=, this" : "&") : how;
        return St($"{(f ? "std::function<u32(u32)>" : "auto")} {n} = [{self}](u32 arg) {(Chance(0.3) ? "mutable " : "")}-> u32 {{\n", body, "return ", r, ";\n};");
    }

    private Node Pointers(Scope s)
    {
        string n = New("up");
        Class c = Pick(_classes);
        var up = c.Ancestors.Keys.Where(b => b.Virtuals.Count > 0 && b.Bases.Count + b.Virtuals.Count > 0).ToList();
        Class b = up.Count > 0 && Chance(0.7) ? Pick(up) : c;
        Node e = Pure(s, 1);
        bool poly = b.Virtuals.Count > 0;
        Class d = Pick(_classes);
        string kind = Chance(0.5) ? "unique" : "shared";
        s.Objects.Add(($"(*{n})", b, false));
        string more = poly ? $" ev({++_event}, dynamic_cast<{d.Name}*>({n}.get()) != nullptr); ev({++_event}, typeid(*{n}) == typeid({c.Name}));" : "";
        if (kind == "shared" && Chance(0.5)) more += $" {{ auto t = {n}; std::weak_ptr<{b.Name}> w = t; ev({++_event}, t.use_count() + !w.expired()); }}";
        return St($"std::{kind}_ptr<{b.Name}> {n} = std::make_{kind}<{c.Name}>(", e, ");", more);
    }

    private Node Library(Scope s)
    {
        string n = New("w");
        int k = _r.Next(3, 40), m = _r.Next(1, 9);
        string x = $"for (u32 i = 0; i < {k}; i++) ";
        Node e = Pure(s, 1);
        string done = $"ev({++_event}, r);";
        return _r.Next(13) switch
        {
            0 => St($"{{ u32 r = 0; std::vector<Cnt> v; {x}v.push_back(Cnt(i * ", e, $" % 100)); std::sort(v.begin(), v.end()); for (auto& c : v) r = r * 31 + c.v; v.erase(v.begin() + {m % k}); v.insert(v.begin(), Cnt(3)); r += v.size() * v[{m % k}].v; {done} }}"),
            1 => St($"{{ u32 r = 0; std::map<u32, std::string> v; {x}v[(i * 7 + ", e, $") % 23] += std::to_string(i); for (auto& [a, b] : v) r = r * 31 + a + b.size() * b[0]; v.erase(v.begin()); r ^= v.size() + v.count({m}); if (auto it = v.lower_bound({m}); it != v.end()) r += it->first; {done} }}"),
            2 => St($"{{ u32 r = 0; std::unordered_map<std::string, Cnt> v; {x}v[std::to_string((i + ", e, $") % 17)].v += i; for (u32 i = 0; i < 17; i++) if (auto it = v.find(std::to_string(i)); it != v.end()) r = r * 31 + it->second.v; r += v.size(); {done} }}"),
            3 => St($"{{ u32 r = 0; std::string a = std::to_string(", e, $"), b; {x}{{ b += a; b.insert(b.size() / 2, 1, 'a' + i % 26); if (b.size() > 60) b.erase({m}, 40); }} for (char c : b) r = r * 31 + c; r += b.find('c') + b.rfind(a) + (a < b); a.swap(b); std::string c = a.substr(a.size() / 2) + b; r ^= c.compare(a) < 0; r += c.size(); {done} }}"),
            4 => St("{ u32 r = 0; std::optional<Cnt> a, b = Cnt(", e, $"); r += a.has_value() + b->v; a = b; b.reset(); r += a.value_or(Cnt(1)).v + b.value_or(Cnt({m})).v; try {{ r += b.value().v; }} catch (std::bad_optional_access&) {{ r *= 3; }} {done} }}"),
            5 => St($"{{ u32 r = 0; std::variant<u32, std::string, Cnt> v = u32(", e, $"); for (int i = 0; i < {m}; i++) {{ r = r * 7 + std::visit([](auto& a) -> u32 {{ if constexpr (requires {{ a.size(); }}) return a.size(); else if constexpr (requires {{ a.v; }}) return a.v; else return a; }}, v); if (r % 3 == 0) v = std::string(r % 20, 'x'); else if (r % 3 == 1) v = Cnt(r); else v = r; r += v.index(); }} {done} }}"),
            6 => St("{ u32 r = 0; auto t = std::make_tuple(", e, $", Cnt({m}), std::string(\"ab\")); auto& [a, b, c] = t; a += b.v; c += 'z'; r = std::get<0>(t) + std::get<2>(t).size(); std::apply([&](auto&... z) {{ r += sizeof...(z); }}, t); {done} }}"),
            7 => St($"{{ u32 r = 0; std::set<Cnt> v; std::deque<Cnt> d; {x}{{ v.insert(Cnt((i * i + ", e, $") % 19)); if (i % 3) d.push_front(Cnt(i)); else d.push_back(Cnt(i)); }} for (auto& c : v) r = r * 31 + c.v; for (auto& c : d) r = r * 31 + c.v; d.pop_front(); r += d.size() + v.size(); {done} }}"),
            8 => St($"{{ std::vector<u32> v({k}); std::iota(v.begin(), v.end(), ", e, $"); std::transform(v.begin(), v.end(), v.begin(), [](u32 a) {{ return a * a % 101; }}); std::stable_sort(v.begin(), v.end(), [](u32 a, u32 b) {{ return a % 10 < b % 10; }}); v.erase(std::unique(v.begin(), v.end()), v.end()); u32 r = std::accumulate(v.begin(), v.end(), 0u, [](u32 a, u32 b) {{ return a * 31 + b; }}); r += std::count_if(v.begin(), v.end(), [&](u32 a) {{ return a > {m}; }}); std::reverse(v.begin(), v.end()); r ^= *std::max_element(v.begin(), v.end()) + v.front(); {done} }}"),
            9 => St("{ u32 r = 0; std::vector<Cnt> v(3, Cnt(", e, $")); try {{ r = v.at({m}).v; }} catch (const std::out_of_range&) {{ r = 77; }} auto w = v; w.resize({k}); v = std::move(w); r += v.size() + w.size(); {done} }}"),
            10 => St($"{{ std::vector<std::vector<u32>> v; {x}v.emplace_back(i % 5, i + ", e, $"); u32 r = 0; for (auto& a : v) for (u32 b : a) r = r * 31 + b; v.resize(v.size() / 2); std::vector<std::vector<u32>> w(v.rbegin(), v.rend()); r += w == v; r += w.size(); {done} }}"),
            11 => St($"{{ auto p = std::make_shared<Cnt>(", e, $"); std::vector<std::shared_ptr<Cnt>> v({m}, p); u32 r = p.use_count(); v.pop_back(); std::weak_ptr<Cnt> w = p; p.reset(); r = r * 31 + w.use_count(); v.clear(); r = r * 31 + w.expired(); {done} }}"),
            _ => St($"{{ std::vector<std::function<u32(u32)>> v; {x}if (i % 2) v.push_back([i](u32 a) {{ return a * i; }}); else v.push_back([c = Cnt(i)](u32 a) {{ return a + c.v; }}); u32 r = ", e, $"; for (auto& f : v) r = pass(f, r); {done} }}"),
        };
    }
}
