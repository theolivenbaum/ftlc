namespace Ftlc.Fuzz;

// Unions, guarded loads and divisions (GeneratorGuards.cs), recursion and calls through pointers (GeneratorCalls.cs), structs that point to each other, goto into and out of loops, long double functions, _BitInt, GNU vectors. Each is
// a block of its own among the other statements, of small steps that the reducer can take away one by one.
public sealed partial class Generator
{
    /// <summary>The program is C23, for GCC 14 and Clang: with _BitInt.</summary>
    private bool _c23;

    public Node GenerateTypes()
    {
        _c23 = Chance(0.5);
        _types = true;
        Node p = Generate();
        return _c23 ? new Node(NodeKind.Fixed, "// c23\n", p) : p;
    }

    private bool _types;

    private Node Extra(Scope s) => _r.Next(_c23 ? 18 : 15) switch
    {
        0 => Union(s), 1 => Links(s), 2 => Labels(s), 3 => LongDouble(s), 4 or 5 => Vectors(s), 6 or 7 => Guards(s), 8 or 9 => Recursion(s), 10 or 11 => Pressure(s), 12 or 13 => Wide(s), 14 => Interpreter(s), _ => BitInts(s),
    };

    private Node Block(string head, int steps, Func<Node> step, string tail) => Block([head], steps, step, tail);

    private static Node Block(object[] head, int steps, Func<Node> step, string tail)
    {
        var l = new List<object> { "  {\n" };
        l.AddRange(head);
        for (int k = 0; k < steps; k++) l.Add(step());
        l.Add(tail + "  }\n");
        return new Node(NodeKind.Statement, [.. l]);
    }

    private static Node Step(params object[] parts) => new(NodeKind.Statement, ["    ", .. parts, "\n"]);

    // ---- unions ----

    private static readonly (string Name, int Count, CTy Ty)[] Members =
    [
        ("l", 0, CTy.U64), ("sl", 0, CTy.I64), ("i", 2, CTy.U32), ("si", 2, CTy.I32), ("h", 4, CTy.U16), ("b", 8, CTy.U8), ("sb", 8, CTy.I8), ("d", 0, CTy.F64), ("f", 2, CTy.F32), ("s.p", 0, CTy.U32),
        ("s.q", 0, CTy.I32), ("s.r", 0, CTy.I16),
    ];

    private bool _hasUnion;

    /// <summary>Writes of one member and reads of another, in objects that may be the same.</summary>
    private Node Union(Scope s)
    {
        if (!_hasUnion)
        {
            _hasUnion = true;
            _program.Add("union U { u64 l; i64 sl; u32 i[2]; i32 si[2]; u16 h[4]; u8 b[8]; i8 sb[8]; double d; float f[2]; struct { u32 p : 5; i32 q : 20; i16 r; } s; };\nstatic union U ug[4];\n");
            for (int k = 0; k < 3; k++)
            {
                var (w, r) = (Pick(Members), Pick(Members));
                _program.Add($"static NOINLINE void uf{k}(union U* a, union U* b, i32 k) {{ {Hash(r.Ty, "b->" + Index(r, "k"))} a->{Index(w, "1")} = ({N(w.Ty)}){(IsF(w.Ty) ? "k" : "(k * 77)")}; {Hash(r.Ty, "b->" + Index(r, "k"))} }}\n");
            }
        }
        string[] objects = ["u", "w[1]", "w[k & 3]", "ug[k & 3]", "ug[2]", "p[0]"];
        Node At((string Name, int Count, CTy Ty) m) => m.Count == 0 ? m.Name : new Node(NodeKind.Fixed, m.Name, "[", Chance(0.5) ? $"{_r.Next(m.Count)}" : Masked(Int(s, CTy.I32, 1), m.Count - 1), "]");
        return Block($"    union U u = {{ {_r.NextInt64()} }}, w[4] = {{ {{ 1 }}, {{ {_r.Next()} }} }}, *p = {Pick(["&u", "w + 2", "ug + 1"])}; int k = {_r.Next(9)};\n", _r.Next(4, 12), () =>
        {
            var (m, r) = (Pick(Members), Pick(Members));
            string o = Pick(objects), from = Pick(objects);
            return _r.Next(9) switch
            {
                // The sign of a NaN is up to the compiler, and the bytes are looked at.
                0 or 1 or 2 when IsF(m.Ty) => Step($"{{ {N(m.Ty)} f = ", Convert(m.Ty, Expr(s, m.Ty, 1)), $"; {o}.", At(m), " = f != f ? 1 : f; }"),
                0 or 1 or 2 => Step(o, ".", At(m), " = ", Convert(m.Ty, Expr(s, m.Ty, 1)), ";"),
                3 => Step(Hash(r.Ty, $"{from}.{Index(r, "k")}")),
                4 => Step($"{o} = {from};"),
                5 => Step($"uf{_r.Next(3)}(&{o}, &{from}, k);"),
                6 => Step("for (int i = 0; i < 4; i++) ", Pick([$"w[i].{Index(m, "i")} = ({N(m.Ty)})ug[i].{Index(Members[_r.Next(7)], "i")};", $"{Hash(m.Ty, $"w[i].{Index(m, "i")}")}", "ug[i].i[i & 1] ^= w[3 - i].h[i];"])),
                7 => Step($"k = (int)({from}.h[{_r.Next(4)}] & 1023);"),
                _ => Step($"p = {Pick(["&u", "w", "w + 3", "ug", "ug + (k & 3)"])};"),
            };
        }, "    h(u.l); hb(w, sizeof w); hb(ug, sizeof ug);\n");
    }

