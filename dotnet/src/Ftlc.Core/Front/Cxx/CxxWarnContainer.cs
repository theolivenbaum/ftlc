using Ftlc.Support;

namespace Ftlc.Front;

// Warnings about how the library is used (src/front/lint.cpp): comparators that are no order, and size() or find() where
// empty() or contains() says it. They look at the whole file, after it was read.
public sealed partial class Parser
{
    private readonly List<(int Dot, CType Of, Func In)> _containerCalls = [];   // by position

    /// <summary>At the name after '.' or '->' of an object.</summary>
    private void NoteContainer(Expr o)
    {
        if (_fn != null && Kind(_i + 1) == Tok.LParen && _t[_i].Kind == Tok.Ident && NameAt(_i) is "size" or "length" or "find" or "count") _containerCalls.Add((PosOf(_i - 1), o.Ty.Unq, _fn));
    }

    // ---- comparators ----

    private readonly record struct Order(int Ret, int Op, int End, bool Negated);

    private static readonly string[] Ordering = ["sort", "stable_sort", "partial_sort", "partial_sort_copy", "nth_element", "is_sorted", "is_sorted_until", "merge", "inplace_merge", "min_element", "max_element", "minmax_element",
        "make_heap", "push_heap", "pop_heap", "sort_heap", "is_heap", "set_union", "set_intersection", "set_difference", "set_symmetric_difference", "includes"];

    private List<int> ParamNames(int open, out int close)
    {
        var l = new List<int>();
        close = Closer(open);
        for (int k = open + 1; k <= close; k = TopNext(k)) if (k == close || _t[k].Kind == Tok.Comma) { if (close > open + 1) l.Add(PlainNameX(k - 1) ? _t[k - 1].Sym : -1); }
        return l;
    }

    /// <summary>a.x.y: past it; who: the parameter, or -1 for a member; chain: what follows that.</summary>
    private int Operand(int k, List<int> ps, bool member, out int who, out int chain)
    {
        (who, chain) = (-1, k);
        if (KwAt(k) == Kw.This && Kind(k + 1) == Tok.Arrow) { if (!member) return 0; chain = k += 2; }
        else if (!PlainNameX(k)) return 0;
        else if ((who = ps.IndexOf(_t[k].Sym)) >= 0)
        {
            chain = ++k;
            if (!IsMember(Kind(k))) return k;
            chain = ++k;
        }
        else if (!member) return 0;
        while (true)
        {
            if (Kind(k) != Tok.Ident) return 0;
            if (!IsMember(Kind(++k))) return k;
            k++;
        }
    }

    /// <summary>{ return a.x &lt;= b.x; } or { return !(a.x &lt; b.x); }</summary>
    private bool NoOrder(int lb, List<int> ps, bool member, out Order h)
    {
        h = default;
        if (Kind(lb) != Tok.LBrace || KwAt(lb + 1) != Kw.Return) return false;
        int k = lb + 2, op = k;
        bool neg = Kind(k) == Tok.Bang && Kind(k + 1) == Tok.LParen;
        if (neg) k += 2;
        int e1 = Operand(k, ps, member, out int w1, out int c1);
        if (e1 == 0 || (neg ? Kind(e1) is not (Tok.Lt or Tok.Gt) : Kind(e1) is not (Tok.Le or Tok.Ge))) return false;
        if (!neg) op = e1;
        int e2 = Operand(e1 + 1, ps, member, out int w2, out int c2);
        if (e2 == 0 || w1 == w2 || (member ? w1 != -1 && w2 != -1 : w1 < 0 || w2 < 0) || (c1 != e1 || c2 != e2) && !SameTokens(c1, e1, c2, e2)) return false;
        if (neg && Kind(e2++) != Tok.RParen) return false;
        if (Kind(e2) != Tok.Semi || Kind(e2 + 1) != Tok.RBrace) return false;
        h = new Order(lb + 1, op, e2, neg);
        return MacroFree(lb, e2 + 2);
    }

