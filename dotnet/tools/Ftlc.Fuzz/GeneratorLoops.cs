namespace Ftlc.Fuzz;

/// <summary>Loops that a vectorizer takes: arrays of one or more types with steps, reversed, overlapping and shifted,
/// conditions, conversions, reductions and searches, called with many lengths.</summary>
public sealed partial class Generator
{
    private static readonly CTy[] LoopTypes = [CTy.U8, CTy.I8, CTy.I16, CTy.U16, CTy.I32, CTy.U32, CTy.I64, CTy.U64, CTy.F32, CTy.F64];
    private const int Room = 480, Longest = 100, Rim = 24;
    private readonly HashSet<CTy> _work = [];

    /// <summary>A program of such loops alone.</summary>
    public Node GenerateLoops()
    {
        var main = new List<object>();
        for (int k = _r.Next(3, 7); k > 0; k--) if (Chance(0.2)) SearchLoop(main); else if (Chance(0.25)) VectorLines(main); else VectorLoop(main);
        return new Node(NodeKind.Fixed, [Prelude, .. _program, new Node(NodeKind.Fixed, ["int main(void) {\n", .. main, "  return 0;\n}\n"])]);
    }

    private sealed class Loop
    {
        public List<(string Name, CTy Ty)> Reads = [], Scalars = [];
        public string I = "i";
        public bool Nested, Forward;
    }

    private void WorkArray(CTy t)
    {
        if (!_work.Add(t)) return;
        string n = N(t), a = "w" + n, value = CTypes.IsFloat(t)
            ? $"s % 61 == 0 ? -0.0 : s % 97 == 0 ? NAN : s % 89 == 0 ? INFINITY : ({n})((i32)(s >> 8) % 4096) / {Pick(["4", "3", "1024"])}"
            : $"({n})(s % 7 == 0 ? {CTypes.Literal(t, CTypes.Min(t))} : s % 11 == 0 ? {CTypes.Literal(t, CTypes.Max(t))} : s % 3 == 0 ? s >> 27 : s * 0x9E3779B97F4A7C15ul >> 13)";
        _program.Add($"static {n} {a}[{Room}] __attribute__((aligned(64)));\n");
        _program.Add($"static NOINLINE void r{a}(u64 s) {{ for (int i = 0; i < {Room}; i++) {{ s ^= s << 13; s ^= s >> 7; s ^= s << 17; {a}[i] = {value}; }} }}\n");
        _program.Add($"static NOINLINE void d{a}(void) {{ for (int i = 0; i < {Room}; i++) {Hash(t, a + "[i]")} }}\n");
    }

