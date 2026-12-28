namespace Ftlc.Fuzz;

// Loads and divisions that only a test before them makes safe, in functions that a compiler takes apart to inline what they return
// early: whatever moves such an operation above its test crashes.
public sealed partial class Generator
{
    private int _guards;

    /// <summary>Each with a test that allows it; all are u64 or converted to it.</summary>
    private static readonly (string Test, string Not, string Value)[] Guarded =
    [
        ("s->t", "!s->t", "s->t->v"), ("s->t != 0", "s->t == 0", "(u64)s->t->a[k & 3]"), ("s->t && s->t->t", "!s->t || !s->t->t", "s->t->t->v"),
        ("b", "!b", "a / b"), ("b != 0", "b == 0", "a % b"), ("(u32)k < 4", "(u32)k >= 4", "(u64)s->a[k]"), ("(u32)k < 4 && s->a[k]", "(u32)k >= 4 || !s->a[k]", "a / (u32)s->a[k]"),
        ("p", "!p", "(u64)*p"), ("p && *p", "!p || !*p", "a % (u32)*p"), ("s->t && s->t->v", "!s->t || !s->t->v", "b / s->t->v"), ("k > 0 && k <= 4", "k <= 0 || k > 4", "(u64)(s->a[k - 1] ^ s->a[4 - k])"),
    ];

    private void MakeGuards()
    {
        _program.Add("struct G { struct G *t; u64 v; i32 a[4]; };\nstatic struct G gg[4];\nstatic i32 gi[4] = { 3, 0, -5, 7 };\n"
            + "static NOINLINE void guards(int k) { for (int i = 0; i < 4; i++) gg[i] = (struct G){ (i ^ k) & 1 ? &gg[(i + k) & 3] : 0, (u64)(i * k) & 3, { i, k, 0, i - k } }; }\n"
            + "static NOINLINE u64 slow(u64 x, u64 y) { for (int i = 0; i < 3; i++) x = x * 31 + (y ^ x >> 7); return x; }\n");
        _guards = _r.Next(2, 6);
        for (int k = 0; k < _guards; k++)
        {
            string Rest() => Pick(["r += slow(a, r);", "r ^= slow(b, a) + slow(r, 5);", "for (int i = 0; i < 4; i++) r = r * 7 + (u64)s->a[i];", "if (a > b) r -= slow(b, r);", "r += s->v * 3 + (u64)k;", "for (u64 i = a & 7; i; i--) r += slow(i, r);"]);
            var l = new List<object> { $"static {(Chance(0.15) ? "NOINLINE " : Chance(0.3) ? "inline " : "")}{Pick(["u64", "u64", "u32", "_Bool", "i32"])} gd{k}(struct G *s, u64 a, u64 b, i32 k, i32 *p) {{\n" };
            if (Chance(0.3)) l.Add(Step(Pick(["a += 3;", "k--;", "b &= 1;", "if (k == 9) return 1;", "k ^= (i32)(s->v & 1);"])));
            var (test, not, value) = Pick(Guarded);
            string other = Pick(["a", "b * 3", "0", "s->v", "slow(a, b)"]);
            switch (_r.Next(5))
            {
                case 0 or 1: l.Add($"  if ({test}) return {value};\n  u64 r = {other};\n"); break;
                case 2: l.Add($"  if ({not}) return {other};\n  u64 r = {value};\n"); break;
                case 3: l.Add($"  if ({Pick(["a > b", "k & 1", "s->v"])}) return {other};\n  if ({test}) return {value} + 1;\n  u64 r = b;\n"); break;
                default: l.Add($"  u64 r = {test} ? {value} : {other};\n  if (r & 1) return r;\n"); break;
            }
            // (Small enough to be inlined whole, or too large.)
            for (int n = Chance(0.4) ? _r.Next(4) : _r.Next(7, 16); n > 0; n--) l.Add(Step(Rest()));
            l.Add("  return r;\n}\n");
            _program.Add(new Node(NodeKind.Statement, [.. l]));
        }
    }

    private Node Guards(Scope s)
    {
        if (_guards == 0) MakeGuards();
        string Args() => $"{Pick(["g", "g", "gg", "gg + (i & 3)", "&gg[2]"])}, {Pick(["x", "y", "7", "(u64)i", "x + 1"])}, {Pick(["y", "(u64)i & 1", "0", "x & 3", "y - y"])}, {Pick(["i", "i - 1", "k", "k + i", "5"])}, {Pick(["p", "0", "i & 1 ? p : 0", "gi + (i & 3)"])}";
        string Call() => $"gd{_r.Next(_guards)}({Args()})";
        return Block($"    u64 x = 1, y = 2; guards({_r.Next(9)}); struct G *g = gg + {_r.Next(4)}; i32 *p = {Pick(["0", "gi", "gi + 1"])}; int i = {_r.Next(4)}, k = {_r.Next(-3, 9)};\n", Chance(0.5) ? _r.Next(1, 5) : _r.Next(5, 11), () => _r.Next(9) switch
        {
            0 or 1 => Step($"h((u64){Call()});"),
            2 => Step($"if ({Call()}) {Pick(["h(3);", "i ^= 1;", "k++;", "p = gi + 2;", "g = gg + 1;"])}"),
            3 => Step($"if ({Call()} && {Call()}) h(5); else i = (i + 1) & 3;"),
            4 => Step($"for (i = 0; i < {_r.Next(1, 9)}; i++) {{ {Pick([$"if ({Call()}) h((u64)i);", $"x += {Call()};", $"h((u64){Call()}); y ^= (u64)i;", $"if (!{Call()}) continue; g = gg + (i & 3);"])} }}"),
            5 => Step($"g = g->t ? g->t : gg + {_r.Next(4)};"),
            6 => Step($"p = {Pick(["0", "gi + (k & 3)", "p ? 0 : gi"])};"),
            7 => Step($"x = {Call()} ? {Call()} : y;"),
            _ => Step("y = ", Convert(CTy.U64, Int(s, CTy.U64, 1)), Chance(0.5) ? " & 3;" : ";"),
        }, "    h(x); h(y); h((u64)(g - gg)); h((u64)k);\n");
    }
}
