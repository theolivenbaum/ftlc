using Ftlc.Support;

namespace Ftlc.Front;

// Warnings about operators, conversions and calls.
public sealed partial class Parser
{
    private static bool VolatileIn(CType t) => t.Volatile || (t.Kind == TypeKind.Array && VolatileIn(t.Base!));

    /// <summary>Whether evaluating it twice gives the same and changes nothing.</summary>
    private static bool Pure(Expr? e) => !Any(e, x => x.Kind is ExprKind.Call or ExprKind.Assign or ExprKind.AssignOp or ExprKind.IncDec or ExprKind.StmtExpr or ExprKind.Init
        or ExprKind.Comma or ExprKind.Str or ExprKind.CompoundLit or ExprKind.Builtin or ExprKind.VaArg || VolatileIn(x.Ty));

    private static Expr Stripped(Expr e)
    {
        while (e.Kind == ExprKind.Cast && e.Ty.IsInteger && e.A!.Ty.IsInteger) e = e.A;
        return e;
    }

    private static string Spelled(ExprKind op) => op switch
    {
        ExprKind.LogAnd => "&&", ExprKind.LogOr => "||", ExprKind.Eq => "==", ExprKind.Ne => "!=", ExprKind.Sub => "-", ExprKind.BitXor => "^", _ => "&",
    };

    /// <summary>After both operands of a binary operator: the left one began at a token, the operator is at another.</summary>
    private void BinaryWarnings(ExprKind op, Expr l, Expr r, int l0, int at)
    {
        if (_unevaluated > 0) return;
        if (op is >= ExprKind.Eq and <= ExprKind.Ge)
        {
            if (l.Ty.Kind == TypeKind.Array && r.Ty.Kind == TypeKind.Array && Warns(Warn.ArrayCompare))
                Report(Warn.ArrayCompare, new Diagnostic(PosOf(at), "comparison between two arrays compares their addresses"));
            if (l.Ty.IsInteger && r.Ty.IsInteger && _fn != null)
            {
                if (l.Ty.IsUnsigned != r.Ty.IsUnsigned && Warns(Warn.SignCompare)) SignCompare(l, r, l0, at);
                if ((l.Kind == ExprKind.Int || r.Kind == ExprKind.Int) && Warns(Warn.TypeLimits)) TypeLimits(op, l, r, l0, at);
            }
        }
        else if (op is ExprKind.Shl or ExprKind.Shr) ShiftCount(op, l, r, at);
        else if (op == ExprKind.Div && l.Ty.IsInteger && r.Ty.IsInteger && Bare(l.Ty).Kind != TypeKind.Bool && Bare(r.Ty).Kind != TypeKind.Bool && Warns(Warn.IntDivision)
            && PosOf(l0) != PosOf(at) && PosOf(at) != PosOf(_i - 1) && SpanOf(l0, _i - 1) > 0)
        {
            if (_divisions.Count == 16) _divisions.RemoveAt(0);
            _divisions.Add((l0, at, _i - 1));
        }
        if (op is ExprKind.LogAnd or ExprKind.LogOr or ExprKind.Eq or ExprKind.Ne or ExprKind.Sub or ExprKind.BitXor or ExprKind.BitAnd && Warns(Warn.RedundantExpr)) Redundant(op, l, r, l0, at);
    }

    private void ShiftCount(ExprKind op, Expr l, Expr r, int at)
    {
        if (r.Kind != ExprKind.Int || !l.Ty.IsInteger || !r.Ty.IsInteger || _unevaluated > 0) return;
        bool negative = r.I < 0 && !r.Ty.IsUnsigned;
        if (!negative && (ulong)r.I < (ulong)Promoted(l).Size * 8) return;
        Report(negative ? Warn.ShiftCountNegative : Warn.ShiftCountOverflow,
            new Diagnostic(PosOf(at), $"{(op == ExprKind.Shl ? "left" : "right")} shift count {(negative ? "is negative" : ">= width of type")}"));
    }