    private void VectorLoop(List<object> main)
    {
        string name = New("v");
        // Mostly one or two types, as in real loops.
        CTy t0 = Pick(LoopTypes), t1 = Chance(0.5) ? t0 : Pick(LoopTypes);
        var l = new Loop();
        CTy[] types = [t0, Chance(0.6) ? t0 : t1, t1];
        var ps = new List<string>();
        // Nothing that a names is what b and c name when the types differ.
        bool restricted = types[1] != t0 && types[2] != t0 && Chance(0.4);
        for (int k = 0; k < 3; k++)
        {
            CTy t = types[k];
            WorkArray(t);
            l.Reads.Add(("abc"[k].ToString(), t));
            ps.Add($"{(k > 0 && Chance(0.5) ? "const " : "")}{N(t)}* {(restricted ? "restrict " : "")}{"abc"[k]}");
        }
        for (int k = _r.Next(3); k > 0; k--)
        {
            CTy t = Pick([t0, t1, CTy.I32]);
            l.Scalars.Add(($"x{k}", t));
        }
        CTy count = Pick([CTy.I32, CTy.I32, CTy.U32, CTy.I64, CTy.U64, CTy.U16]);
        l.Nested = Chance(0.2);
        l.Forward = count == CTy.U32;   // i - 4 would be 4294967292
        // Results: each starts from something, and is added to in the body.
        var sums = new List<(string Name, CTy Ty, string Op)>();
        for (int k = Chance(0.55) ? _r.Next(1, 3) : 0; k > 0; k--)
        {
            CTy t = Chance(0.6) ? Pick([t0, t1]) : Pick([CTy.I32, CTy.U32, CTy.I64, CTy.U64, CTy.F64]);
            sums.Add(($"s{k}", t, CTypes.IsFloat(t) ? Pick(["+", "+", "+", "-", "*"]) : Pick(["+", "+", "+", "-", "*", "&", "|", "^", "min", "max"])));
        }
        var body = new List<object>();
        int temps = _r.Next(3);
        var locals = l.Scalars;
        for (int k = 0; k < temps; k++)
        {
            CTy t = Pick([t0, t1, CTypes.IsFloat(t0) ? t0 : CTy.I32]);
            Node e = LoopValue(l, t, _r.Next(1, 3));
            body.Add($"    {N(t)} y{k} = "); body.Add(e); body.Add(";\n");
            locals.Add(($"y{k}", t));
        }
        int stores = _r.Next(sums.Count > 0 ? 0 : 1, 3);
        if (stores > 0 && Chance(0.15))
        {
            Node c = LoopCondition(l);
            body.Add(new Node(NodeKind.Statement, "    if (", c, ") {\n", LoopStore(l, t0), "    } else {\n", LoopStore(l, t0), "    }\n"));
            stores--;
        }
        for (int k = 0; k < stores; k++)
        {
            Node s = LoopStore(l, t0);
            body.Add(Chance(0.2) ? new Node(NodeKind.Statement, "    if (", LoopCondition(l), ") {\n", s, "    }\n") : s);
        }
        foreach (var (n, t, op) in sums)
        {
            Node e = LoopValue(l, t, _r.Next(1, 3));
            CTy u = CTypes.IsFloat(t) ? t : CTypes.Unsigned(CTypes.Promoted(t));
            Node s = op switch
            {
                "min" or "max" => new Node(NodeKind.Statement, $"    {{ {N(t)} z = ", e, $"; {(Chance(0.5) ? $"if (z {(op == "min" ? "<" : ">")} {n}) {n} = z;" : $"{n} = {n} {(op == "min" ? "<" : ">")} z ? {n} : z;")} }}\n"),
                _ when CTypes.IsFloat(t) || CTypes.Bits(t) < 32 && op != "*" || !CTypes.Signed(t) && CTypes.Bits(t) >= 32 || op is "&" or "|" or "^" => new Node(NodeKind.Statement, $"    {n} {op}= ", e, ";\n"),
                _ => new Node(NodeKind.Statement, $"    {n} = ({N(t)})(({N(u)}){n} {op} ({N(u)})", e, ");\n"),
            };
            body.Add(Chance(0.25) ? new Node(NodeKind.Statement, "    if (", LoopCondition(l), ") ", s) : s);
        }
        string exit = "";
        if (Chance(0.12)) { body.Add("    if ("); body.Add(LoopCondition(l)); body.Add(") break;\n"); exit = "h((u64)i); "; }

        CTy it = count == CTy.U16 ? CTy.I32 : count;
        string nt = N(count), i = N(it);
        string head = exit != "" ? $"{i} i; for (i = 0; i < n; i++)" : _r.Next(8) switch
        {
            0 => $"for ({i} i = 0; i != n; i++)",
            1 => $"for ({i} i = n; i-- > 0;)",
            2 when CTypes.Signed(it) => $"for ({i} i = n - 1; i >= 0; i--)",
            3 => $"for ({i} i = 0; i < n; i += 2)",
            4 => $"for ({i} i = {_r.Next(4)}; i < n; i++)",
            5 => $"for ({i} i = 0; i < {_r.Next(1, Longest)}; i++)",
            _ => $"for ({i} i = 0; i < n; i++)",
        };
        string result = string.Concat(sums.Select(s => Hash(s.Ty, s.Name) + " "));
        foreach (var (n, t) in l.Scalars.Where(s => s.Name[0] == 'x')) ps.Add($"{N(t)} {n}");
        ps.Add($"{nt} n");
        _program.Add(new Node(NodeKind.Statement, [$"static {(Chance(0.7) ? "NOINLINE " : "")}void {name}({string.Join(", ", ps)}) {{\n",
            .. sums.Select(s => $"  {N(s.Ty)} {s.Name} = {(CTypes.IsFloat(s.Ty) ? FloatLiteral(s.Ty) : CTypes.Literal(s.Ty, Interesting(s.Ty)))};\n"),
            l.Nested ? $"  for (int j = 0; j < {_r.Next(1, 6)}; j++)\n" : "", $"  {(exit != "" ? "{ " : "")}{head} {{\n", .. body, $"  }}\n  {exit}{(exit != "" ? "}" : "")}{result}\n}}\n"]));

        // Offsets near each other make the pointers overlap; the rest of the time they are far apart.
        for (int c = _r.Next(6, 12); c > 0; c--)
        {
            int near = _r.Next(40);
            var args = new List<string>();
            for (int k = 0; k < 3; k++)
            {
                int at = Rim + (Chance(0.5) ? near + _r.Next(9) : _r.Next(40));
                args.Add($"w{N(types[k])} + {at}");
            }
            foreach (var (n, t) in l.Scalars.Where(s => s.Name[0] == 'x')) args.Add(ArgLiteral(t));
            args.Add(_r.Next(4) switch { 0 => _r.Next(Longest + 1), 1 => _r.Next(5), 2 => 8 * _r.Next(12) + _r.Next(-1, 2) is var q && q < 0 ? 0 : q, _ => _r.Next(70) } + "");
            string reset = string.Concat(types.Distinct().Select(t => $"rw{N(t)}({_r.Next(1, 1 << 30)}); ")), digest = string.Concat(types.Distinct().Select(t => $"dw{N(t)}(); "));
            main.Add(new Node(NodeKind.Statement, $"  H = {c}; {reset}{name}({string.Join(", ", args)}); {digest}printf(\"{name} %016lx\\n\", H);\n"));
        }
    }