    private static string Index((string Name, int Count, CTy Ty) m, string k) => m.Count == 0 ? m.Name : $"{m.Name}[{k} & {m.Count - 1}]";

    // ---- structs that point to each other ----

    private string? _link;

    private Node Links(Scope s)
    {
        if (_link == null)
        {
            _link = N(Pick(CTypes.Ints));
            _program.Add($"struct N {{ i32 v; struct N *next; {_link} x; struct N *other; }};\nstruct M {{ struct M* m; struct N* n; i32 v; u16 a[3]; }};\nstatic struct N nn[8];\nstatic struct M mm[4];\n");
            _program.Add("static NOINLINE void link(int k) {\n  for (int i = 0; i < 8; i++) nn[i] = (struct N){ i, &nn[(i * 3 + k) & 7], " + _r.Next(100) + " - i, &nn[(i + k) & 7] };\n"
                + "  for (int i = 0; i < 4; i++) mm[i] = (struct M){ &mm[(i + 1) & 3], &nn[(i * k) & 7], i * 5, { 1, 2, 3 } };\n}\n");
            _program.Add("static NOINLINE void hashlinks(void) { for (int i = 0; i < 8; i++) { h(nn[i].v); h(nn[i].x); h(nn[i].next - nn); h(nn[i].other - nn); } for (int i = 0; i < 4; i++) { h(mm[i].v); h(mm[i].m - mm); h(mm[i].n - nn); h(mm[i].a[i % 3]); } }\n");
        }
        CTy x = CTypes.Ints.First(t => N(t) == _link);
        string P() => Pick(["p", "q", "p->next", "q->other", "p->other->next", "m->n", "m->m->n", "l.next"]);
        string M() => Pick(["m", "m->m", "o"]);
        return Block($"    link({_r.Next(9)}); struct N *p = nn + {_r.Next(8)}, *q = p->next, *t, l = *q; struct M *m = mm + {_r.Next(4)}, *o = mm;\n", _r.Next(5, 14), () => _r.Next(14) switch
        {
            0 or 1 => Step(P(), "->v = ", Convert(CTy.I32, Int(s, CTy.I32, 1)), ";"),
            2 => Step(P(), "->x = ", Convert(x, Int(s, x, 1)), ";"),
            3 => Step(M(), "->v = ", Convert(CTy.I32, Int(s, CTy.I32, 1)), ";"),
            4 => Step($"h({P()}->v); h({M()}->v); h({P()}->x);"),
            5 => Step($"{Pick(["p", "q"])} = {P()};"),
            6 => Step($"{Pick(["p", "q", "m->n", "p->other"])}->{Pick(["next", "other"])} = {P()};"),
            7 => Step("t = p->next; p->next = q->next; q->next = t;"),
            8 => Step($"*{Pick(["p", "q"])} = *{P()};"),
            9 => Step($"for (int i = 0; i < {_r.Next(1, 12)}; i++) {{ {Pick(["h(p->v); p = p->next;", "p->v = (i32)((u32)q->v % 1000) + i; p = p->next; q = q->other;", "q = q->next->other; q->x ^= 1;", "m->a[i % 3] = (u16)p->v; m = m->m;"])} }}"),
            10 => Step($"m->n = {P()}; {Pick(["m = m->m;", "o = m;", "m->m = o;"])}"),
            11 => Step($"{{ {_link}* r = &p->x; *r = ({_link})({P()}->v ^ 3); h(p->x); i32* z = &{M()}->v; *z = q->v; h(p->v); }}"),
            12 => Step($"if ({Pick(["p == q", "p->next != q", "p < q", "p->v > q->v", "m->n == p"])}) {Pick(["q = p->next;", "p->v = q->v;", "h(1);", "m = m->m;"])}"),
            _ => Step($"l = *{P()}; l.v ^= 5; *l.next = l; h(l.x);"),
        }, "    h(p - nn); h(q - nn); h(m - mm); h(l.v); hashlinks();\n");
    }

