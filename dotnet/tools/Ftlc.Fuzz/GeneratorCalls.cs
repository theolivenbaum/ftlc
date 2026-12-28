namespace Ftlc.Fuzz;

// Recursion (sums and products of calls, arguments that change places, functions that call each other, trees), calls through
// pointers, small structs by value, parameters that always get the same constant.
public sealed partial class Generator
{
    private int _calls, _structCalls;
    private string _ret = "", _u = "";
    private (string Decl, string[] Fields) _sa, _sb;

    /// <summary>Of one or two scalars, or of a little more than what goes in registers.</summary>
    private static readonly (string Decl, string[] Fields)[] Shapes =
    [
        ("i32 a;", ["a"]), ("i64 a; i16 b;", ["a", "b"]), ("u8 a, b;", ["a", "b"]), ("i32 a[2];", ["a[0]", "a[1]"]), ("struct { i16 a; } s; i64 b;", ["s.a", "b"]), ("i32 a; float b;", ["a", "b"]),
        ("double a; u8 b;", ["a", "b"]), ("float a, b;", ["a", "b"]), ("i32 a[3];", ["a[0]", "a[1]", "a[2]"]), ("i64 a, b, c;", ["a", "b", "c"]), ("i16 a : 5; u16 b : 9;", ["a", "b"]), ("u8 a; u64 b;", ["a", "b"]),
        ("_Bool a; i32 b;", ["a", "b"]), ("double a;", ["a"]), ("i16 a, b, c;", ["a", "b", "c"]), ("union { i32 a; u8 c[4]; } u; i16 b;", ["u.a", "b"]),
    ];

    /// <summary>A value of the unsigned type that all of this is computed in.</summary>
    private string Small() => "(" + Pick(["x", "y", "x ^ y", "y + 1", "x * 5 + y", "x - y", "y >> 3", $"({_u})n * 3", $"({_u})n", "7", "(x & 15) * y", "x << 1", $"({_u})te[n & 15].v", "~x"]) + ")";

