namespace Ftlc.Fuzz;

/// <summary>Random C programs without undefined, unspecified or implementation-dependent behaviour (beyond x86-64 Linux).
/// The range of every integer expression is known, so signed arithmetic is written plainly where it cannot overflow and
/// through unsigned types elsewhere: the compiler sees both.</summary>
public sealed partial class Generator(int seed)
{
    private readonly Random _r = new(seed);
    private readonly List<Node> _program = [];
    private readonly List<Func> _funcs = [];
    private readonly List<Struct> _structs = [];
    private int _n;

    private sealed record Var(string Name, CTy Ty, Int128 Lo, Int128 Hi, bool Writable, string? Struct = null);
    private sealed record Arr(string Name, CTy Ty, int Len);        // Len: a power of two
    private sealed record Func(string Name, CTy Ret, List<CTy> Params);
    private sealed record Field(string Name, CTy Ty, int Bits, int Len);
    private sealed record Struct(string Name, List<Field> Fields);
    private sealed class Scope
    {
        public List<Var> Vars = [];
        public List<Arr> Arrs = [];
        public List<(string Name, Struct S)> Objs = [];
        public Scope Inner() => new() { Vars = [.. Vars], Arrs = [.. Arrs], Objs = [.. Objs] };
    }

    private bool Chance(double p) => _r.NextDouble() < p;
    private T Pick<T>(IReadOnlyList<T> l) => l[_r.Next(l.Count)];
    private string New(string p) => p + _n++;
    private CTy IntTy() => Chance(0.04) ? CTy.Bool : Chance(0.05) ? Chance(0.5) ? CTy.I128 : CTy.U128 : Pick(CTypes.Ints);
    private CTy FloatTy() => Chance(0.08) ? CTy.LD : Chance(0.5) ? CTy.F32 : CTy.F64;
    private CTy AnyTy() => Chance(0.3) ? FloatTy() : IntTy();
    private static string N(CTy t) => CTypes.Name(t);

    public const string Prelude = """
        #include <stdio.h>
        #include <string.h>
        #include <stdlib.h>
        #include <stdarg.h>
        #include <math.h>
        typedef signed char i8; typedef unsigned char u8; typedef short i16; typedef unsigned short u16; typedef int i32; typedef unsigned u32;
        typedef long i64; typedef unsigned long u64; typedef __int128 i128; typedef unsigned __int128 u128;
        #define NOINLINE __attribute__((noinline))
        static u64 H;
        static NOINLINE void h(u64 x) { H = (H ^ x) * 0x100000001b3ul; H ^= H >> 29; }
        static void hf(float x) { u32 b; if (x != x) { h(7); return; } memcpy(&b, &x, 4); h(b); }
        static void hd(double x) { u64 b; if (x != x) { h(7); return; } memcpy(&b, &x, 8); h(b); }
        static void hq(u128 x) { h((u64)x); h((u64)(x >> 64)); }
        static void hl(long double x) { u64 b; u16 e; if (x != x) { h(7); return; } memcpy(&b, &x, 8); memcpy(&e, (char*)&x + 8, 2); h(b); h(e); }
        static NOINLINE void hb(const void* p, long n) { const u8* q = p; for (long i = 0; i < n; i++) h(q[i]); }

        """;

    public Node Generate()
    {
        int structs = _r.Next(3);
        for (int k = 0; k < structs; k++) MakeStruct();
        // Global arrays that functions read and write; all of them go into the hash after each call.
        var globals = new Scope();
        for (int k = _r.Next(2, 6); k > 0; k--)
        {
            CTy t = Chance(0.35) ? Pick([CTy.F32, CTy.F64]) : Pick(CTypes.Ints);
            var a = new Arr(New("g"), t, Pick([16, 64, 128]));
            globals.Arrs.Add(a);
            _program.Add($"static {N(t)} {a.Name}[{a.Len}]{(Chance(0.2) ? " __attribute__((aligned(32)))" : "")};\n");
        }
        for (int k = _r.Next(3); k > 0; k--)
        {
            CTy t = Pick(CTypes.Ints);
            string n = New("gv");
            globals.Vars.Add(new Var(n, t, CTypes.Min(t), CTypes.Max(t), true));
            _program.Add($"static {(Chance(0.2) ? "volatile " : "")}{N(t)} {n} = {CTypes.Literal(t, Interesting(t))};\n");
        }
        foreach (Struct st in _structs)
        {
            if (Chance(0.6))
            {
                string n = New("gs");
                _program.Add($"static {st.Name} {n}[8];\n");
                for (int k = 0; k < 3; k++) globals.Objs.Add(($"{n}[{_r.Next(8)}]", st));
                _program.Add($"static NOINLINE void h{n}(void) {{ for (int i = 0; i < 8; i++) h{st.Name}({n}[i]); }}\n");
                _hashes.Add($"  h{n}();\n");
            }
            if (Chance(0.7)) StructFunction(st);
        }
        int count = _r.Next(6, 14);
        var main = new List<object>();
        for (int k = 0; k < count; k++) Function(globals, main);
        if (Chance(0.3)) VectorLoop(main);
        var reset = new List<object> { "static NOINLINE void reset(u32 s) {\n" };
        foreach (Arr a in globals.Arrs)
            reset.Add(CTypes.IsFloat(a.Ty)
                ? $"  for (int i = 0; i < {a.Len}; i++) {{ s = s * 1103515245u + 12345u; {a.Name}[i] = ({N(a.Ty)})((i32)(s >> 12) - 500000) / {Pick(["16", "3", "1024"])}; }}\n"
                : $"  for (int i = 0; i < {a.Len}; i++) {{ s = s * 1103515245u + 12345u; {a.Name}[i] = ({N(a.Ty)})(s >> {_r.Next(17)}){(CTypes.Bits(a.Ty) == 64 ? $" * ({N(a.Ty)}){(CTypes.Signed(a.Ty) ? "65537" : "0x9E3779B97F4A7C15ul")}" : "")}; }}\n");
        reset.Add("}\n");
        _program.Add(new Node(NodeKind.Fixed, [.. reset]));
        var digest = new List<object> { "static void digest(const char* n) {\n" };
        foreach (Arr a in globals.Arrs)
            digest.Add(new Node(NodeKind.Statement, $"  for (int i = 0; i < {a.Len}; i++) {Hash(a.Ty, a.Name + "[i]")}\n"));
        foreach (Var v in globals.Vars) digest.Add(new Node(NodeKind.Statement, $"  {Hash(v.Ty, v.Name)}\n"));
        foreach (string x in _hashes) digest.Add(new Node(NodeKind.Statement, x));
        digest.Add("  printf(\"%s %016lx\\n\", n, H);\n}\n");
        _program.Add(new Node(NodeKind.Fixed, [.. digest]));
        _program.Add(new Node(NodeKind.Fixed, ["int main(void) {\n", .. main, "  return 0;\n}\n"]));
        return new Node(NodeKind.Fixed, [Prelude, .. _program]);
    }

    private readonly List<string> _hashes = [];
    private readonly List<(string Name, Struct S, CTy Extra)> _structFuncs = [];