    private Diagnostic Explained(in Order h, string message, bool sure)
    {
        int at = PosOf(h.Op);
        var d = new Diagnostic(at, message);
        if (h.Negated) return d.Spanned(at, SpanOf(h.Op, h.End - 1)).Labelled("true when the elements are equal");
        bool le = Kind(h.Op) == Tok.Le;
        d.Spanned(at, 2).Labelled(le ? "use '<'" : "use '>'").Fixed(new Edit(EditKind.At, le ? "<" : ">", at, 2), sure);
        if (TextOf(h.Ret, h.End, 120) is { Length: > 0 } r) d.Helped($"'{r.Replace(le ? "<=" : ">=", le ? "<" : ">", StringComparison.Ordinal)}'");
        d.NoPreview = true;
        return d;
    }

    private void Comparators()
    {
        var named = new Dictionary<int, (Order H, int End)>();
        for (int k = 2; k + 4 < _t.Length; k++)
        {
            if (_t[k].Kind != Tok.Ident) continue;
            Tok next = Kind(k + 1);
            if (next == Tok.Assign && Kind(k + 2) == Tok.LBracket)
            {
                int j = Closer(k + 2) + 1;
                if (Kind(j) != Tok.LParen) continue;
                List<int> ps = ParamNames(j, out int rp);
                int lb = rp + 1, se = k;
                while (Kind(lb) is not (Tok.LBrace or Tok.Semi or Tok.Eof) && lb < rp + 8) lb++;
                if (ps.Count != 2 || !NoOrder(lb, ps, false, out Order h)) { named.Remove(_t[k].Sym); continue; }
                for (int d = 0; Kind(se) != Tok.Eof && !(Kind(se) == Tok.RBrace && d-- == 0); se++) if (Kind(se) == Tok.LBrace) d++;
                named[_t[k].Sym] = (h, se);
            }
            else if (KwAt(k) == Kw.Operator && next is Tok.Lt or Tok.Gt && Kind(k + 2) == Tok.LParen)
            {
                List<int> ps = ParamNames(k + 2, out int rp);
                int lb = rp + 1;
                while (KwAt(lb) is Kw.Const or Kw.Noexcept) lb++;
                if (ps.Count is not (1 or 2) || !NoOrder(lb, ps, ps.Count == 1, out Order h)) continue;
                Report(Warn.BadComparator, Explained(h, $"this 'operator{(next == Tok.Lt ? "<" : ">")}' returns true for equal elements, so {(next == Tok.Lt ? "std::sort, std::set and std::map using it" : "std::greater, and std::sort, std::set and std::map ordered by it,")} have undefined behavior", false));
            }
            else if (next == Tok.LParen && Kind(k - 1) == Tok.ColonColon && (Named(k - 2, "std") || Named(k - 2, "ranges")) && Array.IndexOf(Ordering, NameAt(k)) >= 0)
            {
                int rp = Closer(k + 1), a = k + 2;
                for (int j = a; j < rp; j = TopNext(j)) if (_t[j].Kind == Tok.Comma) a = j + 1;
                if (a == k + 2) continue;
                string user = "std::" + NameAt(k);
                string message = $"this comparator returns true for equal elements, so '{user}' has undefined behavior";
                if (Kind(a) == Tok.LBracket)
                {
                    int j = Closer(a) + 1;
                    if (Kind(j) != Tok.LParen) continue;
                    List<int> ps = ParamNames(j, out int lrp);
                    int lb = lrp + 1;
                    while (lb < rp && Kind(lb) != Tok.LBrace && lb < lrp + 8) lb++;
                    if (ps.Count == 2 && NoOrder(lb, ps, false, out Order h)) Report(Warn.BadComparator, Explained(h, message, user.EndsWith("sort", StringComparison.Ordinal)));
                }
                else if (PlainNameX(a) && a + 1 == rp && named.TryGetValue(_t[a].Sym, out var n) && a < n.End)
                    Report(Warn.BadComparator, Explained(n.H, message, false).Noted($"passed to '{user}' here", PosOf(a)));
            }
        }
    }

