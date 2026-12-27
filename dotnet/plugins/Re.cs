using System.Runtime.InteropServices;
using System.Text;
using Ftlc.Plugins;

namespace Ftlc.Data;

/// <summary><c>re`pattern`</c>: a matcher for a regular expression, made of automata while compiling (plugins/regex/re.cpp).</summary>
public sealed partial class Re : Plugin
{
    public override string Name => "re";
    public override IReadOnlyList<string> Literals => ["re"];
    public override string Support => Text;
    // The original's template needs these too; it takes them from what the program includes.
    public override IReadOnlyList<string> SupportHeaders => ["cstddef", "string_view"];

    private const int MaxCount = 1000, MaxInsts = 20000, MaxStates = 3000, MaxCodedStates = 256;

    /// <summary>A set of bytes.</summary>
    private record struct Bits(UInt128 Low, UInt128 High)
    {
        public void Set(int c) { if (c < 128) Low |= UInt128.One << c; else High |= UInt128.One << (c - 128); }
        public readonly bool Has(int c) => ((c < 128 ? Low >> c : High >> (c - 128)) & 1) != 0;
        public void Add(Bits o) { Low |= o.Low; High |= o.High; }
        public void Invert() { Low = ~Low; High = ~High; }
        public void Range(int lo, int hi) { for (int c = lo; c <= hi; c++) Set(c); }
        public readonly bool Meets(Bits o) => ((Low & o.Low) | (High & o.High)) != 0;
    }

    private enum Kind : byte { Empty, Class, Cat, Alt, Repeat, Group, Bol, Eol }

    private sealed class Part(Kind kind, params List<int> kids)
    {
        public Kind Kind => kind;
        public List<int> Kids => kids;
        public Bits Class;
        public int Min, Max, Group = -1;
        public bool Greedy = true;
    }

    private sealed class Reader(byte[] s)
    {
        public int I, Groups;
        public bool IgnoreCase;
        public readonly List<Part> Parts = [];
        private int _depth;

        private int Add(Part n) { Parts.Add(n); return Parts.Count - 1; }
        private static PluginError Fail(int at, string text, int length = 1) => new(at, text, length);

        private Bits Fold(Bits b)
        {
            if (!IgnoreCase) return b;
            for (int c = 'a'; c <= 'z'; c++) if (b.Has(c) || b.Has(c - 32)) { b.Set(c); b.Set(c - 32); }
            return b;
        }

        private int ByteClass(Bits b) => Add(new Part(Kind.Class) { Class = Fold(b) });

        private static Bits Named(int c)
        {
            var b = new Bits();
            int lower = c | 0x20;
            if (lower == 'd') b.Range('0', '9');
            if (lower == 'w') { b.Range('0', '9'); b.Range('a', 'z'); b.Range('A', 'Z'); b.Set('_'); }
            if (lower == 's') { b.Range('\t', '\r'); b.Set(' '); }
            if (c != lower) b.Invert();
            return b;
        }

        private static int Hex(byte c) => char.IsAsciiHexDigit((char)c) ? Convert.ToInt32(((char)c).ToString(), 16) : -1;

        /// <summary>After a backslash: the byte, or -1 and a class.</summary>
        private int Escape(ref Bits cls, bool inClass)
        {
            int at = I - 1;
            if (I >= s.Length) throw Fail(at, "\\ at end of pattern");
            byte c = s[I++];
            switch (c)
            {
                case (byte)'d' or (byte)'D' or (byte)'w' or (byte)'W' or (byte)'s' or (byte)'S': cls = Named(c); return -1;
                case (byte)'n': return '\n';
                case (byte)'r': return '\r';
                case (byte)'t': return '\t';
                case (byte)'f': return '\f';
                case (byte)'v': return '\v';
                case (byte)'0': return 0;
                case (byte)'x':
                {
                    int h = I + 1 < s.Length ? Hex(s[I]) : -1, l = h >= 0 ? Hex(s[I + 1]) : -1;
                    if (l < 0) throw Fail(at, "\\x needs two hex digits", 2);
                    I += 2;
                    return h * 16 + l;
                }
                case (byte)'b' when inClass: return '\b';
                case (byte)'b' or (byte)'B': throw Fail(at, $"word boundaries (\\{(char)c}) are not supported", 2);
            }
            if (c is >= (byte)'1' and <= (byte)'9') throw Fail(at, "backreferences are not supported (a DFA cannot express them)", 2);
            if (char.IsAsciiLetter((char)c)) throw Fail(at, $"unknown escape \\{(char)c}", 2);
            return c;
        }