    // ---- comparisons of signed and unsigned ----

    /// <summary>Whether the user sees that this is signed: from a declaration that says so.</summary>
    private bool UserSigned(Expr e, int depth)
    {
        while (e.Kind == ExprKind.Cast && e.A!.Ty.IsInteger && !e.A.Ty.IsUnsigned && e.A.Ty.Size <= e.Ty.Size) e = e.A;
        if (depth > 4) return false;
        switch (e.Kind)
        {
            case ExprKind.Int: return true;
            case ExprKind.Neg: return UserSigned(e.A!, depth + 1);
            case ExprKind.Add or ExprKind.Sub or ExprKind.Mul: return UserSigned(e.A!, depth + 1) && UserSigned(e.B!, depth + 1);
            case ExprKind.Var:
                int k = DeclToken(e.V!);
                return k >= 2 && (IsSignedWord(k - 1) || (PlainName(k - 1)
                    && _names.Name(_t[k - 1].Sym) is "int8_t" or "int16_t" or "int32_t" or "int64_t" or "ptrdiff_t" or "ssize_t" or "intptr_t" or "intmax_t"));
            default: return false;
        }
    }

    /// <summary>for (int i = 0; ...; i++) whose body does not lower i.</summary>
    private bool CountsUp(Var v)
    {
        int k = DeclToken(v);
        if (k < 3 || _t[k - 2].Kind != Tok.LParen || !Word(k - 3, Kw.For) || Kind(k + 1) != Tok.Assign || !IntToken(k + 2, out _, out _)) return false;
        int sym = _t[k].Sym, header = Closer(k - 2), end = Kind(header + 1) == Tok.LBrace ? Closer(header + 1) : SkipErroneous(header + 1, false);
        for (int j = k + 3; j < end; j++)
        {
            if (_t[j].Kind != Tok.Ident || _t[j].Sym != sym) continue;
            Tok a = Kind(j + 1), b = Kind(j - 1);
            if (a is Tok.MinusMinus or Tok.MinusEq or Tok.Assign or Tok.StarEq or Tok.SlashEq || b is Tok.MinusMinus or Tok.Amp) return false;
            if (a == Tok.PlusEq && !IntToken(j + 2, out _, out _)) return false;
        }
        return true;
    }

    private void SignCompare(Expr l, Expr r, int l0, int at)
    {
        CType lt = Bare(l.Ty), rt = Bare(r.Ty);
        if (lt.Kind == TypeKind.Bool || rt.Kind == TypeKind.Bool || lt.Enum != null || rt.Enum != null) return;
        bool lu = lt.IsUnsigned;
        Expr s = lu ? r : l, u = lu ? l : r;
        CType st = lu ? rt : lt, ut = lu ? lt : rt;
        if (ut.Size < 4 || st.Size > ut.Size) return;
        Expr s0 = Stripped(s), u0 = Stripped(u);
        if (s0 is { Kind: ExprKind.Int, I: >= 0 } || (s0.Ty.IsUnsigned && s0.Ty.Size < st.Size) || u0 is { Kind: ExprKind.Member, Fld.BitWidth: > 0 and < 32 }) return;
        bool counter = s0.Kind == ExprKind.Var && CountsUp(s0.V!);
        if (counter && u0 is { Kind: ExprKind.Int, I: >= 0 } && u0.I <= (st.Size == 4 ? int.MaxValue : long.MaxValue)) { Engine!.ProvenSafe++; return; }
        if (!counter && (u0.Kind == ExprKind.Int || !UserSigned(s, 0))) return;
        var (sf, sl, uf, ul) = lu ? (at + 1, _i - 1, l0, at - 1) : (l0, at - 1, at + 1, _i - 1);
        string text = TextOf(sf, sl), other = TextOf(uf, ul);
        if (!counter && s0.Kind == ExprKind.Int && !text.StartsWith('-')) return;
        var d = new Diagnostic(PosOf(at), $"comparison of integers of different signs: '{st}' and '{ut}'").Spanned(PosOf(sf), text.Length);
        if (counter)
        {
            string n = s0.V!.Name;
            d.Labelled($"'{n}' counts up from 0 as '{st}'").Helped($"declare the counter as 'size_t {n}'");
            if (other.Length > 0) d.Noted($"the comparison is right while '{n}' >= 0, but '{other}' can exceed INT_MAX and then '{n}' overflows");
        }
        else d.Labelled(text.Length > 0 ? $"if negative, this converts to a huge '{ut}'" : $"a negative value converts to a huge '{ut}'")
            .Helped("check that it is >= 0 first, or compare in a signed type");
        Report(Warn.SignCompare, d);
    }