    // ---- goto ----

    /// <summary>Loops whose middles can be reached from outside and from each other; a counter ends it all.</summary>
    private Node Labels(Scope s)
    {
        int id = _n++, n = _r.Next(2, 6), limit = _r.Next(10, 60);
        string Jump() => $"goto K{id}_{_r.Next(n)};";
        var l = new List<object> { $"  {{ int c{id} = 0, li{id} = 0, lj{id} = 0;\n" };
        for (int k = 0; k < n; k++)
        {
            string label = $"K{id}_{k}: if (++c{id} > {limit}) goto K{id}x;\n", i = Chance(0.5) ? $"li{id}" : $"lj{id}";
            var body = new List<object> { Assign(s), label, Assign(s), Step("if (", Condition(s, 1), ") ", Chance(0.3) ? "break;" : Chance(0.3) ? "continue;" : Jump()), Step($"h({i});") };
            switch (_r.Next(4))
            {
                case 0: l.Add($"  for ({i} = 0; {i} < {_r.Next(1, 9)}; {i}++) {{\n"); break;
                case 1: l.Add($"  while ({i}++ < {_r.Next(5, 30)}) {{\n"); break;
                case 2: l.Add("  do {\n"); break;
                default: l.Add($"  switch ({i} & 3) {{ case 0: case 2: h(3);\n"); body[3] = Step("if (", Condition(s, 1), ") ", Jump()); if (Chance(0.5)) body.Add("    case 1:;\n"); break;
            }
            string end = ((string)l[^1]).Contains(" do {") ? $"  }} while (++{i} & 3);\n" : "  }\n";
            l.AddRange(body);
            l.Add(end);
            if (Chance(0.5)) l.Add(Step("if (", Condition(s, 1), ") ", Jump()));
        }
        l.Add($"  K{id}x: h(c{id}); h(li{id} * 100 + lj{id}); }}\n");
        return new Node(NodeKind.Statement, [.. l]);
    }

    // ---- long double ----

    private Node LongDouble(Scope s)
    {
        Node X() => new(NodeKind.Fixed, "(long double)(", Chance(0.3) ? Int(s, IntTy(), 1) : Float(s, FloatTy(), 1), ")");
        return new Node(NodeKind.Statement, "  {\n    long double x = ", X(), Pick([" * 0.3L", " / 7", " + 0.5L", ""]), ";\n    long double y = ", X(), "; int e = 0;\n",
            new Node(NodeKind.Fixed, [.. Enumerable.Range(0, _r.Next(3, 9)).Select(_ => (object)(_r.Next(13) switch
            {
                0 or 1 => Step($"x = {Pick(["floorl", "ceill", "truncl", "rintl", "nearbyintl", "roundl", "fabsl", "sqrtl"])}({Pick(["x", "y", "x + y", "x * y"])}); hl(x);"),
                // (The sign of a NaN is up to the compiler.)
                2 => Step($"y = {Pick(["fmodl(x, y)", "remainderl(x, y)", "fdiml(x, y)", "copysignl(x, y != y ? 1 : y)", "nextafterl(x, y)"])}; hl(y);"),
                3 => Step($"x = {Pick(["fminl", "fmaxl"])}(x, y) + 0.0L; hl(x);"),
                4 => Step($"x = fmal(x, y, {Pick(["1.0L", "x", "-y", "0.1L"])}); hl(x);"),
                5 => Step($"x = {Pick(["ldexpl", "scalbnl"])}(y, {_r.Next(-80, 80)}); hl(x);"),
                6 => Step("if (isfinite(x)) { y = frexpl(x, &e); hl(y); h(e); }"),
                7 => Step("if (isfinite(x)) { long double w; y = modfl(x, &w); hl(y); hl(w); }"),
                8 => Step("if (isfinite(x) && x != 0) { h(ilogbl(x)); hl(logbl(x)); }"),
                9 => Step($"if (fabsl(x) < 1e18L) {{ h({Pick(["lrintl", "llrintl", "lroundl", "llroundl", "(i64)"])}(x)); {(Chance(0.5) ? "hd((double)x);" : "hf((float)x);")} }}"),
                10 => Step($"h(fpclassify(x)); h(y == y ? signbit(y) != 0 : 9); h(isgreater(x, y) + 2 * isunordered(x, y) + 4 * (x == y));"),
                11 => Step($"if (isfinite(x)) {{ char b[80]; int n = snprintf(b, sizeof b, \"{Pick(["%.15Lg", "%Lg", "%.3Le", "%.18Le", "%+.10Lg"])}\", x); hb(b, n); hl(strtold(b, 0)); }}"),
                _ => Step($"{Pick(["x", "y"])} = ", X(), Pick([" + y;", " * x;", " - 1;", ";"])),
            }))]), "    hl(x); hl(y);\n  }\n");
    }