    /// <summary>A loop that only reads, and stops at what it reads.</summary>
    private void SearchLoop(List<object> main)
    {
        string name = New("f");
        CTy t = Pick(LoopTypes), it = Pick([CTy.I32, CTy.U32, CTy.I64, CTy.U64]);
        WorkArray(t);
        bool pointer = Chance(0.3), f = CTypes.IsFloat(t);
        string Element() => pointer ? "*p" : Chance(0.8) ? "a[i]" : Chance(0.5) ? "b[i]" : $"a[i + {_r.Next(1, 9)}]";
        string Constant() => f ? FloatLiteral(t) : CTypes.Literal(t, Chance(0.7) ? _r.Next(0, 128) : Interesting(t));
        string Test()
        {
            string e = Element(), op = Pick(["==", "==", "!=", "<", ">", "<=", ">="]), c = Chance(0.3) ? "x" : Constant();
            return _r.Next(7) switch
            {
                0 when !f => $"((u32){e} - {_r.Next(1, 200)}u) < {_r.Next(1, 100)}u",
                1 when !f => $"({e} & {1 << _r.Next(7)}) {Pick(["==", "!="])} 0",
                2 => $"({e} > {Constant()} && {Element()} < {Constant()})",
                3 => $"({e} == {Constant()} || {Element()} == {c})",
                4 when !pointer => $"a[i] {op} b[i]",
                _ => $"{e} {op} {c}",
            };
        }
        string i = N(it), step = Chance(0.15) ? "i += 1, k += 3" : "i++";
        var body = new List<object>();
        for (int k = _r.Next(1, 4); k > 0; k--) body.Add(new Node(NodeKind.Statement, $"    if ({Test()}) break;\n"));
        string head = pointer ? $"const {N(t)}* p = a; const {N(t)}* e = a + n; for (; p {Pick(["<", "!="])} e; p++)" : $"{i} i; for (i = {(Chance(0.8) ? 0 : _r.Next(4))}; i < n; {step})";
        _program.Add(new Node(NodeKind.Statement, [$"static {(Chance(0.7) ? "NOINLINE " : "")}void {name}(const {N(t)}* a, const {N(t)}* b, {N(t)} x, {i} n) {{\n  long k = 0; {head} {{\n", .. body,
            $"  }}\n  h((u64)({(pointer ? "p - a" : "i")})); h((u64)k);\n}}\n"]));
        for (int c = _r.Next(6, 12); c > 0; c--)
        {
            // Mostly one value, so that the search goes on for a while.
            string fill = Chance(0.8) ? $"for (int i = 0; i < {Room}; i++) if (i % {_r.Next(20, 200)}) w{N(t)}[i] = {Constant()}; " : "";
            main.Add(new Node(NodeKind.Statement, $"  H = {c}; rw{N(t)}({_r.Next(1, 1 << 30)}); {fill}{name}(w{N(t)} + {_r.Next(40)}, w{N(t)} + {_r.Next(40)}, {ArgLiteral(t)}, {_r.Next(400)}); printf(\"{name} %016lx\\n\", H);\n"));
        }
    }