    // ---- comparisons that are always true or always false ----

    private void TypeLimits(ExprKind op, Expr l, Expr r, int l0, int at)
    {
        bool Literal(int from, int end, out long v)
        {
            bool neg = end - from == 2 && _t[from].Kind == Tok.Minus;
            v = 0;
            if ((neg ? from + 1 : from) + 1 != end || !IntToken(end - 1, out v, out bool plain) || !plain && v > int.MaxValue) return false;
            if (neg && _t[end - 1].Kind == Tok.Char) return false;
            if (neg) v = -v;
            return true;
        }
        int end = _i;
        bool right = Literal(at + 1, end, out long k);
        if (!right && !Literal(l0, at, out k)) return;
        Expr e = right ? l : r;
        var (e0, e1) = right ? (l0, at) : (at + 1, end);
        while (e.Kind == ExprKind.Cast && e.A!.Ty.IsInteger && (e.Ty.Size > e.A.Ty.Size || (e.Ty.Size == e.A.Ty.Size && e.Ty.IsUnsigned == e.A.Ty.IsUnsigned))) e = e.A;
        CType t = Bare(e.Ty);
        if (!t.IsInteger || t.Kind == TypeKind.Bool || t.Enum != null || t.Is128 || e.Kind is not (ExprKind.Var or ExprKind.Member)) return;
        bool uns = t.IsUnsigned;
        int bits = (int)t.Size * 8;
        long lo = uns ? 0 : long.MinValue >> (64 - bits);
        ulong hi = (uns ? ulong.MaxValue : long.MaxValue) >> (64 - bits);
        if (!right) op = op switch { ExprKind.Lt => ExprKind.Gt, ExprKind.Gt => ExprKind.Lt, ExprKind.Le => ExprKind.Ge, ExprKind.Ge => ExprKind.Le, _ => op };
        bool below = k < lo, above = k >= 0 && (ulong)k > hi, top = k >= 0 && (ulong)k >= hi;
        bool? always = op switch
        {
            ExprKind.Ge => k <= lo ? true : above ? false : null,
            ExprKind.Lt => k <= lo ? false : above ? true : null,
            ExprKind.Gt => below ? true : top ? false : null,
            ExprKind.Le => below ? false : top ? true : null,
            ExprKind.Eq => below || above ? false : null,
            _ => below || above ? true : null,
        };
        if (always is not { } yes) return;
        bool edge = !below && !above;
        if ((edge && !(uns && k == 0)) || (edge && !SourceIs(PosOf(right ? end - 1 : at - 1), "0")) || (uns && k < 0 && t.Size >= 4)) return;
        if (PosOf(l0) == PosOf(at) || PosOf(at) == PosOf(end - 1)) return;
        string type = "";
        if (e.Kind == ExprKind.Var)
        {
            int d = DeclToken(e.V!);
            if (e1 != e0 + 1 || d < 1) return;
            if (PlainName(d - 1)) type = _names.Name(_t[d - 1].Sym);
            else if (!IsNumberWord(d - 1)) return;
        }
        else
        {
            if (e.Fld!.BitWidth > 0) return;
            for (int j = e0; j < e1; j++) if ((j - e0) % 2 == 0 ? _t[j].Kind != Tok.Ident : _t[j].Kind is not (Tok.Dot or Tok.Arrow)) return;
        }
        if (type.Length == 0) type = t.ToString();
        string text = TextOf(l0, end - 1), name = TextOf(e0, e1 - 1);
        if (text.Length == 0) return;
        if (e.Kind == ExprKind.Var && uns && yes && Kind(l0 - 1) == Tok.Semi && Kind(end) == Tok.Semi && CountsDown(e.V!, l0, end) is { } help)
        {
            string max = type == "size_t" ? "SIZE_MAX" : t.Kind switch { TypeKind.ULLong => "ULLONG_MAX", TypeKind.ULong => "ULONG_MAX", TypeKind.UInt => "UINT_MAX", TypeKind.UShort => "USHRT_MAX", _ => "UCHAR_MAX" };
            Report(Warn.TypeLimits, new Diagnostic(PosOf(l0), $"the loop's condition '{text}' is always true for '{type}'").Spanned(PosOf(l0), text.Length)
                .Labelled($"'{e.V!.Name}' wraps to {max} after 0").Helped(string.Format(System.Globalization.CultureInfo.InvariantCulture, help, type)));
            return;
        }
        string range = edge || name.Length == 0 ? "" : uns ? $" (0 to {hi})" : $" ({lo} to {hi})";
        Report(Warn.TypeLimits, new Diagnostic(PosOf(l0), $"'{text}' is always {(yes ? "true" : "false")}: '{name}' is '{type}'{range}").Spanned(PosOf(l0), text.Length));
    }