    // ---- GNU vectors ----

    private readonly HashSet<string> _vectorTypes = [];

    /// <summary>The type's name; declares it at file scope the first time, with a function that takes and returns it.</summary>
    private string VectorType(CTy t, int lanes)
    {
        string n = $"V{N(t)}{lanes}";
        if (!_vectorTypes.Add(n)) return n;
        _program.Add($"typedef {N(t)} {n} __attribute__((vector_size({lanes * CTypes.Bits(t) / 8})));\nstatic void h{n}({n} v) {{ for (int i = 0; i < {lanes}; i++) {Hash(t, "v[i]")} }}\n"
            + $"static NOINLINE {n} f{n}({n} a, int k, {n} b) {{ a[k & {lanes - 1}] = b[0]; return a {Pick(["+", "-", "*"])} b; }}\n");
        return n;
    }

    private Node Vectors(Scope s)
    {
        bool f = Chance(0.3);
        CTy t = f ? Pick([CTy.F32, CTy.F64]) : Pick([CTy.U8, CTy.U16, CTy.U32, CTy.U32, CTy.U64]);
        CTy g = f ? t == CTy.F32 ? CTy.I32 : CTy.I64 : (CTy)((int)t - 1);        // what comparisons give
        int bits = CTypes.Bits(t), lanes = Pick([64, 128, 128, 128, 256, 256]) / bits;
        if (lanes == 1) lanes = 2;
        string v = VectorType(t, lanes), sv = VectorType(g, lanes);
        string A() => Pick(["a", "b", "c", "a", "b"]);
        Node E() => Convert(t, Expr(s, t, 1));
        string Shuffle(string x, string y) => $"__builtin_shufflevector({x}, {y}, {string.Join(", ", Enumerable.Range(0, lanes).Select(_ => _r.Next(2 * lanes)))})";
        var init = new List<object> { $"  {{\n    {v} a = {{ " };
        for (int k = 0; k < Math.Min(lanes, 4); k++) { init.Add(E()); init.Add(", "); }
        init.AddRange([$"}}, b = a {(f ? "* 0.5" : "* 3")}{(t == CTy.F32 ? "f" : "")}, c = {{ 1, 2 }};\n    {sv} m = a < b; int k = {_r.Next(lanes)};\n"]);
        for (int n = _r.Next(4, 12); n > 0; n--)
            init.Add(_r.Next(f ? 9 : 13) switch
            {
                0 or 1 => Step($"{A()} = {A()} {Pick(["+", "-", "*"])} {A()};"),
                2 => Step($"m = {A()} {Pick(["<", ">", "<=", ">=", "==", "!="])} {A()};"),
                3 => Step($"{A()} = ({v})((m & ({sv}){A()}) | (~m & ({sv}){A()}));"),
                4 => Step($"{A()} = {Shuffle(A(), A())};"),
                5 => Step($"{A()}[k] = ", E(), $"; k = (k + {_r.Next(9)}) & {lanes - 1}; {Hash(t, "a[k]")}"),
                6 => Step($"{A()} = f{v}({A()}, k, {A()});"),
                7 => Step($"for (int i = 0; i < {_r.Next(2, 20)}; i++) {{ {A()} {Pick(["+=", "-="])} {A()}; {(Chance(0.3) ? "b[i & 1] = a[1];" : "")} }}"),
                8 => f ? Step($"{A()} = {A()} / (({v}){{}} + 3) - {Pick(["1", "2"])};") : Step($"{{ {VectorType(CTypes.Bits(t) < 64 ? t + 2 : CTy.U32, lanes)} w = __builtin_convertvector({A()}, {VectorType(CTypes.Bits(t) < 64 ? t + 2 : CTy.U32, lanes)}); w += 7; {A()} = __builtin_convertvector(w, {v}); }}"),
                9 => Step($"{A()} = {A()} {Pick(["&", "|", "^"])} {Pick([A(), "~" + A(), "-" + A()])};"),
                10 => Step($"{A()} = {A()} {Pick(["<<", ">>"])} {Pick([$"{_r.Next(bits)}", $"({A()} & {bits - 1})"])};"),
                11 => Step($"{A()} = {A()} {Pick(["/", "%"])} {Pick([$"({A()} | 1)", $"{_r.Next(1, 100)}"])};"),
                _ => Step($"m = ({sv}){A()} >> {_r.Next(bits)}; {A()} += ({v})(m {Pick(["<", ">", "=="])} ({sv}){A()});"),
            });
        init.Add($"    h{v}(a); h{v}(b); h{v}(c); h{sv}(m);\n  }}\n");
        return new Node(NodeKind.Statement, [.. init]);
    }

