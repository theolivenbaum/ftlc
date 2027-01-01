namespace Ftlc.Fuzz;

// Calls in tail position whose callee sees the caller's locals or not, more values alive than there are registers, bytes and
// shorts compared where they are, counters that go on alike, loads through one of two addresses, thread-local arrays.
public sealed partial class Generator
{
    private int _tails, _pressed;
    private readonly List<string> _tailTypes = [];

    private static readonly string[] Narrow = ["i8", "u8", "i16", "u16", "_Bool", "i32", "u32", "i64", "u64"];

    private void MakePressure()
    {
        _program.Add("static u64 tg[2] = { 5, 6 }, *tv = tg;\nstatic _Thread_local u32 tt[16];\nstruct BB { u8 a; i8 b; u16 c; i16 d; _Bool e; u8 z[5]; };\nstatic struct BB bb[8];\n"
            + "static NOINLINE void bytes(int k) { for (int i = 0; i < 8; i++) bb[i] = (struct BB){ (u8)(i * k * 37), (i8)(i * 91 - k), (u16)(i * 9001 + k), (i16)(k * 7001 - i * 5003), (i ^ k) & 1, { (u8)i, (u8)k, 255, 128, (u8)(i - k) } }; for (int i = 0; i < 16; i++) tt[i] = (u32)(i * k); tv = tg; }\n"
            + "static NOINLINE u64 mixed(u64 x, u64 y) { return (x ^ y >> 9) * 0x9E3779B97F4A7C15ul + 1; }\nstatic i64 whole(double x) { return x > -1e15 && x < 1e15 ? (i64)x : 7; }\nstatic const u64 *larger(const u64 *a, const u64 *b) { return *a < *b ? b : a; }\n");

        // Each calls only those after it. tv is taken at the start of each: what it points to lives as long as the call.
        _tails = _r.Next(3, 7);
        var made = new List<Node>();
        for (int k = _tails - 1; k >= 0; k--)
        {
            string ret = Chance(0.15) ? "double" : Pick(Narrow), a = Pick(Narrow), b = Pick(Narrow);
            string E() => Pick(["a", "b", "c", "(i64)q[0]", "(i64)((u64)a + 1)", "(i64)((u64)b - (u64)c)", "c ^ a", "(i64)p[1]", "a < b", "~b", "c >> 3", "(i64)w", "(i64)((u64)a * 3)", "(i64)d"]);
            string Go()
            {
                if (k == _tails - 1 || Chance(0.1)) return $"return ({ret}){(ret == "double" ? "(i64)" : "")}((u64)({E()}) + ({E()} & 255));";
                int j = _r.Next(k + 1, _tails);
                bool wide = ret != "double" && _tailTypes[j - k - 1] == "double";       // (Out of range, such a conversion is undefined.)
                string p = Pick(["p", "p", "v", "tg", "&w", "v"]);
                if (p == "&w") p = "v";
                return $"{(Chance(0.3) ? "v[0] = w; tv = v; " : "")}return {(wide ? $"({ret})whole(" : "")}{(Chance(0.2) ? $"tp{j}" : $"tl{j}")}({E()}, {E()}, {E()}, {p}, {Pick(["d", "d * 0.5", "1.5", "(double)(c & 1023)"])}{(Chance(0.5) ? $", {E()}, {E()}, {E()}" : ", 1, c, 3")}){(wide ? ")" : "")};";
            }
            var l = new List<object> { $"{(Chance(0.7) ? "static NOINLINE " : "static ")}{ret} tl{k}({a} a, {b} b, i64 c, u64 *p, double d, u8 x6, i64 x7, i16 x8) {{\n  u64 *q = tv, w = q[1] + x6 + (u64)x8; tv = tg;\n  u64 v[2] = {{ w ^ p[0], (u64)c }};\n  d = d > 1e6 || d < -1e6 ? 2.5 : d;\n" };
            for (int n = _r.Next(4); n > 0; n--)
                l.Add(Step(Pick([$"if ({E()} & 1) {{ {Go()} }}", $"if ({E()} > {E()}) {{ {Go()} }}", $"c = (i64)mixed((u64)c, w);", $"a = ({a})({E()});", $"b = ({b})({E()}); w += (u64)x7;", "h((u64)c);", $"switch (c & 3) {{ case 0: {{ {Go()} }} case 2: {{ {Go()} }} }}"])));
            l.Add($"  {Go()}\n}}\n");
            made.Add(new Node(NodeKind.Statement, [.. l]));
            made.Add(new Node(NodeKind.Fixed, $"static {ret} (*{(Chance(0.5) ? "volatile " : "")}tp{k})({a}, {b}, i64, u64 *, double, u8, i64, i16) = tl{k};\n"));
            _tailTypes.Insert(0, ret);
        }
        _program.AddRange(made);

        _pressed = _r.Next(1, 4);
        for (int k = 0; k < _pressed; k++)
        {
            int n = _r.Next(12, 28);
            string[] ty = [.. Enumerable.Range(0, n).Select(_ => Pick(["u64", "u64", "u32", "u32", "u16", "u8", "double"]))];
            int[] whole = [.. Enumerable.Range(0, n).Where(i => ty[i] != "double")], real = [.. Enumerable.Range(0, n).Where(i => ty[i] == "double")];
            if (whole.Length == 0) { ty[0] = "u64"; whole = [0]; }
            string W() => $"v{Pick(whole)}";
            string R() => real.Length > 0 ? $"v{Pick(real)}" : "1.5";
            string Do() => _r.Next(12) switch
            {
                0 or 1 or 2 => $"{W()} {Pick(["+=", "^=", "-="])} {W()} * {_r.Next(2, 9)}u;", 3 => $"{W()} = {W()} + {W()} + (u32)i;", 4 => $"if ({W()} & {_r.Next(1, 9)}) {W()} = {W()} >> 1;", 5 => $"{W()} = mixed({W()}, {W()});",
                6 when real.Length > 0 => $"{R()} = {R()} * 0.5 + {R()} * 0.25 + 1;", 7 when real.Length > 0 => $"if ({R()} > {R()}) {W()}++;", 8 => $"if ({W()} == {W()}) {{ {W()} += 3; {W()} ^= mixed(i, {W()}); }}", 9 => $"{W()} ^= tt[{W()} & 15];",
                10 => $"tt[{W()} & 15] += {W()};", _ => $"{W()} |= {W()} < {W()};",
            };
            var l = new List<object> { $"static NOINLINE u64 pr{k}(u32 n, u64 s) {{\n  {string.Join(" ", ty.Select((t, i) => t == "double" ? $"double v{i} = (double)(s >> {i} & 15);" : $"{t} v{i} = ({t})(s * {2 * i + 1} >> {i % 7});"))}\n  for (u32 i = 0; i < n; i++) {{\n" };
            for (int m = _r.Next(5, 20); m > 0; m--) l.Add(Step(Chance(0.12) ? $"for (u32 j = i & 3; j < 5; j++) {{ {Do()} {Do().Replace("(u32)i", "j")} }}" : Do()));
            l.Add($"  }}\n  return {string.Join(" + ", ty.Select((t, i) => t == "double" ? $"(u64)(i64)v{i}" : $"(u64)v{i} * {i + 1}"))};\n}}\n");
            _program.Add(new Node(NodeKind.Statement, [.. l]));
        }
    }