    /// <summary>For the condition of a loop that counts an unsigned variable down past zero: how to write it.</summary>
    private string? CountsDown(Var v, int cond, int semi)
    {
        int d = DeclToken(v), f = d;
        while (f > 0 && f + 6 > d && _t[f].Kind != Tok.LParen) f--;
        if (f <= 0 || _t[f].Kind != Tok.LParen || !Word(f - 1, Kw.For) || d >= cond) return null;
        for (int j = d; j + 1 < cond; j++) if (_t[j].Kind == Tok.Semi) return null;
        bool down = false;
        for (int j = semi + 1, end = Closer(f); j < end; j++)
            down |= _t[j].Kind == Tok.Ident && _t[j].Sym == _t[d].Sym && (Kind(j - 1) == Tok.MinusMinus || Kind(j + 1) is Tok.MinusMinus or Tok.MinusEq);
        if (!down) return null;
        int stop = d + 1;
        while (stop < cond && _t[stop].Kind != Tok.Semi) stop++;
        if (Kind(d + 1) == Tok.Assign && stop >= d + 5 && IntToken(stop - 1, out long one, out _) && one == 1 && _t[stop - 2].Kind == Tok.Minus && TextOf(d + 2, stop - 3) is { Length: > 0 } from)
            return $"count down with 'for ({{0}} {v.Name} = {from.Replace("{", "{{").Replace("}", "}}")}; {v.Name}-- > 0;)'";
        return $"count down with '{v.Name}-- > 0' as the condition (from one past the first value)";
    }

    // ---- integer division whose result becomes a floating-point number ----

    private readonly List<(int From, int Op, int Last)> _divisions = [];