        private int Item(ref Bits set)
        {
            byte c = s[I++];
            if (c == '\\') return Escape(ref set, true);
            if (c >= 0x80) throw Fail(I - 1, "non-ASCII character in a class (classes match single bytes)");
            return c;
        }

        private int Class()
        {
            int open = I++;
            var b = new Bits();
            bool not = I < s.Length && s[I] == '^';
            if (not) I++;
            while (true)
            {
                if (I >= s.Length) throw Fail(open, "unterminated character class");
                if (s[I] == ']') break;
                int at = I;
                var set = new Bits();
                int lo = Item(ref set);
                if (lo >= 0 && I + 1 < s.Length && s[I] == '-' && s[I + 1] != ']')
                {
                    I++;
                    var other = new Bits();
                    int hi = Item(ref other);
                    if (hi < 0) { b.Set(lo); b.Set('-'); b.Add(other); continue; }
                    if (hi < lo) throw Fail(at, "invalid range " + Encoding.UTF8.GetString(s, at, I - at), I - at);
                    b.Range(lo, hi);
                }
                else if (lo >= 0) b.Set(lo);
                else b.Add(set);
            }
            I++;
            b = Fold(b);
            if (not) b.Invert();
            return Add(new Part(Kind.Class) { Class = b });
        }

        /// <summary>{n}, {n,} or {n,m}; false and nothing read if it is something else.</summary>
        private bool Counted(out int lo, out int hi)
        {
            int j = I + 1;
            bool Number(out int v)
            {
                int start = j;
                long n = 0;
                while (j < s.Length && s[j] is >= (byte)'0' and <= (byte)'9') n = Math.Min(n * 10 + (s[j++] - '0'), 1 << 30);
                v = (int)n;
                return j > start;
            }
            hi = 0;
            if (!Number(out lo)) return false;
            hi = lo;
            if (j < s.Length && s[j] == ',')
            {
                j++;
                if (!Number(out hi)) hi = -1;
            }
            if (j >= s.Length || s[j] != '}') return false;
            int at = I;
            I = j + 1;
            if (hi >= 0 && hi < lo) throw Fail(at, "numbers out of order in {} quantifier", I - at);
            if (Math.Max(lo, hi) > MaxCount) throw Fail(at, "repeat count too large (at most 1000)", I - at);
            return true;
        }

        private bool QuantifierAt()
        {
            if (I >= s.Length) return false;
            if (s[I] is (byte)'*' or (byte)'+' or (byte)'?') return true;
            if (s[I] != '{') return false;
            int save = I;
            bool q = Counted(out _, out _);
            I = save;
            return q;
        }

        private int Atom()
        {
            int at = I;
            byte c = s[I];
            if (c == '(')
            {
                I++;
                int g = -1;
                if (I < s.Length && s[I] == '?')
                {
                    byte next = I + 1 < s.Length ? s[I + 1] : (byte)0;
                    if (next == ':') I += 2;
                    else if (next is (byte)'=' or (byte)'!') throw Fail(at, "lookahead is not supported", 3);
                    else if (next == '<') throw Fail(at, "lookbehind and named groups are not supported", 3);
                    else throw Fail(at, "invalid group", 2);
                }
                else g = ++Groups;
                if (++_depth > 256) throw Fail(at, "groups nested deeper than 256");
                int inner = Alt();
                _depth--;
                if (I >= s.Length) throw Fail(at, "missing ')'");
                I++;
                return Add(new Part(Kind.Group, inner) { Group = g });
            }
            if (c == '[') return Class();
            if (c == '.')
            {
                I++;
                var any = new Bits();
                any.Set('\n');
                any.Set('\r');
                any.Invert();
                return Add(new Part(Kind.Class) { Class = any });
            }
            if (c is (byte)'^' or (byte)'$') { I++; return Add(new Part(c == '^' ? Kind.Bol : Kind.Eol)); }
            var b = new Bits();
            if (c == '\\')
            {
                I++;
                int v = Escape(ref b, false);
                if (v >= 0) { b = new Bits(); b.Set(v); }
                return ByteClass(b);
            }
            if (QuantifierAt()) throw Fail(at, "nothing to repeat");
            I++;
            b.Set(c);
            if (c < 0xC0) return ByteClass(b);
            // A character of several bytes is repeated as a whole.
            var cat = new Part(Kind.Cat, ByteClass(b));
            while (I < s.Length && (s[I] & 0xC0) == 0x80)
            {
                var t = new Bits();
                t.Set(s[I++]);
                cat.Kids.Add(ByteClass(t));
            }
            return Add(cat);
        }