    private void MakeCalls()
    {
        (_ret, _u) = Pick([("u32", "u32"), ("u64", "u64"), ("i32", "u32"), ("u8", "u32"), ("u16", "u32"), ("i64", "u64"), ("_Bool", "u32")]);
        _calls = _r.Next(3, 7);
        _structCalls = _r.Next(2, 5);
        (_sa, _sb) = (Pick(Shapes), Pick(Shapes));
        string Sig(int k) => $"{_ret} cf{k}(i32 n, {_u} x, {_u} y)";
        string SSig(int k) => $"struct CA cs{k}(struct CA a, i32 n, struct CB b)";
        string Kind() => Chance(0.2) ? "static NOINLINE " : Chance(0.2) ? "static inline " : "static ";
        _program.Add($"struct TE {{ struct TE *l, *r; i32 v; }};\nstatic struct TE te[16];\nstruct CA {{ {_sa.Decl} }};\nstruct CB {{ {_sb.Decl} }};\n"
            + "static NOINLINE void tree(int k) { for (int i = 0; i < 16; i++) te[i] = (struct TE){ 2 * i + 1 < 16 && (i + k) % 5 ? &te[2 * i + 1] : 0, 2 * i + 2 < 16 && (i * k) % 4 != 1 ? &te[2 * i + 2] : 0, i * k - 9 }; }\n");
        var l = new List<string>();
        for (int k = 0; k < _calls; k++) l.Add($"static {Sig(k)};\n");
        for (int k = 0; k < _structCalls; k++) l.Add($"static {SSig(k)};\n");
        l.Add($"typedef {_ret} (*CF)(i32, {_u}, {_u});\nstatic {(Chance(0.5) ? "const " : "")}CF ct[4] = {{ {string.Join(", ", Enumerable.Range(0, 4).Select(_ => $"cf{_r.Next(_calls)}"))} }};\n");
        l.Add($"static struct CA (*{(Chance(0.5) ? "const " : "")}cst[2])(struct CA, i32, struct CB) = {{ cs{_r.Next(_structCalls)}, cs{_r.Next(_structCalls)} }};\n");
        _program.Add(new Node(NodeKind.Fixed, [.. l]));

        for (int k = 0; k < _calls; k++)
        {
            // Nothing here writes memory that others read: the order of the calls in a sum is free.
            string R(string less) => $"({_u}){(Chance(0.7) ? $"cf{k}" : $"cf{_r.Next(_calls)}")}(n - {less}, {(Chance(0.3) ? "y, x" : $"{Small()}, {Small()}")})";
            string op = Pick(["+", "+", "+", "*", "^", "-", "|", "&"]);
            var b = new List<object> { $"{Kind()}{Sig(k)} {{\n  if (n <= {_r.Next(2)}) return {Small()};\n" };
            for (int n = _r.Next(3); n > 0; n--) b.Add(Step(Pick([$"if ({Small()} & 1) return {Small()};", $"x = {Small()};", $"y ^= {Small()};", $"if (n & 1) return {R("1")};", $"if (n & 2) return {Small()} {op} {R("1")};", "n -= (i32)(x & 1);"])));
            b.Add(Pick([
                $"  return {Small()} {op} {R("1")};\n", $"  return {R("1")} {op} {R("2")};\n", $"  return ({Small()}) {op} {R("1")} {op} {R("2")};\n", $"  return {R("1")};\n", $"  return x & 1 ? {R("1")} : {R("2")} {op} ({Small()});\n",
                $"  {_u} s = 0;\n  for (int i = 0; i < 3; i++) s = s * 3 + {R("3")} + ({_u})i;\n  return s;\n", $"  {_u} t = {R("1")};\n  return t {op} (n > 5 ? {Small()} : t >> 1);\n", $"  switch (n & 3) {{ case 0: return {R("1")}; case 1: return 1 {op} {R("1")}; case 2: x += 3; }}\n  return {R("2")} {op} x;\n"]));
            b.Add("}\n");
            _program.Add(new Node(NodeKind.Statement, [.. b]));
        }
        _program.Add($"{Kind()}{_u} ctree(const struct TE *t, {_u} k) {{ {Pick([$"return t ? (({_u})t->v ^ k) + ctree(t->l, k) + ctree(t->r, k) : {_r.Next(3)};", $"if (!t) return k; if (t->v & 1) return ctree(t->r, k + 1); return ({_u})t->v + ctree(t->l, k * 3);", "if (!t) return 1; return (k | 1) * ctree(t->l, k + 2) * ctree(t->r, k);", $"{_u} m = 0; while (t) {{ m += ({_u})t->v * k; if (t->l) m ^= ctree(t->l, k + m); t = t->r; }} return m;"])} }}\n");
        _program.Add($"{Kind()}void cvisit(const struct TE *t, {_u} *o, i32 d) {{ if (!t) return; {Pick([$"*o = *o * 7 + ({_u})t->v; cvisit(t->l, o, d + 1); cvisit(t->r, o, d + 1);", $"cvisit(t->l, o, d + 1); o[d & 1] += ({_u})(t->v * d); cvisit(t->r, o, d + 1);", $"{_u} s = *o; cvisit(t->r, &s, d + 1); *o = s ^ ({_u})d; cvisit(t->l, o, d);"])} }}\n");
        _program.Add($"{Kind()}{_u} capply(CF f, i32 n, {_u} x, i32 fixed) {{ {_u} s = x; for (i32 i = 0; i < n; i++) s = s * {_r.Next(2, 9)} + ({_u})f(i & fixed, s, x); return s; }}\n");

        for (int k = 0; k < _structCalls; k++)
        {
            string A() => $"a.{Pick(_sa.Fields)}";
            string Read() => $"({_u})(i64){(Chance(0.6) ? A() : $"b.{Pick(_sb.Fields)}")}";
            string S(string less) => $"{Pick([$"cs{k}", $"cs{_r.Next(_structCalls)}", "cst[n & 1]"])}({Pick(["a", "a", "c"])}, n - {less}, {Pick(["b", "b", "d"])})";
            var b = new List<object> { $"{Kind()}{SSig(k)} {{\n  struct CA c = a; struct CB d = b;\n  if (n <= 0) return a;\n" };
            for (int n = _r.Next(2, 7); n > 0; n--)
                b.Add(Step(Pick([$"{A()} = ({Read()} + ({_u})n) & 63;", $"{A()} = ({Read()} ^ {Read()}) & 127;", $"b.{Pick(_sb.Fields)} = {Read()} & 31;", "if (n & 1) c = a; else a = c;", "d = b;", $"if (({Read()}) > 20) {{ {A()} = 1; n--; }}", $"c.{Pick(_sa.Fields)} = {Read()} * 3 & 63;"])));
            b.Add(Chance(0.3) ? $"  a = {S("1")};\n  {A()} = ({Read()} + 1) & 63;\n  return a;\n" : Chance(0.5) ? $"  return {S("1")};\n" : $"  return n & 1 ? {S("1")} : {S("2")};\n");
            b.Add("}\n");
            _program.Add(new Node(NodeKind.Statement, [.. b]));
        }
    }