    private void IntDivision(Expr e, CType to)
    {
        if (e.Kind is not (ExprKind.Div or ExprKind.Int) || !e.Ty.IsInteger) return;
        int n = _divisions.FindLastIndex(d => PosOf(d.Op) == e.Pos || PosOf(d.From) == e.Pos);
        if (n < 0) return;
        var (from, op, last) = _divisions[n];
        long lv = 0, rv = 0;
        bool lc = op == from + 1 && _t[from].Kind == Tok.Num && IntToken(from, out lv, out _), rc = last == op + 1 && _t[last].Kind == Tok.Num && IntToken(last, out rv, out _);
        if (lc && rc && (rv == 0 || lv % rv == 0)) return;
        if (Kind(from - 1) == Tok.LParen && Kind(last + 1) == Tok.RParen && (Kind(from - 2) == Tok.RParen || IsNumberWord(from - 2))) return;
        string text = TextOf(from, last), l = TextOf(from, op - 1), r = TextOf(op + 1, last);
        if (text.Length == 0 || l.Length == 0 || r.Length == 0) return;
        string t = Bare(to).ToString();
        var d = new Diagnostic(PosOf(from), lc && rc ? $"'{text}' is integer division ({lv / rv}), then converted to '{t}'" : $"'{text}' is integer division, then converted to '{t}'")
            .Spanned(PosOf(from), text.Length);
        if (lc && l.All(char.IsAsciiDigit)) { d.Helped($"'{l}.0 / {r}'").Fixed(new Edit(EditKind.AfterToken, ".0", PosOf(from)), sure: false); d.NoPreview = true; }
        else d.Helped(op == from + 1 ? $"'({t}){l} / {r}'" : $"'({t})({l}) / {r}'");
        Report(Warn.IntDivision, d);
    }

    // ---- sizeof an array parameter ----

    /// <summary>After "sizeof v" or "sizeof(v)", which began at a token, of a pointer.</summary>
    private void SizeofPointer(Var v, int at)
    {
        int name = at + 1;
        bool paren = Kind(name) == Tok.LParen;
        if (paren) name++;
        if (_t[name].Kind != Tok.Ident || _names.Name(_t[name].Sym) != v.Name || _i != name + (paren ? 2 : 1)) return;
        int sym = _t[name].Sym, last = _i - 1, divEnd = 0;
        if (K == Tok.Slash && IsKwAt(_i + 1, Kw.Sizeof))
        {
            int j = _i + 2;
            bool p = Kind(j) == Tok.LParen;
            if (p) j++;
            if (Kind(j) == Tok.Star && _t[j + 1].Sym == sym && Kind(j + 1) == Tok.Ident) j += 2;
            else if (Kind(j) == Tok.Ident && _t[j].Sym == sym && Kind(j + 1) == Tok.LBracket && SourceIs(PosOf(j + 2), "0") && Kind(j + 3) == Tok.RBracket) j += 4;
            else j = 0;
            if (j > 0 && (!p || Kind(j) == Tok.RParen)) divEnd = p ? j : j - 1;
        }
        // Declared as an array?
        int d = _fn!.Params.Contains(v) ? DeclToken(v) : -1, close = d >= 0 && Kind(d + 1) == Tok.LBracket ? Closer(d + 1) : 0;
        if (close == 0 && divEnd == 0) return;
        string text = TextOf(at, last);
        if (text.Length == 0) text = $"sizeof({v.Name})";
        if (divEnd > 0)
        {
            string all = TextOf(at, divEnd);
            var w = new Diagnostic(PosOf(at), $"'{(all.Length > 0 ? all : $"sizeof({v.Name}) / sizeof({v.Name}[0])")}' divides the size of a pointer ({v.Ty.Size}) by an element's: not an element count")
                .Spanned(PosOf(at), all.Length).Helped("pass the element count along with the pointer");
            if (close > 0) w.Second(PosOf(d), SpanOf(d, close), $"an array parameter is a '{v.Ty}'");
            Report(Warn.SizeofPointer, w);
            return;
        }
        Report(Warn.SizeofPointer, new Diagnostic(PosOf(at), $"'{text}' is the size of a pointer ({v.Ty.Size}), not of the array").Spanned(PosOf(at), SpanOf(at, last))
            .Second(PosOf(d), SpanOf(d, close), $"an array parameter is a '{v.Ty}'").Helped("pass the size as a parameter"));
    }

    private bool IsKwAt(int i, Kw k) => Kind(i) == Tok.Ident && Word(i, k);

    // ---- the same thing twice ----