    // ---- _BitInt ----

    private Node BitInts(Scope s)
    {
        int[] bits = [.. Enumerable.Range(0, 3).Select(_ => Chance(0.3) ? Pick([1, 7, 8, 9, 31, 32, 33, 63, 64, 65, 127, 128]) : _r.Next(1, 129))];
        string U(int n) => $"unsigned _BitInt({n})";
        string T(int k) => k % 2 == 1 && bits[k] > 1 ? $"_BitInt({bits[k]})" : U(bits[k]);
        string[] v = ["x", "y", "z"];
        int a = _r.Next(1, 100), b = _r.Next(1, 100);
        // Clang promotes such bit-fields to int, against the standard: a cast says the type.
        string[] fields = [$"({U(a)})w.p", $"(_BitInt({b + 1}))w.q", "w.r"];
        string Any() => Pick([.. v, .. fields, $"{_r.Next(200)}uwb", "x", "y"]);
        // Everything in one unsigned type: no overflow.
        string Pair(string op) { string u = U(Pick(bits)); return $"({u}){Any()} {op} ({u}){Any()}"; }
        var l = new List<object> { "  {\n    " };
        for (int k = 0; k < 3; k++) l.AddRange([$"{T(k)} {v[k]} = ({T(k)})(", Int(s, IntTy(), 1), $"){(Chance(0.5) ? " + 0" : "")};\n    "]);
        l.Add($"struct {{ {U(a)} p : {_r.Next(1, a + 1)}; _BitInt({b + 1}) q : {_r.Next(1, b + 2)}; {T(1)} r; }} w = {{ {_r.Next(2)}, 0, 1 }};\n");
        for (int n = _r.Next(4, 12); n > 0; n--)
        {
            int k = _r.Next(4);
            string to = k == 3 ? Pick(["w.p", "w.q", "w.r"]) : v[k], c = k == 3 ? "" : $"({T(k)})";
            string u = U(Pick(bits));
            l.Add(_r.Next(10) switch
            {
                0 or 1 or 2 => Step($"{to} = {c}({Pair(Pick(["+", "-", "*", "&", "|", "^"]))});"),
                3 => Step($"{to} = {c}(({u}){Any()} {Pick(["/", "%"])} (({u}){Any()} | ({u})1));"),
                4 => Shift(),
                5 => Step($"h({Any()} {Pick(["<", ">", "==", "!=", "<=", ">="])} {Any()});"),
                6 => Step($"hq((u128){Any()});"),
                7 => Step($"{to} = {c}(", Int(s, IntTy(), 1), ");"),
                8 => Step($"for ({U(_r.Next(6, 129))} i = 0; i < {_r.Next(1, 30)}; i++) {{ {to} = {c}(({u}){to} {Pick(["+", "*", "^"])} ({u})(i + 1)); }}"),
                _ => Step($"hd((double){Any()}); {to} = {c}~{Any()};"),
            });

            Node Shift()
            {
                int m = Pick(bits);
                return Step($"{to} = {c}(({U(m)}){Any()} {Pick(["<<", ">>"])} ((u32){Any()} % {m}));");
            }
        }
        l.Add("    hq((u128)x); hq((u128)y); hq((u128)z); hq((u128)w.p); hq((u128)w.q); hq((u128)w.r);\n  }\n");
        return new Node(NodeKind.Statement, [.. l]);
    }
}