    /// <summary>The same computation for elements next to each other, written out: with lanes that differ, values that something
    /// else reads, and other accesses in between.</summary>
    private void VectorLines(List<object> main)
    {
        string name = New("l");
        CTy t0 = Pick(LoopTypes), t1 = Chance(0.8) ? t0 : Pick(LoopTypes);
        CTy[] types = [t0, t0, t1];
        var l = new Loop { I = "@" };
        for (int k = 0; k < 3; k++) { WorkArray(types[k]); l.Reads.Add(("abc"[k].ToString(), types[k])); }
        l.Scalars.Add(("x0", t0));
        l.Scalars.Add(("x1", t1));
        int n = Pick([2, 3, 4, 4, 5, 8, 9, 16]);
        string t = N(t0), v = LoopValue(l, t0, _r.Next(1, 4)).ToString();
        string At(string e, int k) => e.Replace("@", k.ToString(), StringComparison.Ordinal);
        string Value(int k) => At(Chance(0.06) ? LoopValue(l, t0, 1).ToString() : v, k);
        int[] order = [.. Enumerable.Range(0, n)];
        if (Chance(0.2)) _r.Shuffle(order);
        string index = LoopIndex(l, true);
        var body = new List<object>();
        bool first = Chance(0.5);
        if (first) foreach (int k in order) body.Add(new Node(NodeKind.Statement, $"  {t} y{k} = {Value(k)};\n"));
        if (first && Chance(0.3)) _r.Shuffle(order);
        foreach (int k in order)
        {
            if (Chance(0.05)) body.Add(new Node(NodeKind.Statement, $"  {Pick(["a", "a", "c"])}[{_r.Next(12)}] += 1;\n"));
            body.Add(new Node(NodeKind.Statement, $"  a[{At(index, k)}] = {(first ? $"y{k}" : Value(k))};\n"));
        }
        if (first) foreach (int k in order) if (Chance(0.15)) body.Add(new Node(NodeKind.Statement, $"  {Hash(t0, $"y{k}")}\n"));
        // Lanes declared twice would not compile; a statement that goes leaves its uses, and such a program is no smaller one.
        _program.Add(new Node(NodeKind.Statement, [$"static {(Chance(0.7) ? "NOINLINE " : "")}void {name}({t}* a, const {t}* b, {N(t1)}* c, {t} x0, {N(t1)} x1) {{\n", .. body, "}\n"]));
        for (int c = _r.Next(4, 8); c > 0; c--)
        {
            int near = Rim + _r.Next(20);
            string Place() => $"{near + (Chance(0.5) ? _r.Next(9) : 40 * _r.Next(6))}";
            string reset = string.Concat(types.Distinct().Select(t => $"rw{N(t)}({_r.Next(1, 1 << 30)}); ")), digest = string.Concat(types.Distinct().Select(t => $"dw{N(t)}(); "));
            main.Add(new Node(NodeKind.Statement, $"  H = {c}; {reset}{name}(w{t} + {Place()}, w{t} + {Place()}, w{N(t1)} + {Place()}, {ArgLiteral(t0)}, {ArgLiteral(t1)}); {digest}printf(\"{name} %016lx\\n\", H);\n"));
        }
    }