    /// <summary>After "l = r": l began at a token, the '=' is at another.</summary>
    private void SelfAssign(Expr l, Expr r, int l0, int at)
    {
        if (!l.IsLvalue || l.Ty.Kind is TypeKind.Struct or TypeKind.Array || l.Kind != Stripped(r).Kind || !SameTokens(l0, at, at + 1, _i) || !Pure(l) || !MacroFree(l0, _i)) return;
        string text = TextOf(l0, at - 1, 60);
        if (text.Length > 0) Report(Warn.SelfAssign, new Diagnostic(PosOf(l0), $"'{text}' is assigned to itself").Spanned(PosOf(l0), SpanOf(l0, _i - 1)));
    }

    private void Redundant(ExprKind op, Expr l, Expr r, int l0, int at)
    {
        int r0 = at + 1, r1 = _i;
        if (r1 <= r0 || at <= l0 || l.Ty.Kind == TypeKind.Struct || r.Ty.Kind == TypeKind.Struct) return;
        bool Whole(int b, int e)
        {
            for (int k = b; k < e; k++)
            {
                if (_t[k].Kind is Tok.LParen or Tok.LBracket) { k = Closer(k); continue; }
                if (_t[k].Kind is not (Tok.Ident or Tok.Num or Tok.Char or Tok.Str or Tok.Dot or Tok.Arrow or Tok.Bang or Tok.Tilde)) return false;
            }
            return true;
        }
        bool logical = op is ExprKind.LogAnd or ExprKind.LogOr, same = false, negated = false;
        if (op == ExprKind.BitAnd)
        {
            if (r1 != r0 + 1 || _t[r0].Kind != Tok.Num || r is not { Kind: ExprKind.Int, I: 0 } || !l.Ty.IsInteger || !SourceIs(PosOf(r0), "0")) return;
        }
        else if (SameTokens(l0, at, r0, r1)) same = true;
        else if (logical && ((_t[r0].Kind == Tok.Bang && Whole(r0 + 1, r1) && SameTokens(l0, at, r0 + 1, r1)) || (_t[l0].Kind == Tok.Bang && Whole(l0 + 1, at) && SameTokens(l0 + 1, at, r0, r1)))) negated = true;
        else return;
        if (same)
        {
            if (op is ExprKind.Eq or ExprKind.Ne or ExprKind.Sub && l.Ty.IsFloat) return;
            if (op is ExprKind.Sub or ExprKind.BitXor && !l.Ty.IsInteger) return;
            if (op is ExprKind.Eq or ExprKind.Ne && _t[l0].Kind == Tok.Amp) return;
        }
        if (!Pure(l) || !Pure(r) || !Any(l, x => x.Kind == ExprKind.Var) || !MacroFree(l0, r1)) return;
        string a = negated && _t[l0].Kind == Tok.Bang ? TextOf(l0 + 1, at - 1, 40) : TextOf(l0, at - 1, 40), whole = TextOf(l0, r1 - 1, 80);
        if (a.Length == 0 || whole.Length == 0) return;
        var d = new Diagnostic(PosOf(l0), same ? $"both sides of '{Spelled(op)}' are '{a}'{(logical ? "" : ": it is always " + (op switch { ExprKind.Eq => "true", ExprKind.Ne => "false", _ => "0" }))}"
            : $"'{whole}' is always {(negated ? op == ExprKind.LogOr ? "true" : "false" : "0")}").Spanned(PosOf(l0), SpanOf(l0, r1 - 1));
        if (same && logical) d.Labelled("did you mean another variable on one side?");
        Report(Warn.RedundantExpr, d);
    }

    // ---- array bounds ----

    private readonly List<(Var? V, long First, long Last, int Body)> _loopBounds = [];
    private readonly List<(int Loop, int From, int Open, int Close, long Count, Var? Array)> _boundsHits = [];