        private int Cat()
        {
            var n = new Part(Kind.Cat);
            while (I < s.Length && s[I] != '|' && s[I] != ')')
            {
                int a = Atom();
                Kind k = Parts[a].Kind;
                while (QuantifierAt())
                {
                    if (k is Kind.Bol or Kind.Eol or Kind.Repeat) throw Fail(I, "nothing to repeat");
                    int lo, hi;
                    if (s[I] == '{') Counted(out lo, out hi);
                    else (lo, hi) = (s[I] == '+' ? 1 : 0, s[I++] == '?' ? 1 : -1);
                    var r = new Part(Kind.Repeat, a) { Min = lo, Max = hi };
                    if (I < s.Length && s[I] == '?') { r.Greedy = false; I++; }
                    a = Add(r);
                    k = Kind.Repeat;
                }
                n.Kids.Add(a);
            }
            return Add(n);
        }

        public int Alt()
        {
            var n = new Part(Kind.Alt, Cat());
            while (I < s.Length && s[I] == '|') { I++; n.Kids.Add(Cat()); }
            return n.Kids.Count == 1 ? n.Kids[0] : Add(n);
        }
    }

    private enum Op : byte { Class, Split, Jump, Save, Bol, Eol, Match, Mark, Check }
    private struct Inst(Op op, int a = 0, int b = 0) { public readonly Op Op = op; public int A = a, B = b; }

    private sealed class Nfa(List<Part> parts, bool reverse = false)
    {
        public readonly List<Inst> Insts = [];
        public readonly List<Bits> Classes = [];
        public readonly List<int> RegionOf = [], Parent = [];
        public bool TooBig;
        private int _region;

        public Nfa(Nfa o) : this(o._parts, o._reverse)
        {
            Insts.AddRange(o.Insts);
            Classes.AddRange(o.Classes);
            RegionOf.AddRange(o.RegionOf);
            Parent.AddRange(o.Parent);
            _region = o._region;
        }

        private readonly List<Part> _parts = parts;
        private readonly bool _reverse = reverse;

        public int Emit(Op op, int a = 0, int b = 0)
        {
            TooBig |= Insts.Count >= MaxInsts;
            Insts.Add(new Inst(op, a, b));
            RegionOf.Add(_region);
            return Insts.Count - 1;
        }

        /// <summary>One that goes on with the next.</summary>
        public void Then(Op op, int a) => Emit(op, a, Insts.Count + 1);

        private ref Inst this[int pc] => ref CollectionsMarshal.AsSpan(Insts)[pc];

        private bool Nullable(int n) => _parts[n] is var x && x.Kind switch
        {
            Kind.Class => false,
            Kind.Cat => x.Kids.TrueForAll(Nullable),
            Kind.Alt => x.Kids.Exists(Nullable),
            Kind.Repeat => x.Min == 0 || Nullable(x.Kids[0]),
            Kind.Group => Nullable(x.Kids[0]),
            _ => true,
        };

        public int Class(Bits b)
        {
            int k = Classes.IndexOf(b);
            if (k >= 0) return k;
            Classes.Add(b);
            return Classes.Count - 1;
        }