    // ---- size() == 0, find() != end() ----

    /// <summary>The first token of a chain like a::b.c(x)[i].d that ends at a token; -1 when it is none.</summary>
    private int ChainStart(int k)
    {
        for (int n = 0; n < 64 && k > 0; n++)
        {
            Tok q = _t[k].Kind;
            if (q is Tok.RParen or Tok.RBracket)
            {
                int j = Opener(k);
                if (j <= 0) return -1;
                if (Kind(j - 1) is Tok.Ident or Tok.RParen or Tok.RBracket) { k = j - 1; continue; }
                return q == Tok.RParen ? j : -1;
            }
            if (q != Tok.Ident) return -1;
            if (Kind(k - 1) is Tok.Dot or Tok.Arrow or Tok.ColonColon) { k -= 2; continue; }
            return k;
        }
        return -1;
    }

    private bool PlainChain(int a, int b)
    {
        for (; a < b; a++) if (_t[a].Kind is not (Tok.Ident or Tok.Dot or Tok.Arrow or Tok.ColonColon)) return false;
        return true;
    }

    private bool LowBefore(int i) => Kind(i) is Tok.LParen or Tok.Comma or Tok.Semi or Tok.LBrace or Tok.RBrace or Tok.Assign or Tok.AndAnd or Tok.OrOr or Tok.Question or Tok.Colon or Tok.LBracket || KwAt(i) == Kw.Return;
    private bool LowAfter(int i) => Kind(i) is Tok.RParen or Tok.Semi or Tok.Comma or Tok.AndAnd or Tok.OrOr or Tok.Question or Tok.Colon or Tok.RBracket or Tok.RBrace;

    private static bool HasNpos(string n) => n is "std" or "string" or "string_view" or "wstring" or "wstring_view";

    /// <summary>Past std::string::npos; 0: it is not that.</summary>
    private int NposAt(int k)
    {
        for (int n = 0; n < 4; n++, k += 2)
        {
            if (Kind(k) != Tok.Ident) return 0;
            if (Named(k, "npos")) return n > 0 ? k + 1 : 0;
            if (!HasNpos(NameAt(k)) || Kind(k + 1) != Tok.ColonColon) return 0;
        }
        return 0;
    }

    private int NposBefore(int last)
    {
        if (last < 0 || !Named(last, "npos")) return -1;
        int k = last;
        while (Kind(k - 1) == Tok.ColonColon && Kind(k - 2) == Tok.Ident && HasNpos(NameAt(k - 2))) k -= 2;
        return k < last ? k : -1;
    }

    private enum Test { None, Compared, UnderNot, Condition }

    /// <summary>A number that is only asked to be 0 or not: from and to its test, and whether that is for 'not 0'.</summary>
    private Test NumberTest(int s, int rp, out int from, out int to, out bool not)
    {
        (from, to, not) = (s, rp, false);
        static int Compare(Tok op, long v, bool yoda)
        {
            if (yoda) op = op switch { Tok.Lt => Tok.Gt, Tok.Gt => Tok.Lt, Tok.Le => Tok.Ge, Tok.Ge => Tok.Le, _ => op };
            return (v, op) switch { (0, Tok.EqEq) or (1, Tok.Lt) => 0, (0, Tok.Ne or Tok.Gt) or (1, Tok.Ge) => 1, _ => -1 };
        }
        Tok before = Kind(s - 1), after = Kind(rp + 1);
        static bool IsCmp(Tok q) => q is Tok.EqEq or Tok.Ne or >= Tok.Lt and <= Tok.Ge;
        if (IsCmp(after) && Kind(rp + 2) == Tok.Num && IntToken(rp + 2, out long v, out _) && LowAfter(rp + 3) && LowBefore(s - 1) && Compare(after, v, false) is >= 0 and var n) { to = rp + 2; not = n == 1; return Test.Compared; }
        if (IsCmp(before) && Kind(s - 2) == Tok.Num && IntToken(s - 2, out v, out _) && LowBefore(s - 3) && LowAfter(rp + 1) && Compare(before, v, true) is >= 0 and var m) { from = s - 2; not = m == 1; return Test.Compared; }
        if (before == Tok.Bang) { from = s - 1; return Test.UnderNot; }
        not = true;
        return (before is Tok.AndAnd or Tok.OrOr && LowAfter(rp + 1)) || ((after is Tok.AndAnd or Tok.OrOr || (after == Tok.Question && Kind(rp + 2) != Tok.Colon)) && LowBefore(s - 1))
            || (before == Tok.LParen && KwAt(s - 2) is Kw.If or Kw.While && after == Tok.RParen) ? Test.Condition : Test.None;
    }