    /// <summary>After "a[i]".</summary>
    private void ArrayBounds(Expr array, Expr index)
    {
        if (_unevaluated > 0 || _fn == null || !Warns(Warn.ArrayBounds) || array.Ty is not { Kind: TypeKind.Array, Count: > 0 and var n } || array.Ty.IsVla || !index.Ty.IsInteger) return;
        Expr x = Stripped(index);
        int loop = -1;
        long v = x.I;
        if (x.Kind == ExprKind.Var)
        {
            loop = _loopBounds.FindLastIndex(l => l.V == x.V);
            if (loop < 0) return;
            var (_, first, last, _) = _loopBounds[loop];
            if (last < n || first < 0 || first > last) return;
            v = last;
        }
        else if (x.Kind != ExprKind.Int || (v >= 0 && v < n) || (v < 0 && index.Ty.IsUnsigned)) return;
        Var? a = null;
        if (array.Kind == ExprKind.Var) a = array.V;
        else if (array.Kind == ExprKind.Member)
        {
            // An array at the end of a struct may be a flexible one.
            StructDef d = array.A!.Ty.Struct!;
            int f = d.Fields.FindIndex(g => g.Offset == array.Fld!.Offset && g.Name == array.Fld.Name);
            if (d.IsUnion || f < 0 || f + 1 == d.Fields.Count) return;
        }
        else return;
        int close = _i - 1, open = Kind(close) == Tok.RBracket ? Opener(close) : -1;
        if (open < 1 || _t[open - 1].Kind != Tok.Ident) return;
        int from = open - 1;
        while (from >= 2 && _t[from - 1].Kind is Tok.Dot or Tok.Arrow && _t[from - 2].Kind == Tok.Ident) from -= 2;
        if (v == n && Kind(from - 1) == Tok.Amp && Kind(from - 2) is not (Tok.Ident or Tok.RParen or Tok.RBracket or Tok.Num or Tok.Char)) return;     // &a[n]
        if (!MacroFree(from, open + 1)) return;
        if (loop >= 0) _boundsHits.Add((loop, from, open, close, n, a));
        else ReportBounds(from, open, close, v, n, a, "");
    }

    private void ReportBounds(int from, int open, int close, long v, long n, Var? array, string label)
    {
        string name = TextOf(from, open - 1, 60);
        if (name.Length == 0) return;
        var d = new Diagnostic(PosOf(from), v < 0 ? $"index {v} is before the start of '{name}'" : $"index {v} is past the end of '{name}', which has {n} element{(n == 1 ? "" : "s")}")
            .Spanned(PosOf(from), SpanOf(from, close)).Labelled(label);
        if (array != null && SourceIs(array.Pos, array.Name))
            d.Second(array.Pos, array.Name.Length, n == 1 ? "1 element: the only valid index is 0" : $"{n} elements: valid indices 0..{n - 1}");
        Report(Warn.ArrayBounds, d);
    }

    /// <summary>At the body of "for (i = first; i &lt; last; i++)".</summary>
    private int LoopBegins(Stmt s)
    {
        Stmt? i = s.Init is { Kind: StmtKind.Block, Items: [var only] } ? only : s.Init;
        Var? v = null;
        Expr? init = null;
        if (i is { Kind: StmtKind.Decl }) (v, init) = (i.V, i.E);
        else if (i is { Kind: StmtKind.Expr, E: { Kind: ExprKind.Assign, A.Kind: ExprKind.Var } a }) (v, init) = (a.A!.V, a.B);
        (Var?, long, long, int) l = (null, 0, -1, _i);
        if (v != null && v.Ty.IsInteger && init != null && Stripped(init) is { Kind: ExprKind.Int } first && s.E is { Kind: ExprKind.Lt or ExprKind.Le } c
            && Stripped(c.A!) is { Kind: ExprKind.Var } cv && cv.V == v && Stripped(c.B!) is { Kind: ExprKind.Int } last
            && s.Step is { Kind: ExprKind.IncDec, I: 1, A: { Kind: ExprKind.Var } sv } && sv.V == v)
            l = (v, first.I, c.Kind == ExprKind.Lt ? last.I - 1 : last.I, _i);
        _loopBounds.Add(l);
        return _loopBounds.Count - 1;
    }