        public void Gen(int n)
        {
            if (TooBig) return;
            Part x = _parts[n];
            switch (x.Kind)
            {
                case Kind.Class: Then(Op.Class, Class(x.Class)); break;
                case Kind.Cat:
                    for (int k = 0; k < x.Kids.Count; k++) Gen(x.Kids[_reverse ? x.Kids.Count - 1 - k : k]);
                    break;
                case Kind.Alt:
                {
                    var jumps = new List<int>();
                    for (int k = 0; k < x.Kids.Count; k++)
                    {
                        bool more = k + 1 < x.Kids.Count;
                        int split = more ? Emit(Op.Split) : 0;
                        Gen(x.Kids[k]);
                        if (!more) continue;
                        jumps.Add(Emit(Op.Jump));
                        (this[split].A, this[split].B) = (split + 1, Insts.Count);
                    }
                    foreach (int j in jumps) this[j].A = Insts.Count;
                    break;
                }
                case Kind.Group:
                    if (x.Group >= 0 && !_reverse) Then(Op.Save, 2 * x.Group);
                    Gen(x.Kids[0]);
                    if (x.Group >= 0 && !_reverse) Then(Op.Save, 2 * x.Group + 1);
                    break;
                case Kind.Bol or Kind.Eol: Emit(x.Kind == Kind.Bol != _reverse ? Op.Bol : Op.Eol, Insts.Count + 1); break;
                case Kind.Repeat:
                {
                    for (int k = 0; k < x.Min && !TooBig; k++) Gen(x.Kids[0]);
                    void To(int split, int body, int end) => (this[split].A, this[split].B) = x.Greedy ? (body, end) : (end, body);
                    // A round that reads nothing ends the loop.
                    bool check = !_reverse && Nullable(x.Kids[0]);
                    void Round()
                    {
                        if (!check) { Gen(x.Kids[0]); return; }
                        int id = Parent.Count;
                        Parent.Add(_region);
                        _region = id + 1;
                        Then(Op.Mark, id);
                        Gen(x.Kids[0]);
                        Then(Op.Check, id);
                        _region = Parent[id];
                    }
                    if (x.Max < 0)
                    {
                        int l = Emit(Op.Split);
                        Round();
                        int j = Emit(Op.Jump, l);
                        To(l, l + 1, j + 1);
                        break;
                    }
                    var splits = new List<int>();
                    for (int k = x.Min; k < x.Max && !TooBig; k++) { splits.Add(Emit(Op.Split)); Round(); }
                    foreach (int sp in splits) To(sp, sp + 1, Insts.Count);
                    break;
                }
            }
        }
    }

    private static string LiteralPrefix(Nfa nfa)
    {
        var d = new Dfa(nfa, DfaKind.First);
        var o = new StringBuilder();
        for (List<int> at = d.Closure([0], false, false); at.Count == 1 && o.Length < 64;)
        {
            Inst x = nfa.Insts[at[0]];
            if (x.Op != Op.Class) break;
            int n = 0, one = 0;
            for (int b = 0; b < 256; b++) if (nfa.Classes[x.A].Has(b)) { n++; one = b; }
            if (n != 1) break;
            o.Append((char)one);
            at = d.Closure([x.B], false, false);
        }
        return o.ToString();
    }

    private static string Test(int lo, int hi) =>
        lo == hi ? $"c == {lo}u" : lo == 0 ? $"c <= {hi}u" : hi == 255 ? $"c >= {lo}u" : $"c - {lo}u <= {hi - lo}u";

    private static string Condition(Bits b)
    {
        var all = new List<string>();
        for (int lo = 0; lo < 256; lo++)
        {
            if (!b.Has(lo)) continue;
            int hi = lo;
            while (hi + 1 < 256 && b.Has(hi + 1)) hi++;
            all.Add(Test(lo, hi));
            lo = hi;
        }
        return all.Count == 0 ? "false" : string.Join(" || ", all);
    }

    /// <summary>The bytes that can come first from here; false: it may also end, or ask where it is.</summary>
    private static bool ReadsFirst(Nfa nfa, int from, ref Bits first)
    {
        var seen = new bool[nfa.Insts.Count];
        var stack = new Stack<int>([from]);
        while (stack.TryPop(out int pc))
        {
            if (seen[pc]) continue;
            seen[pc] = true;
            Inst x = nfa.Insts[pc];
            switch (x.Op)
            {
                case Op.Class: first.Add(nfa.Classes[x.A]); break;
                case Op.Split: stack.Push(x.A); stack.Push(x.B); break;
                case Op.Jump: stack.Push(x.A); break;
                case Op.Save: stack.Push(x.B); break;
                default: return false;
            }
        }
        return true;
    }