    /// <summary>An index that stays within the arrays: the counter is at most <see cref="Longest"/>, the rows five.</summary>
    private string LoopIndex(Loop l, bool store)
    {
        string i = l.I, k = Chance(0.45) ? "" : _r.Next(-8, 9) is var d && d < 0 && !l.Forward ? $" - {-d}" : $" + {Math.Abs(d)}";
        if (l.Nested && Chance(0.5)) return $"{Pick(["j * 16 + ", "j + "])}{i}{k}";
        return _r.Next(store ? 20 : 18) switch
        {
            0 => $"2 * {i}{k}",
            1 => $"{Longest} - {i}{k}",
            2 => $"{Pick(["3", "4"])} * {i} + {_r.Next(4)}",
            3 when !store => $"{_r.Next(20)}",
            _ => $"{i}{k}",
        };
    }

    private Node LoopStore(Loop l, CTy t)
    {
        return new Node(NodeKind.Statement, $"      a[{LoopIndex(l, true)}] {(CTypes.IsFloat(t) && Chance(0.2) ? "+=" : !CTypes.IsFloat(t) && Chance(0.2) ? Pick(["^=", "|=", "&="]) : "=")} ", LoopValue(l, t, _r.Next(1, 4)), ";\n");
    }

    private Node LoopCondition(Loop l)
    {
        CTy t = Pick(l.Reads).Ty;
        Node a = LoopValue(l, t, 1), b = Chance(0.5) ? LoopConstant(t) : LoopValue(l, t, 1);
        Node c = I(CTy.I32, 0, 1, "(", a, $" {Pick(["<", ">", "<=", ">=", "==", "!="])} ", b, ")");
        return Chance(0.15) ? I(CTy.I32, 0, 1, "(", c, Pick([" && ", " || "]), LoopCondition(l), ")") : c;
    }

    private Node LoopConstant(CTy t) => CTypes.IsFloat(t) ? F(t, FloatLiteral(t)) : Full(t, CTypes.Literal(t, Chance(0.6) ? _r.Next(0, 100) : Interesting(t)));