    /// <summary>Takes a struct by value, changes it, returns it.</summary>
    private void StructFunction(Struct st)
    {
        string n = New("sf");
        CTy x = AnyTy();
        var s = new Scope();
        s.Vars.Add(new Var("x", x, IsF(x) ? 0 : CTypes.Min(x), IsF(x) ? 0 : CTypes.Max(x), true));
        s.Objs.Add(("s", st));
        (_depth, _budget, _pure) = (3, 100, true);
        _program.Add(new Node(NodeKind.Statement, $"static {(Chance(0.6) ? "NOINLINE " : "")}{st.Name} {n}({N(CTy.I32)} a, {st.Name} s, {N(x)} x) {{\n", StructOp(s), StructOp(s), Assign(s), StructOp(s), "  return s;\n}\n"));
        _structFuncs.Add((n, st, x));
    }

    private static string Hash(CTy t, string e) => t switch
    {
        CTy.F32 => $"hf({e});", CTy.F64 => $"hd({e});", CTy.LD => $"hl({e});", CTy.I128 or CTy.U128 => $"hq((u128)({e}));", _ => $"h((u64)({e}));",
    };

    private void MakeStruct()
    {
        var s = new Struct(New("S"), []);
        for (int k = _r.Next(1, 7); k > 0; k--)
        {
            string n = New("f");
            if (Chance(0.3))
            {
                CTy t = Pick([CTy.I32, CTy.U32, CTy.U32, CTy.I64, CTy.U64, CTy.U8, CTy.I16]);
                s.Fields.Add(new Field(n, t, _r.Next(1, CTypes.Bits(t) + 1), 0));
            }
            else s.Fields.Add(new Field(n, Chance(0.03) ? CTy.LD : Chance(0.25) ? FloatTy() is var f && f == CTy.LD ? CTy.F64 : f : IntTy(), 0, Chance(0.2) ? Pick([2, 4, 8]) : 0));
        }
        _structs.Add(s);
        _program.Add($"{(Chance(0.15) ? "#pragma pack(1)\n" : "#pragma pack()\n")}typedef struct {{ {string.Join(" ", s.Fields.Select(f => $"{N(f.Ty)} {f.Name}{(f.Bits > 0 ? $":{f.Bits}" : f.Len > 0 ? $"[{f.Len}]" : "")};"))} }} {s.Name};\n#pragma pack()\n");
        _program.Add(new Node(NodeKind.Fixed, [$"static void h{s.Name}({s.Name} x) {{\n",
            .. s.Fields.Select(f => (object)new Node(NodeKind.Statement, f.Len > 0 ? $"  for (int i = 0; i < {f.Len}; i++) {Hash(f.Ty, $"x.{f.Name}[i]")}\n" : $"  {Hash(f.Ty, "x." + f.Name)}\n")), "}\n"]));
    }

    // ---- functions ----

    private void Function(Scope globals, List<object> main)
    {
        string name = New("t");
        int kind = _r.Next(10);
        CTy ret = AnyTy();
        var ps = new List<CTy>();
        for (int k = _r.Next(1, Chance(0.1) ? 12 : 6); k > 0; k--) ps.Add(AnyTy());
        var s = globals.Inner();
        var names = new List<string>();
        foreach (CTy p in ps)
        {
            string n = New("p");
            names.Add(n);
            s.Vars.Add(new Var(n, p, CTypes.IsFloat(p) ? 0 : CTypes.Min(p), CTypes.IsFloat(p) ? 0 : CTypes.Max(p), true));
        }
        // Pure functions may be called inside expressions, where the order of evaluation is not fixed.
        bool pure = kind < 3;
        if (pure) { s.Arrs = []; s.Objs = []; s.Vars.RemoveAll(v => v.Name.StartsWith("gv", StringComparison.Ordinal)); }
        var body = new List<object>();
        _depth = 0;
        _budget = 400;
        _pure = pure;
        int locals = _r.Next(1, 5);
        for (int k = 0; k < locals; k++) body.Add(Declare(s));
        if (Chance(0.35)) body.Add(DeclareArray(s));
        if (_structs.Count > 0 && Chance(0.5)) body.Add(DeclareStruct(s));
        for (int k = _r.Next(1, 7); k > 0; k--) body.Add(Statement(s, false));
        string attr = Chance(0.4) ? "NOINLINE " : Chance(0.2) ? "inline " : "";
        _program.Add(new Node(NodeKind.Statement, [$"static {attr}{N(ret)} {name}({string.Join(", ", ps.Zip(names, (t, n) => N(t) + " " + n))}) {{\n", .. body,
            "  return ", Convert(ret, Expr(s, ret, 3)), ";\n}\n"]));
        if (pure && ps.Count <= 6) _funcs.Add(new Func(name, ret, ps));
        for (int c = 0; c < 4; c++)
        {
            var call = new List<object> { $"  H = {_r.Next()}; reset({_r.Next(1, 1 << 30)}u); " };
            string args = string.Join(", ", ps.Select(ArgLiteral));
            call.Add(Hash(ret, $"{name}({args})") + $" digest(\"{name}.{c}\");\n");
            main.Add(new Node(NodeKind.Statement, [.. call]));
        }
    }

    private string ArgLiteral(CTy t)
    {
        if (!CTypes.IsFloat(t)) return CTypes.Literal(t, Interesting(t));
        return FloatLiteral(t);
    }

    private string FloatLiteral(CTy t)
    {
        string s = Pick(["0.0", "-0.0", "1.0", "-1.0", "0.5", "3.0", "0.1", "1e10", "-2.5", "1e-30", "123456.789", "-7.0", "2147483648.0", "1e38", "0.333"]);
        return t == CTy.F32 ? s + "f" : t == CTy.LD ? s + "L" : s;
    }

    private Int128 Interesting(CTy t)
    {
        Int128 lo = CTypes.Min(t), hi = CTypes.Max(t);
        if (t == CTy.Bool) return _r.Next(2);
        Int128 v = _r.Next(9) switch
        {
            0 => 0, 1 => 1, 2 => -1, 3 => lo, 4 => hi, 5 => _r.Next(-100, 100), 6 => (Int128.One << _r.Next(CTypes.Bits(t) - 1)) + _r.Next(-1, 2),
            7 => _r.NextInt64(), _ => _r.Next(),
        };
        if (v >= lo && v <= hi) return v;
        // Into the range, keeping the low bits.
        v &= hi;
        return v;
    }

    private int _depth, _budget;
    private bool _pure;

    // ---- statements ----

    private Node Declare(Scope s)
    {
        CTy t = AnyTy();
        string n = New("v");
        Node e = Convert(t, Expr(s, t, 2));
        s.Vars.Add(new Var(n, t, CTypes.IsFloat(t) ? 0 : CTypes.Min(t), CTypes.IsFloat(t) ? 0 : CTypes.Max(t), true));
        return new Node(NodeKind.Statement, $"  {(Chance(0.04) ? "volatile " : "")}{N(t)} {n} = ", e, ";\n");
    }

    private Node DeclareArray(Scope s)
    {
        CTy t = Chance(0.3) ? Pick([CTy.F32, CTy.F64]) : Pick(CTypes.Ints);
        string n = New("a");
        int len = Pick([4, 8, 16, 32]);
        int given = _r.Next(1, len + 1);
        var parts = new List<object> { $"  {N(t)} {n}[{len}] = {{" };
        for (int k = 0; k < Math.Min(given, 8); k++) { parts.Add(Convert(t, Expr(s, t, 1))); parts.Add(", "); }
        parts.Add("};\n");
        s.Arrs.Add(new Arr(n, t, len));
        return new Node(NodeKind.Statement, [.. parts]);
    }

    private Node DeclareStruct(Scope s)
    {
        Struct st = Pick(_structs);
        string n = New("s");
        var parts = new List<object> { $"  {st.Name} {n} = {{" };
        foreach (Field f in st.Fields)
        {
            if (Chance(0.3)) continue;
            parts.Add($".{f.Name} = ");
            if (f.Len > 0) parts.Add("{");
            parts.Add(Convert(f.Ty, Expr(s, f.Ty, 1)));
            if (f.Len > 0) parts.Add("}");
            parts.Add(", ");
        }
        parts.Add("};\n");
        s.Objs.Add((n, st));
        return new Node(NodeKind.Statement, [.. parts]);
    }

    private Node Body(Scope outer, bool loop)
    {
        Scope s = outer.Inner();
        var l = new List<object> { "{\n" };
        if (Chance(0.3)) l.Add(Declare(s));
        for (int k = _r.Next(1, 4); k > 0; k--) l.Add(Statement(s, loop));
        l.Add("  }\n");
        return new Node(NodeKind.Statement, [.. l]);
    }

    private Node Statement(Scope s, bool loop)
    {
        _depth++;
        try
        {
            int k = _r.Next(100);
            if (!_pure && Chance(_types ? 0.25 : 0.03)) return Extra(s);
            if (_depth > 4) k %= 40;
            if (k < 22) return Assign(s);
            if (k < 30) return Compound(s);
            if (k < 36 && s.Arrs.Count > 0) return Store(s);
            if (k < 40 && s.Objs.Count > 0) return StructOp(s);
            if (k < 40) return Assign(s);
            if (k < 52)
            {
                Node c = Condition(s, 2);
                return Chance(0.5) ? new Node(NodeKind.Statement, "  if (", c, ") ", Body(s, loop))
                    : new Node(NodeKind.Statement, "  if (", c, ") ", Body(s, loop), "  else ", Body(s, loop));
            }
            if (k < 66 && s.Arrs.Count > 0) return ArrayLoop(s);
            if (k < 76) return CountedLoop(s);
            if (k < 84) return Switch(s);
            if (k < 87 && loop) return new Node(NodeKind.Statement, "  if (", Condition(s, 1), Chance(0.5) ? ") break;\n" : ") continue;\n");
            // These add to the hash, whose order would be unspecified in a function that expressions call.
            if (k < 92 && !_pure) return Library(s);
            if (k < 95 && !_pure) return Varargs(s);
            if (k < 97) return Goto(s);
            if (k < 98 && !_pure) return Chance(0.5) ? Vla(s) : Initializers(s);
            return Assign(s);
        }
        finally { _depth--; }
    }

    /// <summary>Variable-length arrays: sizes with side effects, pointers to rows, a goto back before the declaration.</summary>
    private Node Vla(Scope s)
    {
        int id = _n++;
        string n = $"n{id}", v = $"a{id}", t = Pick(["int", "short", "i64", "u8", "double"]), again = Chance(0.3) ? "volatile " : "";
        int k = _r.Next(1, 9);
        string outer = Pick([$"[{k}]", $"[{n}]", $"[{n} + {k}]"]), row = Pick([$"[{n}]", $"[{n}++]", $"[++{n}]", $"[{n} * 2 + 1]", $"[({{ char b[{n} + 1]; sizeof b; }})]"]);
        if (row.Contains("++", StringComparison.Ordinal)) outer = $"[{k}]";   // no order between the two
        string size = Pick([$"sizeof({t}[{n}])", $"sizeof({t}[{n}++])", $"sizeof(*(({t} (*)[++{n}]){v}))", $"sizeof(typeof({v}[0]))", $"sizeof({t}[{n}][{n} + {k}])", $"(u64)((char*)(({t} (*)[{n} + 3]){v} + 2) - (char*){v})",
            $"_Alignof({t}[{n}])", $"({n} > 4 ? sizeof({t}[{n}++]) : 7)"]);
        string jump = Chance(0.4) ? $"if (c{id}++ < {_r.Next(1, 40)}) goto L{id}; " : "";
        return new Node(NodeKind.Statement, $"  {{ {again}int c{id} = 0; int {n} = 1 + (int)(", Masked(Int(s, CTy.I32, 1), 7), $"); L{id}:; {t} {v}{outer}{row}; h(sizeof {v}); h(sizeof {v}[0]); h((u64){n});\n"
            + $"    for (u64 i = 0; i < sizeof {v} / sizeof {v}[0]; i++) for (u64 j = 0; j < sizeof {v}[0] / sizeof {v}[0][0]; j++) {v}[i][j] = ({t})((i * {_r.Next(1, 99)} + j * {_r.Next(1, 99)}) % 100);\n"
            + $"    typeof({v}[0])* p = {v}; p += sizeof {v} / sizeof {v}[0] - 1; h((u64)(*p)[sizeof *p / sizeof(**p) - 1]); h((u64)(p - {v})); h({size}); h((u64){n}); {(jump == "" ? $"goto L{id}x; L{id}x:;" : jump)} }}\n");
    }

    /// <summary>A static object with a random initializer: elided braces, designators, ranges, values that replace others.</summary>
    private Node Initializers(Scope s)
    {
        int id = _n++;
        int a = _r.Next(1, 4), b = _r.Next(2, 5), c = _r.Next(1, 4);
        string Value() => $"{_r.Next(-99, 999)}";
        bool ranges = true;   // Clang has none for locals
        string At(int n) { int x = _r.Next(n); return ranges && Chance(0.3) ? $"[{x} ... {_r.Next(x, n)}]" : $"[{x}]"; }
        // struct I { int x, y[b]; struct { int p, q; } z[c]; int w; }
        string List(int kind)
        {
            int n = kind switch { 0 => a + 1, 1 => b, 2 => c, 3 => 2, _ => 4 };
            var parts = new List<string>();
            int count = _r.Next(1, n + 2), at = 0;
            bool inside = false;   // the next element is somewhere within the last one: only a number fits everywhere
            for (int i = 0; i < count; i++)
            {
                string d = "";
                int inner = -1;   // what the element is: -1 for an int
                if (Chance(0.35) || at >= n)
                {
                    inside = false;
                    int m = _r.Next(n);
                    d = kind switch { 0 => At(n), 1 => At(n), 2 => At(n), 3 => m == 0 ? ".p" : ".q", _ => m switch { 0 => ".x", 1 => ".y", 2 => ".z", _ => ".w" } };
                    at = kind < 3 ? n - 1 : m;
                }
                inner = kind switch { 0 => 4, 2 => 3, 4 => at == 1 ? 1 : at == 2 ? 2 : -1, _ => -1 };
                if (d != "" && inner >= 0 && Chance(0.5))
                {
                    (string sub, inner) = inner switch { 1 => (At(b), -1), 2 => (At(c), 3), 3 => (Pick([".p", ".q"]), -1), _ => Pick([(".x", -1), (".w", -1), (".y" + At(b), -1), (".z" + At(c), 3), (".z" + At(c) + ".q", -1), (".y", 1)]) };
                    d += sub;
                    // (what follows a range of aggregates without braces of their own is nowhere defined, and GCC and Clang differ)
                    parts.Add(d + " = " + (inner >= 0 && (d.Contains("...", StringComparison.Ordinal) || Chance(0.75)) ? List(inner) : Value()));
                    inside = true;
                    at++;
                    continue;
                }
                bool braces = inner >= 0 && !inside && (d.Contains("...", StringComparison.Ordinal) || Chance(0.75));
                parts.Add((d == "" ? "" : d + " = ") + (braces ? List(inner) : Value()));
                inside |= inner >= 0 && !braces;
                at++;
            }
            return "{" + string.Join(", ", parts) + "}";
        }
        string all = List(0);
        ranges = false;
        return new Node(NodeKind.Statement, $"  {{ struct I {{ int x, y[{b}]; struct {{ int p, q; }} z[{c}]; int w; }}; static struct I o[{a + 1}] = {all}; struct I l = {(Chance(0.3) ? "o[0]" : List(4))};\n"
            + $"    for (u64 i = 0; i < sizeof o / 4; i++) h((u64)((int*)o)[i]); for (u64 i = 0; i < sizeof l / 4; i++) h((u64)((int*)&l)[i]); }}\n");
    }

    private Var? Target(Scope s, Func<Var, bool>? ok = null)
    {
        var l = s.Vars.Where(v => v.Writable && (ok == null || ok(v))).ToList();
        return l.Count == 0 ? null : Pick(l);
    }

    private Node Assign(Scope s)
    {
        if (Target(s) is not { } v) return new Node(NodeKind.Statement, "  ;\n");
        return new Node(NodeKind.Statement, $"  {v.Name} = ", Convert(v.Ty, Expr(s, v.Ty, 3)), ";\n");
    }

    private Node Compound(Scope s)
    {
        if (Target(s, v => v.Ty != CTy.Bool) is not { } v) return Assign(s);
        if (CTypes.IsFloat(v.Ty)) return new Node(NodeKind.Statement, $"  {v.Name} {Pick(["+=", "-=", "*=", "/="])} ", Float(s, v.Ty, 2), ";\n");
        CTy t = v.Ty, p = CTypes.Promoted(t);
        int bits = CTypes.Bits(p);
        bool wraps = !CTypes.Signed(p);
        switch (_r.Next(6))
        {
            case 0: return new Node(NodeKind.Statement, $"  {v.Name} {Pick(["&=", "|=", "^="])} ", Convert(t, Int(s, t, 2)), ";\n");
            // Narrow types cannot overflow int here, and converting back wraps.
            case 1 when wraps || CTypes.Bits(t) < 32: return new Node(NodeKind.Statement, $"  {v.Name} {Pick(["+=", "-="])} ", Convert(t, Int(s, t, 2)), ";\n");
            case 2: return new Node(NodeKind.Statement, $"  {v.Name} >>= ", Masked(Int(s, CTy.I32, 1), CTypes.Bits(t) - 1), ";\n");
            case 3 when wraps: return new Node(NodeKind.Statement, $"  {v.Name} <<= ", Masked(Int(s, CTy.I32, 1), bits - 1), ";\n");
            case 4: { int d = _r.Next(2, 1000); return new Node(NodeKind.Statement, $"  {v.Name} {Pick(["/=", "%="])} {(bits == 128 ? $"({N(t)}){d}" : d)};\n"); }
            case 5 when wraps || CTypes.Bits(t) < 32: return new Node(NodeKind.Statement, $"  {Pick([$"{v.Name}++", $"{v.Name}--", $"++{v.Name}", $"--{v.Name}"])};\n");
            default: return Assign(s);
        }
    }

    private Node Index(Scope s, int len) => Masked(Int(s, Pick([CTy.I32, CTy.U32, CTy.I64, CTy.U8]), 1), len - 1);

    private Node Store(Scope s)
    {
        Arr a = Pick(s.Arrs);
        return new Node(NodeKind.Statement, $"  {a.Name}[", Index(s, a.Len), "] = ", Convert(a.Ty, Expr(s, a.Ty, 2)), ";\n");
    }

    private Node StructOp(Scope s)
    {
        if (s.Objs.Count == 0) return Assign(s);
        var (n, st) = Pick(s.Objs);
        Field f = Pick(st.Fields);
        switch (_r.Next(8))
        {
            case 6 or 7 when _structFuncs.Where(f => f.S == st).ToList() is { Count: > 0 } l:
            {
                var (g, _, x) = Pick(l);
                Node arg = Convert(x, Expr(s, x, 1));
                return new Node(NodeKind.Statement, $"  {n} = {g}({_r.Next(9)}, {(Chance(0.3) ? $"{g}(1, {n}, 0)" : n)}, ", arg, ");\n");
            }
            case 0 when !_pure: return new Node(NodeKind.Statement, $"  h{st.Name}({n});\n");
            case 1:
            {
                string c = New("s");
                s.Objs.Add((c, st));
                return new Node(NodeKind.Statement, $"  {st.Name} {c} = {n};\n");
            }
            case 2 when s.Objs.Where(o => o.S == st && o.Name != n).ToList() is { Count: > 0 } l:
                return new Node(NodeKind.Statement, "  ", $"{n} = ", Condition(s, 1), $" ? {n} : {Pick(l).Name};\n");
            case 3: return new Node(NodeKind.Statement, $"  {{ {st.Name}* q = &{n}; q->{f.Name}{(f.Len > 0 ? $"[{_r.Next(f.Len)}]" : "")} = ", Convert(f.Ty, Expr(s, f.Ty, 2)), "; }\n");
            default: return new Node(NodeKind.Statement, $"  {n}.{f.Name}", f.Len > 0 ? new Node(NodeKind.Fixed, "[", Index(s, f.Len), "]") : "", " = ", Convert(f.Ty, Expr(s, f.Ty, 2)), ";\n");
        }
    }

    private Node CountedLoop(Scope s)
    {
        int n = _r.Next(1, 20);
        if (_budget / n < 1) return Assign(s);
        int saved = _budget;
        _budget /= n;
        string i = New("k");
        Scope t = s.Inner();
        CTy it = Pick([CTy.I32, CTy.I32, CTy.U32, CTy.I64, CTy.U64, CTy.U8, CTy.I16]);
        string head;
        switch (_r.Next(5))
        {
            case 0:     // down
                head = $"  for ({N(it)} {i} = {n}; {i} > 0; {i}--) ";
                t.Vars.Add(new Var(i, it, 1, n, false));
                break;
            case 1:
            {
                int step = _r.Next(1, 5);
                head = $"  for ({N(it)} {i} = 0; {i} < {n}; {i} += {step}) ";
                t.Vars.Add(new Var(i, it, 0, n - 1, false));
                break;
            }
            case 2 when CTypes.Signed(it):
                head = $"  for ({N(it)} {i} = -{n}; {i} <= {n / 2}; {i} += 2) ";
                t.Vars.Add(new Var(i, it, -n, n / 2, false));
                break;
            case 3:     // a bound that is only known when it runs
                head = $"  for ({N(it)} {i} = 0, n{i} = ({N(it)})({Masked(Int(s, CTy.U32, 1), Pick([7, 15]))}); {i} < n{i}; {i}++) ";
                t.Vars.Add(new Var(i, it, 0, 14, false));
                break;
            default:
                head = $"  for ({N(it)} {i} = 0; {i} != {n}; {i}++) ";
                t.Vars.Add(new Var(i, it, 0, n - 1, false));
                break;
        }
        Node b = Body(t, true);
        _budget = saved;
        return new Node(NodeKind.Statement, head, b);
    }

    /// <summary>The loops that vectorizers and loop optimizers look for.</summary>
    private Node ArrayLoop(Scope s)
    {
        if (_budget < 64) return Store(s);
        Arr a = Pick(s.Arrs), b = Pick(s.Arrs), c = Pick(s.Arrs);
        int len = Math.Min(a.Len, Math.Min(b.Len, c.Len));
        string i = New("k"), n = $"n{i}";
        CTy it = Pick([CTy.I32, CTy.I64, CTy.U64, CTy.U32]);
        var decl = $"  {{ {N(it)} {n} = ";
        Node count = Chance(0.5) ? new Node(NodeKind.Int, len.ToString()) : new Node(NodeKind.Int, $"({N(it)})(", Masked(Int(s, CTy.U32, 1), len - 1), ")");
        string loop = Chance(0.2) ? $"for ({N(it)} {i} = {n}; {i}-- > 0;) " : $"for ({N(it)} {i} = {_r.Next(3) / 2}; {i} < {n}; {i}{(Chance(0.12) ? " += 2" : "++")}) ";
        // While the loop runs only the elements at i are known; the element expression sees them as variables.
        Scope e = new();
        e.Vars.Add(new Var($"{b.Name}[{i}]", b.Ty, IsF(b.Ty) ? 0 : CTypes.Min(b.Ty), IsF(b.Ty) ? 0 : CTypes.Max(b.Ty), false));
        e.Vars.Add(new Var($"{c.Name}[{i}]", c.Ty, IsF(c.Ty) ? 0 : CTypes.Min(c.Ty), IsF(c.Ty) ? 0 : CTypes.Max(c.Ty), false));
        if (Chance(0.3)) e.Vars.Add(new Var($"(({N(CTy.I32)}){i})", CTy.I32, 0, len, false));
        if (Chance(0.3) && s.Vars.Count > 0) e.Vars.Add(Pick(s.Vars) with { Writable = false });
        Node Elem(CTy t, int d) => Convert(t, Expr(e, t, d));
        switch (_r.Next(11))
        {
            case 0:
            case 1:
                return new Node(NodeKind.Statement, decl, count, $"; {loop}{a.Name}[{i}] = ", Elem(a.Ty, 2), "; }\n");
            case 2:     // conditional store
                return new Node(NodeKind.Statement, decl, count, $"; {loop}if (", Condition(e, 1), $") {a.Name}[{i}] = ", Elem(a.Ty, 1), "; }\n");
            case 3:     // reduction
            {
                if (Target(s) is not { } v || e.Vars.Exists(x => x.Name == v.Name)) goto case 1;
                if (IsF(v.Ty)) return new Node(NodeKind.Statement, decl, count, $"; {loop}{v.Name} += ", Elem(v.Ty, 1), "; }\n");
                CTy u = CTypes.Unsigned(v.Ty);
                string op = Pick(["+", "^", "|", "&", "+", "*"]);
                return new Node(NodeKind.Statement, decl, count, $"; {loop}{v.Name} = ({N(v.Ty)})(({N(Wide(u))}){v.Name} {op} ({N(Wide(u))})", Elem(u, 1), "); }\n");
            }
            case 4:     // minimum or maximum
            {
                if (Target(s, v => v.Ty == b.Ty) is not { } v) goto case 1;
                string cmp = Pick(["<", ">"]);
                return new Node(NodeKind.Statement, decl, count, Chance(0.5) ? $"; {loop}if ({b.Name}[{i}] {cmp} {v.Name}) {v.Name} = {b.Name}[{i}]; }}\n"
                    : $"; {loop}{v.Name} = {b.Name}[{i}] {cmp} {v.Name} ? {b.Name}[{i}] : {v.Name}; }}\n");
            }
            case 5:     // counting
            {
                if (Target(s, v => v.Ty is CTy.U32 or CTy.U64 or CTy.U8 or CTy.U16) is not { } v || e.Vars.Exists(x => x.Name == v.Name)) goto case 1;
                return Chance(0.5) ? new Node(NodeKind.Statement, decl, count, $"; {loop}if (", Condition(e, 1), $") {v.Name}++; }}\n")
                    : new Node(NodeKind.Statement, decl, count, $"; {loop}{v.Name} += ", Condition(e, 1), "; }\n");
            }
            case 6:     // a neighbour: a dependence between iterations
            {
                int d = _r.Next(1, 9);
                string up = $"for ({N(it)} {i} = {d}; {i} < {n}; {i}++) ";
                Scope q = new();
                q.Vars.Add(new Var($"{a.Name}[{i} - {d}]", a.Ty, IsF(a.Ty) ? 0 : CTypes.Min(a.Ty), IsF(a.Ty) ? 0 : CTypes.Max(a.Ty), false));
                q.Vars.Add(e.Vars[0]);
                return new Node(NodeKind.Statement, decl, count, $"; {up}{a.Name}[{i}] = ", Convert(a.Ty, Expr(q, a.Ty, 2)), "; }\n");
            }
            case 7:     // pointers into one array, which may overlap
            {
                int x = _r.Next(a.Len / 2), y = _r.Next(a.Len / 2);
                Scope q = new();
                q.Vars.Add(new Var("*r", a.Ty, IsF(a.Ty) ? 0 : CTypes.Min(a.Ty), IsF(a.Ty) ? 0 : CTypes.Max(a.Ty), false));
                return new Node(NodeKind.Statement, $"  {{ {N(a.Ty)} *q = {a.Name} + {x}, *r = {a.Name} + {y}; for (int {i} = 0; {i} < {a.Len / 2}; {i}++, q++, r++) *q = ", Convert(a.Ty, Expr(q, a.Ty, 1)), "; }\n");
            }
            case 8:     // search with an early way out
            {
                if (Target(s, v => v.Ty is CTy.I32 or CTy.I64) is not { } v || e.Vars.Exists(x => x.Name == v.Name)) goto case 1;
                return new Node(NodeKind.Statement, decl, count, $"; {v.Name} = -1; {loop}if (", Condition(e, 1), $") {{ {v.Name} = ({N(v.Ty)}){i}; break; }} }}\n");
            }
            case 9:     // two statements in one body
                return new Node(NodeKind.Statement, decl, count, $"; {loop}{{ ", new Node(NodeKind.Statement, $"{a.Name}[{i}] = ", Elem(a.Ty, 1), "; "),
                    new Node(NodeKind.Statement, $"{b.Name}[{i}] = ", Elem(b.Ty, 1), "; "), "} }\n");
            default:    // reversed or scattered
                return new Node(NodeKind.Statement, decl, count, $"; {loop}{a.Name}[{(Chance(0.5) ? $"{len - 1} - {i}" : $"({i} * {_r.Next(1, 12)}) & {a.Len - 1}")}] = ", Elem(a.Ty, 1), "; }\n");
        }
    }

    private static bool IsF(CTy t) => CTypes.IsFloat(t);
    private static CTy Wide(CTy u) => CTypes.Bits(u) < 32 ? CTy.U32 : u;

    private Node Switch(Scope s)
    {
        CTy t = Pick([CTy.I32, CTy.U32, CTy.I64, CTy.U8, CTy.I8, CTy.U64]);
        int cases = _r.Next(2, 14);
        bool dense = Chance(0.6);
        Node x = dense ? Masked(Convert(t, Int(s, t, 2)), 15) : Convert(t, Int(s, t, 2));
        int from = dense ? _r.Next(4) : 0;
        var used = new HashSet<Int128>();
        var l = new List<object> { "  switch (", x, ") {\n" };
        for (int k = 0; k < cases; k++)
        {
            Int128 v = dense ? from + k : Interesting(t);
            if (!used.Add(v)) continue;
            bool range = dense && Chance(0.1) && used.Add(v + 1);
            l.Add($"  case {CTypes.Literal(CTypes.Promoted(t), v)}{(range ? $" ... {CTypes.Literal(CTypes.Promoted(t), v + 1)}" : "")}:\n");
            l.Add(Assign(s));
            if (!Chance(0.2)) l.Add("  break;\n");
            if (range) k++;
        }
        if (Chance(0.7)) { l.Add("  default:\n"); l.Add(Assign(s)); }
        l.Add("  ;}\n");
        return new Node(NodeKind.Statement, [.. l]);
    }

    private Node Goto(Scope s)
    {
        string l = New("L"), c = New("c");
        return new Node(NodeKind.Statement, $"  {{ int {c} = 0; {l}: {c}++;\n", Assign(s), $"  if ({c} < {_r.Next(1, 6)} && ", Condition(s, 1), $") goto {l}; }}\n");
    }

    private Node Varargs(Scope s)
    {
        string f = New("va");
        int n = _r.Next(1, 10);
        var body = new List<object>();
        var call = new List<object> { $"  {f}({n}" };
        for (int k = 0; k < n; k++)
        {
            CTy t = Pick([CTy.I32, CTy.U32, CTy.I64, CTy.U64, CTy.F64, CTy.F64, CTy.LD]);
            body.Add(Hash(t, $"va_arg(p, {N(t)})") + " ");
            call.Add(", ");
            call.Add(Convert(t, Expr(s, t, 1)));
        }
        call.Add(");\n");
        _program.Add(new Node(NodeKind.Statement, [$"static {(Chance(0.5) ? "NOINLINE " : "")}void {f}(int n, ...) {{ va_list p; va_start(p, n); ", .. body, "va_end(p); }\n"]));
        return new Node(NodeKind.Statement, [.. call]);
    }

    private Node Library(Scope s)
    {
        switch (_r.Next(8))
        {
            case 0 when s.Arrs.Count > 0:
            {
                Arr a = Pick(s.Arrs);
                int half = a.Len / 2;
                return new Node(NodeKind.Statement, $"  {Pick(["memcpy", "memmove"])}({a.Name}, {a.Name} + {half}, ", Masked(Int(s, CTy.U32, 1), half - 1), $" * sizeof *{a.Name});\n");
            }
            case 1 when s.Arrs.Count > 0:
            {
                Arr a = Pick(s.Arrs);
                int x = _r.Next(a.Len / 2), y = _r.Next(a.Len / 2);
                return new Node(NodeKind.Statement, $"  memmove({a.Name} + {x}, {a.Name} + {y}, ", Masked(Int(s, CTy.U32, 1), a.Len / 2 - 1), $" * sizeof *{a.Name});\n");
            }
            case 2 when s.Arrs.Count > 0:
            {
                Arr a = Pick(s.Arrs);
                if (IsF(a.Ty)) goto default;
                return new Node(NodeKind.Statement, $"  memset({a.Name}, ", Convert(CTy.I32, Int(s, CTy.I32, 1)), ", ", Masked(Int(s, CTy.U32, 1), a.Len - 1), ");\n");
            }
            case 3 when s.Arrs.Count > 0:
            {
                Arr a = Pick(s.Arrs), b = Pick(s.Arrs);
                int n = Math.Min(a.Len * CTypes.Bits(a.Ty), b.Len * CTypes.Bits(b.Ty)) / 8;
                return new Node(NodeKind.Statement, $"  {{ int r = memcmp({a.Name}, {b.Name}, ", Masked(Int(s, CTy.U32, 1), n - 1), "); h((u64)((r > 0) - (r < 0))); }\n");
            }
            case 4 when s.Arrs.Where(a => a.Ty is CTy.I8 or CTy.U8).ToList() is { Count: > 0 } l:
            {
                Arr a = Pick(l);
                return new Node(NodeKind.Statement, $"  {a.Name}[{a.Len - 1}] = 0; h(strlen((char*){a.Name})); {{ char* q = strchr((char*){a.Name}, ", Masked(Int(s, CTy.I32, 1), 127), $"); h(q ? (u64)(q - (char*){a.Name}) : 999); }}\n");
            }
            default:
            {
                // Formatted output, also of the C library itself.
                CTy t = Pick([CTy.I32, CTy.U32, CTy.I64, CTy.U64, CTy.F64, CTy.F64]);
                string fmt = t switch
                {
                    CTy.I32 => Pick(["%d", "%5d", "%-7d|", "%+d", "%08d", "% d", "%.4d"]), CTy.U32 => Pick(["%u", "%x", "%#X", "%o", "%10x"]),
                    CTy.I64 => Pick(["%ld", "%20ld", "%-21ld|"]), CTy.U64 => Pick(["%lu", "%lx", "%016lx"]),
                    _ => Pick(["%f", "%.3f", "%e", "%g", "%.17g", "%12.2f", "%a", "%G", "%.0f"]),
                };
                Node v = Convert(t, Expr(s, t, 2));
                return new Node(NodeKind.Statement, $"  {{ char b[400]; {N(t)} x = ", v, $"; {(t == CTy.F64 ? "if (x != x) x = 1; " : "")}int k = snprintf(b, sizeof b, \"{fmt}\", x); h((u64)k); hb(b, k); }}\n");
            }
        }
    }

    // ---- expressions ----

    private Node Expr(Scope s, CTy t, int d) => IsF(t) ? Float(s, t, d) : Int(s, t, d);

    private static Node I(CTy t, Int128 lo, Int128 hi, params object[] parts) => new(NodeKind.Int, parts) { Ty = t, Lo = lo, Hi = hi };
    private static Node F(CTy t, params object[] parts) => new(NodeKind.Float, parts) { Ty = t };

    private static Node Full(CTy t, params object[] parts) => I(t, CTypes.Min(t), CTypes.Max(t), parts);

    /// <summary>e as a t: a cast, unless it is one already.</summary>
    private static Node Convert(CTy t, Node e)
    {
        if (e.Ty == t) return e;
        if (IsF(t)) return F(t, $"({N(t)})(", e, ")");
        if (IsF(e.Ty)) throw new InvalidOperationException("float to integer without a check");
        if (t == CTy.Bool) return I(t, 0, 1, "(_Bool)(", e, ")");
        bool fits = e.Lo >= CTypes.Min(t) && e.Hi <= CTypes.Max(t);
        return I(t, fits ? e.Lo : CTypes.Min(t), fits ? e.Hi : CTypes.Max(t), $"({N(t)})(", e, ")");
    }

    private static Node Masked(Node e, int mask) => I(CTypes.Promoted(e.Ty), 0, mask, "((", e, $") & {mask})");

    private Node Condition(Scope s, int d)
    {
        switch (_r.Next(8))
        {
            case 0 when d > 0: return I(CTy.I32, 0, 1, "(", Condition(s, d - 1), Pick([" && ", " || "]), Condition(s, d - 1), ")");
            case 1 when d > 0: return I(CTy.I32, 0, 1, "!(", Condition(s, d - 1), ")");
            case 2: return I(CTy.I32, 0, 1, "((", Int(s, IntTy(), d), ") != 0)");
            case 3 or 4:
            {
                CTy f = FloatTy();
                return I(CTy.I32, 0, 1, "(", Float(s, f, d), Pick([" < ", " > ", " <= ", " >= ", " == ", " != "]), Float(s, f, d), ")");
            }
            default:
            {
                CTy t = IntTy();
                return I(CTy.I32, 0, 1, "(", Int(s, t, d), Pick([" < ", " > ", " <= ", " >= ", " == ", " != "]), Int(s, Chance(0.8) ? t : IntTy(), d), ")");
            }
        }
    }

    private Node IntLeaf(Scope s, CTy want)
    {
        if (Chance(0.75))
        {
            var vs = s.Vars.Where(v => !IsF(v.Ty)).ToList();
            if (vs.Count > 0)
            {
                Var v = Pick(vs);
                return I(v.Ty, v.Lo, v.Hi, v.Name);
            }
        }
        if (Chance(0.4))
        {
            var l = s.Arrs.Where(a => !IsF(a.Ty)).ToList();
            if (l.Count > 0) { Arr a = Pick(l); return Full(a.Ty, $"{a.Name}[", Index0(s, a.Len), "]"); }
        }
        if (Chance(0.4) && s.Objs.Count > 0)
        {
            var (n, st) = Pick(s.Objs);
            var fs = st.Fields.Where(f => !IsF(f.Ty)).ToList();
            if (fs.Count > 0)
            {
                Field f = Pick(fs);
                // A bit-field narrower than int promotes to int; a cast hides the difference between compilers for wide ones.
                if (f.Bits is > 0 and < 32 && Chance(0.8)) return BitField(f, $"{n}.{f.Name}");
                return Full(f.Ty, f.Bits > 0 ? $"({N(f.Ty)}){n}.{f.Name}" : $"{n}.{f.Name}{(f.Len > 0 ? $"[{_r.Next(f.Len)}]" : "")}");
            }
        }
        Int128 c = Interesting(want);
        return I(want, c, c, CTypes.Literal(want, c));
    }

    private static Node BitField(Field f, params object[] parts) => CTypes.Signed(f.Ty)
        ? I(CTy.I32, -(Int128.One << (f.Bits - 1)), (Int128.One << (f.Bits - 1)) - 1, parts) : I(CTy.I32, 0, (Int128.One << f.Bits) - 1, parts);

    /// <summary>The value of an assignment, in a variable of its own so that nothing else sees it.</summary>
    private Node AssignValue(Scope s, CTy t, int d)
    {
        if (_structs.Count > 0 && Chance(0.6))
        {
            Struct st = Pick(_structs);
            var l = st.Fields.Where(f => f.Bits is > 0 and < 32).ToList();
            if (l.Count > 0)
            {
                Field f = Pick(l);
                Node v = BitField(f, $"(z.{f.Name} {(Chance(0.7) ? "=" : Pick(["|=", "^=", "&="]))} ", Convert(f.Ty, Int(s, f.Ty, d - 1)), ")");
                return Full(CTy.I32, $"({{ {st.Name} z = {{.{f.Name} = 1}}; ", Chance(0.5) ? Arith(v, Constant(CTy.I32, _r.Next(-300, 300)), Pick(["-", "+", "*"])) : I(CTy.I32, 0, 1, "(", v, $" {Pick(["<", ">", ">=", "=="])} {_r.Next(-9, 9)})"), "; })");
            }
        }
        CTy u = Pick(CTypes.Ints);
        return Full(CTypes.Promoted(u), $"({{ {N(u)} z = ", Convert(u, Int(s, u, d - 1)), $"; +({Pick([$"z = z >> {_r.Next(8)}", "z |= 9", "z ^= 77", "z &= 1000", "z /= 3", "z %= 7"])}); }})");
    }

    private static Node Constant(CTy t, Int128 v) => I(t, v, v, CTypes.Literal(t, v));

    private Node Index0(Scope s, int len) => Chance(0.5) ? new Node(NodeKind.Fixed, _r.Next(len).ToString()) : s.Vars.FirstOrDefault(v => !IsF(v.Ty) && !v.Name.StartsWith('*')) is { } v
        ? I(CTypes.Promoted(v.Ty), 0, len - 1, $"({v.Name} & {len - 1})") : "0";

    /// <summary>An integer expression, of about the type <paramref name="t"/>; what it has is in the node.</summary>
    private Node Int(Scope s, CTy t, int d)
    {
        if (d <= 0) return IntLeaf(s, t);
        switch (_r.Next(25))
        {
            case 0 or 1: return IntLeaf(s, t);
            case 22 or 23: return AssignValue(s, t, d);
            case 24:
            {
                Node a = Int(s, t, d - 1);
                return I(a.Ty, a.Lo, a.Hi, "(", Int(s, IntTy(), 0), ", ", a, ")");
            }
            case 2 or 3 or 4 or 5 or 6: return Arith(Int(s, t, d - 1), Int(s, Chance(0.7) ? t : IntTy(), d - 1), Pick(["+", "-", "*", "+", "-"]));
            case 7 or 8 or 9:
            {
                Node a = Int(s, t, d - 1), b = Int(s, t, d - 1);
                CTy c = CTypes.Common(a.Ty, b.Ty);
                string op = Pick(["&", "|", "^"]);
                bool pos = op == "&" && b.Lo >= 0 && b.Hi <= CTypes.Max(c);
                return I(c, pos ? 0 : CTypes.Min(c), pos ? b.Hi : CTypes.Max(c), "(", a, $" {op} ", b, ")");
            }
            case 10 or 11: return Shift(Int(s, t, d - 1), Int(s, CTy.I32, d - 1));
            case 12 or 13: return Divide(s, t, d);
            case 14:
            {
                Node a = Int(s, t, d - 1), b = Int(s, t, d - 1);
                CTy c = CTypes.Common(a.Ty, b.Ty);
                return Full(c, "(", Condition(s, d - 1), " ? ", a, " : ", b, ")");
            }
            case 15: return Condition(s, d - 1);
            case 16:    // through a narrower or a wider type
                return Convert(IntTy(), Int(s, t, d - 1));
            case 17:
            {
                Node a = Int(s, t, d - 1);
                CTy c = CTypes.Promoted(a.Ty);
                return Full(c, "(~", a, ")");
            }
            case 18: return Builtin(s, t, d);
            case 19:    // a float, when it is in range
            {
                Node x = Float(s, Pick([CTy.F32, CTy.F64]), d - 1);
                string lim = Pick(["100", "1000000", "2000000000"]);
                return Full(CTy.I32, "({ ", N(x.Ty), " z = ", x, $"; z > -{lim}.0 && z < {lim}.0 ? (i32)z : 77; }})");
            }
            case 20 when _funcs.Count > 0:
            {
                var l = _funcs.Where(f => !IsF(f.Ret)).ToList();
                if (l.Count == 0 || _budget < 20) return IntLeaf(s, t);
                Func f = Pick(l);
                _budget -= 20;
                return Full(f.Ret, Call(s, f, d));
            }
            default:
            {
                Node a = Int(s, t, d - 1);
                return a.Lo > CTypes.Min(a.Ty) && CTypes.Signed(CTypes.Promoted(a.Ty)) && a.Ty != CTy.I128 ? I(CTypes.Promoted(a.Ty), -a.Hi, -a.Lo, "(- ", a, ")") : IntLeaf(s, t);
            }
        }
    }

    private Node Call(Scope s, Func f, int d)
    {
        var l = new List<object> { f.Name + "(" };
        for (int k = 0; k < f.Params.Count; k++)
        {
            if (k > 0) l.Add(", ");
            l.Add(Convert(f.Params[k], Expr(s, f.Params[k], Math.Min(d - 1, 1))));
        }
        l.Add(")");
        return new Node(NodeKind.Fixed, [.. l]);
    }

    private static Node Arith(Node a, Node b, string op)
    {
        CTy c = CTypes.Common(a.Ty, b.Ty);
        if (c is CTy.I128 or CTy.U128) return Full(c, $"({N(c)})((u128)", a, $" {op} (u128)", b, ")");
        if (!CTypes.Signed(c)) return Full(c, "(", a, $" {op} ", b, ")");
        Int128 lo, hi;
        if (op == "+") (lo, hi) = (a.Lo + b.Lo, a.Hi + b.Hi);
        else if (op == "-") (lo, hi) = (a.Lo - b.Hi, a.Hi - b.Lo);
        else
        {
            Int128[] p = [a.Lo * b.Lo, a.Lo * b.Hi, a.Hi * b.Lo, a.Hi * b.Hi];
            // Products of two 64-bit ranges can leave even Int128 only at the very corner, which is out of range anyway.
            (lo, hi) = (p.Min(), p.Max());
        }
        if (lo >= CTypes.Min(c) && hi <= CTypes.Max(c)) return I(c, lo, hi, "(", a, $" {op} ", b, ")");
        CTy u = CTypes.Unsigned(c);
        return Full(c, $"({N(c)})(({N(u)})", a, $" {op} ({N(u)})", b, ")");
    }

    private Node Shift(Node a, Node n)
    {
        CTy c = CTypes.Promoted(a.Ty);
        int bits = CTypes.Bits(c);
        Node by = Chance(0.5) ? new Node(NodeKind.Fixed, _r.Next(bits).ToString()) : Masked(n, bits - 1);
        if (Chance(0.5)) return I(c, a.Lo >= 0 ? 0 : a.Lo, a.Hi < 0 ? 0 : a.Hi, "(", a, " >> ", by, ")");
        if (!CTypes.Signed(c)) return Full(c, "(", a, " << ", by, ")");
        int k = _r.Next(bits);
        if (a.Lo >= 0 && a.Hi <= CTypes.Max(c) >> k) return I(c, 0, a.Hi << k, "(", a, $" << {k})");
        return Full(c, $"({N(c)})(({N(CTypes.Unsigned(c))})", a, " << ", by, ")");
    }

    private Node Divide(Scope s, CTy t, int d)
    {
        Node a = Int(s, t, d - 1);
        CTy c = CTypes.Promoted(a.Ty);
        string op = Pick(["/", "%"]);
        if (Chance(0.6))
        {
            // By a constant, which compilers turn into a multiplication.
            Int128 k = Chance(0.5) ? _r.Next(2, 1000) : Interesting(c);
            if (k == 0 || k == -1) k = 10;
            if (op == "%") { Int128 m = Int128.Abs(k == CTypes.Min(c) ? k + 1 : k); return I(c, a.Lo < 0 ? CTypes.Signed(c) ? -m : 0 : 0, m, "(", a, $" % {CTypes.Literal(c, k)})"); }
            return Full(c, "(", a, $" / {CTypes.Literal(c, k)})");
        }
        Node b = Int(s, c, d - 1);
        if (CTypes.Common(a.Ty, b.Ty) is var cc && !CTypes.Signed(cc)) return Full(cc, "(", a, $" {op} (", b, " | 1))");
        // A divisor from 1 to 1024.
        return Full(CTypes.Common(c, CTypes.Promoted(b.Ty)), "(", a, $" {op} (((", b, ") & 1023) + 1))");
    }

    private Node Builtin(Scope s, CTy t, int d)
    {
        Node a = Convert(CTy.U32, Int(s, CTy.U32, d - 1)), b = Convert(CTy.U64, Int(s, CTy.U64, d - 1));
        return _r.Next(9) switch
        {
            0 => I(CTy.I32, 0, 32, "__builtin_popcount(", a, ")"),
            1 => I(CTy.I32, 0, 64, "__builtin_popcountll(", b, ")"),
            2 => I(CTy.I32, 0, 31, "__builtin_clz(", a, " | 1)"),
            3 => I(CTy.I32, 0, 63, "__builtin_ctzll(", b, " | 0x8000000000000000ul)"),
            4 => Full(CTy.U32, "__builtin_bswap32(", a, ")"),
            5 => Full(CTy.U64, "__builtin_bswap64(", b, ")"),
            6 when _r.Next(1, 32) is var k => Full(CTy.U32, "({ u32 z = ", a, $"; z << {k} | z >> {32 - k}; }})"),
            7 => Full(CTy.I32, "({ i32 z; __builtin_add_overflow(", Convert(CTy.I32, Int(s, CTy.I32, d - 1)), ", ", Convert(CTy.I32, Int(s, CTy.I32, d - 1)), ", &z) ? z ^ 5 : z; })"),
            _ => Full(CTy.I64, "({ i64 z; __builtin_mul_overflow(", Convert(CTy.I64, Int(s, CTy.I64, d - 1)), ", ", Convert(CTy.I64, Int(s, t, d - 1)), ", &z) ? z ^ 5 : z; })"),
        };
    }

    private Node Float(Scope s, CTy t, int d)
    {
        if (d <= 0 || Chance(0.2))
        {
            var vs = s.Vars.Where(v => IsF(v.Ty) && (v.Ty <= t || Chance(0.3))).ToList();
            if (vs.Count > 0 && Chance(0.8)) { Var v = Pick(vs); return v.Ty == t ? F(t, v.Name) : F(t, $"({N(t)}){v.Name}"); }
            var l = s.Arrs.Where(a => a.Ty == t).ToList();
            if (l.Count > 0 && Chance(0.7)) { Arr a = Pick(l); return F(t, $"{a.Name}[", Index0(s, a.Len), "]"); }
            if (Chance(0.4)) return Convert(t, IntLeaf(s, IntTy()));
            return F(t, FloatLiteral(t));
        }
        switch (_r.Next(14))
        {
            case <= 5: return F(t, "(", Float(s, t, d - 1), Pick([" + ", " - ", " * ", " / ", " + ", " * "]), Float(s, t, d - 1), ")");
            case 6: return F(t, "(- ", Float(s, t, d - 1), ")");
            case 7: return Convert(t, Int(s, IntTy(), d - 1));
            case 8: return Convert(t, Float(s, FloatTy(), d - 1));
            case 9: return F(t, "(", Condition(s, d - 1), " ? ", Float(s, t, d - 1), " : ", Float(s, t, d - 1), ")");
            case 10 when t != CTy.LD:
            {
                string u = t == CTy.F32 ? "f" : "";
                return F(t, Pick(["sqrt", "fabs", "floor", "ceil", "trunc", "rint", "nearbyint", "round"]) + u + "(", Float(s, t, d - 1), ")");
            }
            case 11 when t != CTy.LD: return F(t, t == CTy.F32 ? "copysignf(" : "copysign(", Float(s, t, d - 1), ", ", Finite(s, t, d - 1), ")");
            case 12 when t != CTy.LD: return F(t, t == CTy.F32 ? "fmaf(" : "fma(", Float(s, t, d - 1), ", ", Float(s, t, d - 1), ", ", Float(s, t, d - 1), ")");
            case 13:
            {
                var l = _funcs.Where(f => f.Ret == t).ToList();
                if (l.Count == 0 || _budget < 20) goto default;
                _budget -= 20;
                return F(t, Call(s, Pick(l), d));
            }
            default: return Float(s, t, 0);
        }
    }

    // The sign of a NaN is not the same everywhere.
    private Node Finite(Scope s, CTy t, int d) => F(t, $"({{ {N(t)} z = ", Float(s, t, d), "; z != z ? 1 : z; })");
}