    /// <summary>The matcher that finds the groups, in what is known to match.</summary>
    private static string Backtracker(Nfa nfa, int marks, out int memo)
    {
        int n = nfa.Insts.Count;
        static string Go(int pc, int next) => next == pc + 1 ? "" : $"goto i{next}; ";
        bool[] plain = new bool[n], skipped = new bool[n], resumed = new bool[n];
        for (int pc = 0; pc + 3 < n; pc++)
        {
            Inst x = nfa.Insts[pc], body = nfa.Insts[pc + 1], back = nfa.Insts[pc + 2];
            if (x.Op != Op.Split) continue;
            int end = x.A == pc + 1 ? x.B : x.A;
            if (body.Op != Op.Class || body.B != pc + 2 || back.Op != Op.Jump || back.A != pc || end != pc + 3) continue;
            var next = new Bits();
            if (ReadsFirst(nfa, end, ref next) && !next.Meets(nfa.Classes[body.A])) plain[pc] = skipped[pc + 1] = skipped[pc + 2] = true;
        }
        for (int pc = 0; pc < n; pc++) if (nfa.Insts[pc].Op == Op.Split && !plain[pc]) resumed[nfa.Insts[pc].B] = true;
        var c = new StringBuilder("[](re::Bt& t) noexcept -> bool { const unsigned char* p = t.s; unsigned pc = 0; goto i0; fail: if (!t.pop(pc, p)) return false; switch (pc) { ");
        for (int k = 0; k < n; k++) if (resumed[k]) c.Append($"case {k}u: goto i{k}; ");
        c.Append("default: return false; } ");
        string Slot(int region) => $"{marks + region}u";
        memo = 0;
        for (int pc = 0; pc < n; pc++)
        {
            Inst x = nfa.Insts[pc];
            if (skipped[pc]) continue;
            c.Append($"i{pc}: ");
            if (plain[pc])
            {
                c.Append($"while (p != t.m) {{ unsigned c = *p; if (!({Condition(nfa.Classes[nfa.Insts[pc + 1].A])})) break; ++p; }} ").Append(Go(pc, pc + 3));
                continue;
            }
            switch (x.Op)
            {
                case Op.Class:
                    if (Condition(nfa.Classes[x.A]) is var set && set == "false") c.Append("goto fail; ");
                    else c.Append($"if (p == t.m) goto fail; {{ unsigned c = *p; if (!({set})) goto fail; }} ++p; ").Append(Go(pc, x.B));
                    break;
                case Op.Split:
                {
                    string entry = $"{memo++}u";
                    for (int r = nfa.RegionOf[pc]; r != 0; r = nfa.Parent[r - 1], memo++) entry += $" + (p - t.b == t.caps[{Slot(r - 1)}])";
                    c.Append($"if (t.seen({entry}, p)) goto fail; t.alt({x.B}u, p); ").Append(Go(pc, x.A));
                    break;
                }
                case Op.Jump: c.Append(Go(pc, x.A)); break;
                case Op.Save:
                    if (x.A > 1) c.Append($"t.save({x.A}u, p); ");
                    c.Append(Go(pc, x.B));
                    break;
                case Op.Bol: c.Append("if (p != t.b) goto fail; ").Append(Go(pc, x.A)); break;
                case Op.Eol: c.Append("if (p != t.e) goto fail; ").Append(Go(pc, x.A)); break;
                case Op.Mark: c.Append($"t.save({Slot(x.A)}, p); ").Append(Go(pc, x.B)); break;
                case Op.Check: c.Append($"if (p - t.b == t.caps[{Slot(x.A)}]) goto fail; ").Append(Go(pc, x.B)); break;
                default: c.Append("if (p != t.m) goto fail; return true; "); break;
            }
        }
        return c.Append('}').ToString();
    }

    private static readonly HashSet<string> Keep = ["bool", "break", "case", "char", "const", "default", "false", "goto", "if", "long", "noexcept", "nullptr", "re", "return", "short",
        "sizeof", "static", "switch", "true", "unsigned", "void", "while"];