    /// <summary>A value of type t made of what the loop reads. Arithmetic is done where it cannot overflow.</summary>
    private Node LoopValue(Loop l, CTy t, int depth)
    {
        string n = N(t);
        bool f = CTypes.IsFloat(t);
        Node Made(params object[] parts) => f ? F(t, parts) : Full(t, parts);
        if (depth <= 0 || Chance(0.2))
        {
            var same = l.Reads.Where(r => r.Ty == t).ToList();
            var scalar = l.Scalars.Where(r => r.Ty == t).ToList();
            if (same.Count > 0 && Chance(0.75)) return Made($"{Pick(same).Name}[{LoopIndex(l, false)}]");
            if (scalar.Count > 0 && Chance(0.6)) return Made(Pick(scalar).Name);
            if (Chance(0.2)) return Made($"({n}){l.I}");
            if (Chance(0.3)) return LoopConstant(t);
            // Another type's element. Nothing of a float goes into an integer: it may not fit.
            var fit = l.Reads.Where(r => f || !CTypes.IsFloat(r.Ty)).ToList();
            if (fit.Count == 0) return LoopConstant(t);
            var x = Pick(fit);
            return x.Ty == t ? Made($"{x.Name}[{LoopIndex(l, false)}]") : Made($"({n}){x.Name}[{LoopIndex(l, false)}]");
        }
        Node A() => LoopValue(l, t, depth - 1);
        if (f)
            switch (_r.Next(10))
            {
                case 0: return F(t, "(", LoopCondition(l), " ? ", A(), " : ", A(), ")");
                case 1: return F(t, t == CTy.F32 ? "fabsf(" : "fabs(", A(), ")");
                case 2: return F(t, t == CTy.F32 ? "sqrtf(" : "sqrt(", A(), ")");
                case 3: return F(t, "(", A(), " / ", A(), ")");
                case 4: return F(t, "-(", A(), ")");
                case 5: { Node x = A(), y = A(); string z = New("z"); return F(t, $"({{ {n} {z}a = ", x, $", {z}b = ", y, $"; {z}a {Pick(["<", ">"])} {z}b ? {z}a : {z}b; }})"); }
                default: return F(t, "(", A(), Pick([" + ", " - ", " * ", " * "]), A(), ")");
            }
        // Narrow types are computed in int, wide ones without a sign; two narrow elements multiply in int.
        CTy p = CTypes.Promoted(t), u = CTypes.Unsigned(p);
        bool narrow = CTypes.Bits(t) < 32;
        switch (_r.Next(15))
        {
            case 0 or 1: return Full(t, "(", LoopCondition(l), " ? ", A(), " : ", A(), ")");
            case 2: return Full(t, $"({n})(", A(), $" >> {_r.Next(CTypes.Bits(t))})");
            case 3: return Full(t, $"({n})(({N(u)})", A(), $" << {_r.Next(CTypes.Bits(t))})");
            case 4: { Node x = A(), y = A(); string z = New("z"); return Full(t, $"({{ {n} {z}a = ", x, $", {z}b = ", y, $"; {z}a {Pick(["<", ">", "<=", ">="])} {z}b ? {z}a : {z}b; }})"); }
            case 5 when narrow: { Node x = A(), y = A(); string z = New("z"); return Full(t, $"({n})({{ int {z} = ", x, " - ", y, $"; {z} < 0 ? -{z} : {z}; }})"); }
            case 6 when narrow: return Full(t, $"({n})((", A(), " + ", A(), Pick([" + 1) >> 1)", ") >> 1)", ") >> 2)", ") / 2)"]));
            case 7 when !narrow:
            {
                // A product of narrower elements.
                var small = l.Reads.Where(r => !CTypes.IsFloat(r.Ty) && CTypes.Bits(r.Ty) < CTypes.Bits(t)).ToList();
                if (small.Count == 0) goto default;
                var (x, y) = (Pick(small), Pick(small));
                return Full(t, $"({n})(({N(u)}){x.Name}[{LoopIndex(l, false)}] * ({N(u)}){y.Name}[{LoopIndex(l, false)}])");
            }
            case 8: return Full(t, $"({n})~", A());
            case 9: return Full(t, $"({n})(({N(u)})0 - ({N(u)})", A(), ")");
            case 10: return Full(t, $"({n})(", A(), Pick([" & ", " | ", " ^ "]), A(), ")");
            case 11 when !narrow: { Node x = A(); string z = New("z"); return Full(t, $"({{ {n} {z} = ", x, $"; {z} < 0 ? ({n})(0 - ({N(u)}){z}) : {z}; }})"); }
            case 12: return Full(t, $"({n})(({N(u)})", A(), $" * {_r.Next(2, 300)}u)");
            // Clamped.
            case 13 when !narrow: { Node x = A(); string z = New("z"); return Full(t, $"({{ {n} {z} = ", x, $"; {z} < {(CTypes.Signed(t) ? "-9" : "3")} ? 0 : {z} > 255 ? 255 : {z}; }})"); }
            default: return Full(t, $"({n})(({N(u)})", A(), Pick([" + ", " + ", " - ", " * "]), $"({N(u)})", A(), ")");
        }
    }
}