    private void ContainerCalls()
    {
        var at = new Dictionary<int, int>();
        foreach (var c in _containerCalls) at[c.Dot] = -1;
        for (int k = 0; k < _t.Length; k++) if (IsMember(_t[k].Kind) && at.ContainsKey(_t[k].Pos)) at[_t[k].Pos] = k;
        var done = new HashSet<int>();
        foreach (var (pos, of, f) in _containerCalls.OrderBy(c => at[c.Dot]))
        {
            int d = at[pos];
            if (d < 1 || !done.Add(d)) continue;
            int rp = Closer(d + 2), s = ChainStart(d - 1);
            if (s < 3 || Kind(rp + 1) == Tok.Eof) continue;
            ClassInfo x = Info(of);
            string n = NameAt(d + 1), lib = x.User ? "" : BareName(x);
            bool str = lib is "basic_string" or "basic_string_view", assoc = lib is "map" or "set" or "multimap" or "multiset" or "unordered_map" or "unordered_set" or "unordered_multimap" or "unordered_multiset";
            if (n is "size" or "length")
            {
                if (rp != d + 3 || !Engine!.On(Warn.ContainerSizeEmpty)) continue;
                bool own = false;
                if (!(str || (n == "size" && (assoc || lib is "vector" or "deque" or "list" or "array" or "span" or "queue" or "stack" or "priority_queue" or "flat_map" or "flat_set"))))
                {
                    own = n == "size" && x.User && MemberOf(of, N("empty")) is { Fns: { } fns } && fns.Exists(m => m.Ty.Params.Length == 0 && m.Ty.Base!.Kind == TypeKind.Bool && ((m.Ty.X?.FnQ ?? 0) & Quals.Const) != 0);
                    if (!own) continue;
                }
                if (f.X!.Cls?.Struct == of.Struct && _names.Name(f.X.Name) is "empty" or "size" or "length") continue;
                Test how = NumberTest(s, rp, out int from, out int to, out bool not);
                if (how == Test.None || !MacroFree(from, to + 1) || TextOf(s, d, 60) is not { Length: > 0 } recv || TextOf(from, to, 80) is not { Length: > 0 } text) continue;
                string better = (not ? "!" : "") + recv + "empty()";
                Report(Warn.ContainerSizeEmpty, Marked(from, to, how == Test.Condition ? $"'{text}' used as a condition tests emptiness" : $"'{text}' tests emptiness").Fixed(Replace(from, to, better), !own).Helped($"use '{better}'"));
            }
            else if (rp > d + 3 && Engine!.On(Warn.UseContains) && (str || assoc) && StdCxx >= (str ? 2023 : 2020) && !(str && n == "count")) Contains(s, d, rp, n == "count", str);
        }
        _containerCalls.Clear();
    }