    private void LoopEnds(int loop)
    {
        if (loop >= _loopBounds.Count) return;      // an error ended it
        var (v, _, last, body) = _loopBounds[loop];
        _loopBounds.RemoveRange(loop, _loopBounds.Count - loop);
        var hits = _boundsHits.FindAll(h => h.Loop == loop);
        _boundsHits.RemoveAll(h => h.Loop >= loop);
        if (v == null || hits.Count == 0) return;
        for (int k = body; k < _i; k++)
        {
            if (_t[k].Kind != Tok.Ident) continue;
            if (Word(k, Kw.Break) || Word(k, Kw.Return) || Word(k, Kw.Goto)) return;
            string w = _names.Name(_t[k].Sym);
            if (w is "longjmp" or "exit" or "abort") return;
            if (w == v.Name && (Kind(k - 1) is Tok.PlusPlus or Tok.MinusMinus or Tok.Amp || Kind(k + 1) is Tok.PlusPlus or Tok.MinusMinus or Tok.Assign or >= Tok.PlusEq and <= Tok.ShrEq)) return;
        }
        foreach (var (_, from, open, close, n, a) in hits)
        {
            bool plain = true;
            for (int k = body; k < from && plain; k++)
                plain = _t[k].Kind is not (Tok.Question or Tok.AndAnd or Tok.OrOr) && !(PlainName(k) && Kind(k + 1) == Tok.Colon)
                    && !(_t[k].Kind == Tok.Ident && _t[k].Sym < (int)Kw.Count && Keywords.Canonical(_t[k].Sym) is Kw.If or Kw.Switch or Kw.While or Kw.For or Kw.Do or Kw.Case or Kw.Default or Kw.Continue);
            if (plain) ReportBounds(from, open, close, last, n, a, $"reaches index {last} on the last iteration");
        }
    }

    // ---- conversions ----

    /// <summary>A pointer converted to another pointer type without a cast.</summary>
    private void PointerConversion(Expr e, CType to)
    {
        CType a = e.Ty.Base!, b = to.Base!;
        static Quals Of(CType t) => t.Kind == TypeKind.Array ? Of(t.Base!) : t.Q;
        Quals lost = Of(a) & ~Of(b) & (Quals.Const | Quals.Volatile);
        if (b.Kind == TypeKind.Void) lost &= ~Quals.Volatile;
        if (lost != 0 && Warns(Warn.DiscardedQualifiers))
            Report(Warn.DiscardedQualifiers, new Diagnostic(e.Pos, $"conversion to '{to}' discards the '{((lost & Quals.Const) != 0 ? "const" : "volatile")}' qualifier of the pointed-to type"));
    }

    /// <summary>Whether an incompatible pointer is only worth a warning, which is given here.</summary>
    private bool PermitsPointer(Expr e, CType to)
    {
        if (Engine == null || _runtime) return false;
        if (Engine.Warnings.Permitted(Warn.IncompatiblePointerTypes) == 2 && !OldC) return false;
        Report(Warn.IncompatiblePointerTypes, new Diagnostic(e.Pos, $"incompatible pointer types: '{e.Ty}' to '{to}'"));
        return true;
    }

    // ---- calls ----

    /// <summary>After "f(args)", whose '(' is at a token.</summary>
    private void CallWarnings(Expr callee, List<Expr> args, int open, int pos)
    {
        Func? f = callee.Kind == ExprKind.FuncRef ? callee.Fn : null;
        if (f == null) return;
        _notes.TryGetValue(f, out FuncNotes? n);
        if (n?.Deprecated is { } why && Warns(Warn.Deprecated))
            Report(Warn.Deprecated, new Diagnostic(PlainName(open - 1) ? PosOf(open - 1) : pos, $"'{f.Name}' is deprecated{(why.Length > 0 ? ": " + why : "")}"));
        if (_unevaluated == 0) FormatCall(f, n, args, pos);
    }
}