    private Node Recursion(Scope s)
    {
        if (_calls == 0) MakeCalls();
        string V() => Pick(["x", "y", "x + 1", "y ^ x", "3", $"({_u})n", "0"]);
        string N() => Pick(["n", "n + 1", $"{_r.Next(11)}", "(i32)(x & 7)", "n - 5"]);
        string F() => Chance(0.6) ? $"cf{_r.Next(_calls)}" : $"ct[{Pick(["n & 3", "x & 3", $"{_r.Next(4)}"])}]";
        return Block($"    tree({_r.Next(9)}); {_u} x = {_r.Next(99)}, y = {_r.Next(3)}; i32 n = {_r.Next(9)}; {_u} o[2] = {{ 1, 2 }}; CF f = cf{_r.Next(_calls)};\n    struct CA a = {{ 0 }}, c = {{ 0 }}; struct CB b = {{ 0 }}; a.{Pick(_sa.Fields)} = 5; b.{Pick(_sb.Fields)} = 9;\n", _r.Next(3, 10), () => _r.Next(12) switch
        {
            0 or 1 => Step($"x = ({_u}){F()}({N()}, {V()}, {V()});"),
            2 => Step($"h((u64){F()}({N()}, {V()}, {V()}));"),
            3 => Step($"x ^= ctree(&te[{_r.Next(4)}], {V()});"),
            4 => Step($"cvisit(te, o, {_r.Next(2)}); y += o[0] ^ o[1];"),
            5 => Step($"y = capply({Pick(["f", $"cf{_r.Next(_calls)}", "ct[n & 3]"])}, {_r.Next(1, 7)}, {V()}, {(Chance(0.7) ? "7" : "3")});"),
            6 or 7 => Step($"{Pick(["a", "c"])} = {Pick([$"cs{_r.Next(_structCalls)}", "cst[n & 1]"])}({Pick(["a", "c"])}, {_r.Next(12)}, b);"),
            8 => Step($"b.{Pick(_sb.Fields)} = ({_u})(i64)a.{Pick(_sa.Fields)} & 31;"),
            9 => Step($"if (x > y) f = {Pick([$"cf{_r.Next(_calls)}", "ct[y & 3]"])};"),
            10 => Step($"n = (n + {_r.Next(1, 4)}) & 7;"),
            _ => Step($"x = ({_u})f(n, x, y) + ({_u})cf{_r.Next(_calls)}(3, {V()}, 1);"),
        }, $"    h(x); h(y); h((u64)n); h(o[0]); h(o[1]); {string.Join(" ", _sa.Fields.Select(f => $"h((u64)(i64)a.{f}); h((u64)(i64)c.{f});"))}\n");
    }
}