    /// <summary>The code's own names as ones that no macro of the program has.</summary>
    private static string Reserved(string code)
    {
        static bool Word(char x) => char.IsAsciiLetterOrDigit(x) || x == '_';
        var o = new StringBuilder(code.Length + code.Length / 4);
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> keep = Keep.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < code.Length;)
        {
            if (!Word(code[i])) { o.Append(code[i++]); continue; }
            int j = i;
            while (j < code.Length && Word(code[j])) j++;
            ReadOnlySpan<char> w = code.AsSpan(i, j - i);
            if (!char.IsAsciiDigit(w[0]) && !(i >= 2 && code[i - 1] == ':' && code[i - 2] == ':') && !keep.Contains(w)) o.Append("__re_");
            o.Append(w);
            i = j;
        }
        return o.ToString();
    }

    public override void Literal(LiteralText t, Code o)
    {
        foreach (LiteralPart p in t.Parts) if (p.Hole) throw new PluginError(p.Begin, "a regex literal takes no holes (the pattern is compiled while building)");
        PluginError Whole(string text) => new(0, text, t.Text.Length);
        var ps = new Reader(t.Text);
        if (t.Text.AsSpan().StartsWith("(?i)"u8)) (ps.IgnoreCase, ps.I) = (true, 4);
        int root = ps.Alt();
        if (ps.I < t.Text.Length) throw new PluginError(ps.I, "unmatched ')'", 1);
        var nfa = new Nfa(ps.Parts);
        nfa.Then(Op.Save, 0);
        nfa.Gen(root);
        nfa.Then(Op.Save, 1);
        nfa.Emit(Op.Match);
        if (nfa.TooBig) throw Whole("pattern too large (more than 20000 NFA instructions; lower the repeat counts)");
        if (nfa.Parent.Count > 64) throw Whole("pattern too complex: more than 64 optional repeats that can match the empty string");
        Nfa any = new(nfa), back = new(ps.Parts, true);
        back.Gen(root);
        back.Emit(Op.Match);
        int loop = any.Emit(Op.Split, 0, any.Insts.Count + 1);
        var all = new Bits();
        all.Invert();
        any.Emit(Op.Class, any.Class(all), loop);
        var last = new Dfa(back, DfaKind.Back);
        last.Build(0);
        var first = new Dfa(any, DfaKind.First) { Limit = Math.Min(MaxStates, 4 * last.Count + 256) };
        if (!last.TooBig) first.Build(loop);
        int groups = ps.Groups + 1;
        string caps = Backtracker(nfa, 2 * groups, out int memo), code = $"re::make<{groups}UL, {2 * groups + nfa.Parent.Count}UL, {memo}UL, ";
        if (!last.TooBig && !first.TooBig)
        {
            if (!nfa.Insts.Exists(x => x.Op == Op.Bol)) first.Prefix = LiteralPrefix(nfa);
            bool one = first.Count <= MaxCodedStates && first.FindBegins(any.Insts.Count - 1);
            code += $"{(one ? 2 : 1)}>({last.Code()}, {first.Code()}, ";
        }
        else
        {
            // Start by start then, with a memory of what failed.
            var full = new Dfa(nfa, DfaKind.Full);
            var anchored = new Dfa(nfa, DfaKind.First) { Memo = true };
            full.Build(0);
            if (!full.TooBig) anchored.Build(0);
            if (full.TooBig || anchored.TooBig) throw Whole("pattern too complex: its DFA needs more than 3000 states");
            code += $"0>({full.Code()}, {anchored.Code()}, ";
            caps += $", {anchored.Count}u";
            var bytes = new Bits();
            var set = new List<int>();
            if (ReadsFirst(nfa, 0, ref bytes)) for (int b = 0; b < 256; b++) if (bytes.Has(b)) set.Add(b);
            if (set.Count is >= 1 and <= 3)
            {
                caps += $", {set.Count}u";
                if (set.Count == 2) set.Add(set[1]);
                foreach (int b in set) caps += $", {b}u";
            }
        }
        o.Add("(" + Reserved(code + caps + ")") + ")", 0);
    }
}