    private void Contains(int s, int d, int rp, bool count, bool str)
    {
        for (int k = d + 3; k < rp; k = TopNext(k)) if (_t[k].Kind == Tok.Comma) return;
        int from = -1, to = rp, len = d - s;
        bool not = false;
        Test how = Test.Compared;
        Tok before = Kind(s - 1), after = Kind(rp + 1);
        bool eqAfter = after is Tok.EqEq or Tok.Ne && LowBefore(s - 1), eqBefore = before is Tok.EqEq or Tok.Ne && LowAfter(rp + 1);
        if (count)
        {
            how = NumberTest(s, rp, out from, out to, out not);
            if (how == Test.None) return;
            not = how == Test.Compared ? !not : how == Test.UnderNot;
        }
        else if (str)
        {
            if (eqAfter && NposAt(rp + 2) is > 0 and var ne && LowAfter(ne)) (from, to, not) = (s, ne - 1, after == Tok.EqEq);
            else if (eqAfter && PlainChain(s, d) && SameTokens(s, d + 1, rp + 2, rp + 3 + len) && Named(rp + 3 + len, "npos") && LowAfter(rp + 4 + len)) (from, to, not) = (s, rp + 3 + len, after == Tok.EqEq);
            else if (eqBefore && NposBefore(s - 2) is > 0 and var ns && LowBefore(ns - 1)) (from, not) = (ns, before == Tok.EqEq);
        }
        else if (PlainChain(s, d))
        {
            bool EndAt(int a) => a > 0 && SameTokens(s, d + 1, a, a + len + 1) && (Named(a + len + 1, "end") || Named(a + len + 1, "cend")) && Kind(a + len + 2) == Tok.LParen && Kind(a + len + 3) == Tok.RParen;
            if (eqAfter && EndAt(rp + 2) && LowAfter(rp + len + 6)) (from, to, not) = (s, rp + len + 5, after == Tok.EqEq);
            else if (eqBefore && EndAt(s - len - 5) && LowBefore(s - len - 6)) (from, not) = (s - len - 5, before == Tok.EqEq);
        }
        if (from < 0 || !MacroFree(from, to + 1) || TextOf(s, d, 60) is not { Length: > 0 } recv || (!str && LookedUpAgain(s, d, to))) return;
        string text = TextOf(from, to, 80), arg = TextOf(d + 3, rp - 1, 40), who = TextOf(s, d - 1, 40);
        if (text.Length == 0 || arg.Length == 0) return;
        string better = $"{(not ? "!" : "")}{recv}contains({arg})";
        bool lit = rp == d + 4 && Kind(d + 3) is Tok.Str or Tok.Char;
        Report(Warn.UseContains, Marked(from, to, count ? how == Test.Condition ? $"'{text}' used as a condition tests membership" : $"'{text}' tests membership" : $"'{text}' tests whether '{who}' contains {(lit ? arg : $"'{arg}'")}")
            .Fixed(Replace(from, to, better)).Helped($"use '{better}'"));
    }

    /// <summary>Whether what depends on the test then takes the element by the key again: find() is the better answer there.</summary>
    private bool LookedUpAgain(int s, int d, int to)
    {
        int k = to + 1, len = d - s;
        while (Kind(k) is not (Tok.Eof or Tok.Semi or Tok.Comma) && !Closes(Kind(k))) k = TopNext(k);
        int stop = k;
        if (Kind(k) == Tok.RParen)
        {
            int b = k + 1;
            for (int arms = 0; arms < 2; arms++)
            {
                if (Kind(b) == Tok.LBrace) b = Closer(b);
                else while (Kind(b) is not (Tok.Eof or Tok.Semi) && !Closes(Kind(b))) b = TopNext(b);
                stop = b;
                if (KwAt(b + 1) != Kw.Else) break;
                b += 2;
            }
        }
        for (int q = to + 1; q < stop && q + len + 2 < _t.Length; q++)
            if (SameTokens(s, d, q, q + len) && (Kind(q + len) == Tok.LBracket || (IsMember(Kind(q + len)) && Named(q + len + 1, "at")))) return true;
        return false;
    }
}