    private Node Pressure(Scope s)
    {
        if (_tails == 0) MakePressure();
        string F() => Pick(["a", "b", "c", "d", "e", "z[2]", "z[3]", "z[i & 3]"]);
        string A() => $"bb[{Pick(["i", "i ^ 1", "7 - i", "k & 7"])}].{F()}";
        string V() => Pick(["x", "y", "(i64)x", "k", "-1", "300", "x + y"]);
        return Block($"    bytes({_r.Next(1, 9)}); u64 x = {_r.Next(999)}, y = 1; int k = {_r.Next(8)}, flags = 0; u32 g[24]; for (int i = 0; i < 24; i++) g[i] = (u32)i * 77u;\n", _r.Next(3, 9), () =>
        {
            int t = _r.Next(_tails), n = _r.Next(1, 9);
            return _r.Next(11) switch
            {
                0 or 1 or 2 => Step($"{(_tailTypes[t] == "double" ? "hd(" : "h((u64)")}{(Chance(0.3) ? "tp" : "tl")}{t}({V()}, {V()}, {V()}, tg, 2.5, 1, {V()}, 3));"),
                3 or 4 => Step($"x ^= pr{_r.Next(_pressed)}({_r.Next(1, 30)}, {Pick(["x", "y", "x + y"])});"),
                5 => Step($"for (int i = 0; i < 8; i++) {{ if ({A()} {Pick(["==", "!=", "<", ">=", ">"])} {(Chance(0.5) ? A() : Pick(["0", "128", "-3", "255", "k", "40000"]))}) {Pick(["x += (u64)i;", "flags |= 1 << i;", "k++;", $"bb[i].{F()} = (u8)(x >> i);"])} }}"),
                6 => Step($"for (int i = 0; i < 8; i++) {{ flags |= {A()} {Pick(["<", "!=", ">"])} {A()}; if ({A()} & {1 << _r.Next(8)}) y += {A()}; }}"),
                7 => Step($"{{ u32 *p = g, j = {_r.Next(4)}; int m = {_r.Next(5)}; for (int i = 0; i < {n}; i++, j{Pick(["++", " += 2"])}, m++, p++) {{ {Pick(["x += p[1] * j + g[m];", "g[j] ^= *p + (u32)m;", "*p += (u32)i; y ^= g[m + 1];", "if (g[j] > g[m]) x += j - (u32)m; else p[2] = j;"])} }} }}"),
                8 => Step($"for (int i = 0; i < {n}; i++) {{ x = {Pick(["*larger(&x, &y)", "*(x > y ? &x : &y)", "*larger(&x, &(u64){ y + (u64)i })"])} + 1; y ^= *(i & 1 ? &x : &y) >> 2; }}"),
                9 => Step($"for (int i = 0; i < 16; i++) {{ tt[i] = tt[(i + k) & 15] {Pick(["+", "^"])} (u32)i; }} h(tt[k & 15]);"),
                _ => Step($"k = (k + {n}) & 7; y = mixed(y, x) & 0xffff;"),
            };
        }, "    h(x); h(y); h((u64)k); h((u64)flags); hb(g, sizeof g); for (int i = 0; i < 8; i++) { h(bb[i].a); h((u64)bb[i].b); h(bb[i].c); h((u64)bb[i].d); h(bb[i].e); hb(bb[i].z, 5); }\n");
    }
}
