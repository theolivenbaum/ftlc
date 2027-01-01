namespace Ftlc.Fuzz;

/// <summary>Numbers of two words, with the carry written out or not, and interpreters that jump to labels.</summary>
public sealed partial class Generator
{
    private Node Wide(Scope s)
    {
        string W() => Pick(["p", "q", "r"]);
        string U() => Pick(["a", "b", "c", "(u64)p", "(u64)(q >> 64)", "v[i & 3]", "19ul", "1ul", "~0ul", "0ul", "(a << 3)", "(b >> 13)"]);
        return Block([$"    u128 p = {_r.Next(1, 99)}, q = ~(u128)0 - 5, r = (u128)1 << 64; int i = {_r.Next(4)}; u64 c = 0, v[4] = {{ 1, ~0ul, 1ul << 63, 77 }}, a = ",
            Convert(CTy.U64, Int(s, CTy.U64, 1)), ", b = ", Convert(CTy.U64, Int(s, CTy.U64, 1)), ";\n"], _r.Next(3, 14), () => _r.Next(14) switch
        {
            0 or 1 => Step($"{W()} += (u128){U()} * {U()};"),
            2 => Step($"{W()} = (u128){U()} * {U()} + (u128){U()} * {U()} + {U()};"),
            3 => Step($"{W()} {Pick(["+=", "-=", "*=", "^="])} {W()};"),
            4 => Step($"{W()} {Pick(["+=", "-="])} {U()};"),
            5 => Step($"{{ u64 t = {U()}, u = {U()}, l = t + u; {Pick(["a", "b", "c"])} = {U()} + (l < {Pick(["t", "u"])}); v[i & 3] {Pick(["=", "^=", "+="])} l; }}"),
            6 => Step($"{{ u64 t = {U()}, u = {U()}; c = {U()} {Pick(["-", "+"])} {U()} {Pick(["-", "+"])} (t < u); v[{_r.Next(4)}] = t - u; }}"),
            7 => Step($"{{ u64 k = {_r.Next(2)}; for (int j = 0; j < 4; j++) {{ u64 t = v[j] + k; k = t < k; t += {U()}; k += t < {Pick(["v[j]", "k", U()])}; v[j] = t; }} c += k; }}"),
            8 => Step($"{{ i128 k = 0; for (int j = 0; j < 4; j++) {{ k += (i128)v[j] - {U()}; v[j] = (u64)k; k >>= 64; }} c ^= (u64)k; }}"),
            9 => Step($"{{ u128 t = (u128){U()} * {U()}; a = (u64)(t >> 64) {Pick(["^", "+", "-"])} (u64)t; }}"),
            10 => Step($"{W()} = {W()} {Pick(["<<", ">>"])} {Pick(["1", "51", "63", "64", "65", "(a & 127)"])};"),
            11 => Step($"if ({W()} {Pick(["<", ">=", "==", ">"])} {W()}) b += 3; else q--;"),
            12 => Step($"i = (i + {_r.Next(1, 4)}) & 3; c = -c;"),
            _ => Step($"{W()} = ({W()} {Pick(["<", ">"])} {W()}) ? {W()} + 1 : {W()} - {U()};"),
        }, "    hq(p); hq(q); hq(r); h(a); h(b); h(c); for (int j = 0; j < 4; j++) h(v[j]);\n");
    }

    private Node Interpreter(Scope s)
    {
        int n = _r.Next(3, 8), id = _wides++;
        string U() => Pick(["a", "b", "c", "(u64)d", "l", "(u64)n", "5ul", "x[a & 3]"]);
        string Jump() => Pick([$"goto *to[pc[n++ % {n + 5}]];", $"goto *to[pc[n++ % {n + 5}]];", "NEXT;"]);
        var l = new List<object> { $"  {{ static const unsigned char pc[] = {{ {string.Join(", ", Enumerable.Range(0, n + 5).Select(_ => _r.Next(n)))} }};\n    static void *const to[] = {{ {string.Join(", ", Enumerable.Range(0, n).Select(k => $"&&I{id}_{k}"))} }};\n" };
        l.Add($"#undef NEXT\n#define NEXT do {{ if (n > {_r.Next(5, 90)}) goto I{id}_end; goto *to[pc[n++ % {n + 5}]]; }} while (0)\n");
        l.Add("    u32 n = 0; u64 b = 7, c = 1, l = 0, x[4] = { 1, 2, 3, 4 }; double d = 1; u64 a = ");
        l.Add(Convert(CTy.U64, Int(s, CTy.U64, 1)));
        l.Add(";\n");
        l.Add(Chance(0.3) ? $"    if (a & 1) goto I{id}_{_r.Next(n)};\n    NEXT;\n" : "    NEXT;\n");
        for (int k = 0; k < n; k++)
        {
            l.Add($"    I{id}_{k}:\n    if (++n > 100) goto I{id}_end;\n");
            for (int m = _r.Next(1, 5); m > 0; m--)
                l.Add(Step(_r.Next(8) switch
                {
                    0 => $"a += {U()} * 3;", 1 => $"b = b * 31 ^ {U()};", 2 => $"l = {Pick(["a", "b", "c"])};", 3 => "d = d * 0.5 + (double)(a & 255);",
                    4 => $"x[b & 3] = {U()};", 5 => $"if ({U()} & 1) goto I{id}_{_r.Next(n)};", 6 => $"for (u64 j = a & 3; j; j--) c += {U()};", _ => $"{{ u64 t = a; a = {Pick(["b", "c", "l"])}; b = t; }}",
                }));
            if (Chance(0.75)) l.Add($"    {(Chance(0.5) ? "NEXT;" : Chance(0.5) ? $"goto I{id}_{_r.Next(n)};" : "if (n < 60) " + Jump() + " NEXT;")}\n");
        }
        l.Add($"    I{id}_end: h(a); h(b); h(c); h(l); h(n); hd(d); for (int j = 0; j < 4; j++) h(x[j]); }}\n");
        return new Node(NodeKind.Statement, [.. l]);
    }

    private int _wides;
}
