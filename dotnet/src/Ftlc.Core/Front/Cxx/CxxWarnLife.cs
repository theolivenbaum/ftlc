using Ftlc.Support;

namespace Ftlc.Front;

// Warnings about objects that are used after they are gone or empty (src/front/lifetime.cpp): moved from, views and
// iterators whose container changed, copies of what owns a resource. They follow the tokens of a function, not all paths:
// in doubt nothing is said.
public sealed partial class Parser
{
    private readonly List<(int At, Expr? E, Func? Callee, int Param)> _moves = [];              // std::move(x): the x
    private readonly List<(int Ref, int Vec, int VecAt, int From, bool Loop, bool IsRef)> _views = [];
    private readonly Dictionary<Func, Src> _readBodies = [];                                        // the bodies read so far

    private Diagnostic Marked(int from, int last, string message) => new Diagnostic(PosOf(from), message).Spanned(PosOf(from), SpanOf(from, last));

    // ---- tokens ----

    private bool Named(int i, string name) => Kind(i) == Tok.Ident && _names.Name(_t[i].Sym) == name;
    private string NameAt(int i) => _names.Name(_t[i].Sym);
    private static bool Opens(Tok k) => k is Tok.LParen or Tok.LBracket or Tok.LBrace;
    private static bool Closes(Tok k) => k is Tok.RParen or Tok.RBracket or Tok.RBrace;
    private static bool IsMember(Tok before) => before is Tok.Dot or Tok.Arrow;
    private static bool Assigns(Tok k) => k is Tok.Assign or >= Tok.PlusEq and <= Tok.ShrEq;
    private static bool Steps(Tok k) => k is Tok.PlusPlus or Tok.MinusMinus;
    private bool IsJump(int k) => KwAt(k) is Kw.Return or Kw.Break or Kw.Continue or Kw.Goto or Kw.Case or Kw.Default or Kw.Throw or Kw.CoReturn;
    private bool IsLabel(int k) => PlainNameX(k) && Kind(k + 1) == Tok.Colon && Kind(k - 1) != Tok.Question;

    /// <summary>The next token, past what the brackets at this one hold.</summary>
    private int TopNext(int i) => Opens(_t[i].Kind) ? Closer(i) + 1 : i + 1;

    /// <summary>The '(' or '[' or '{' around a token.</summary>
    private int Around(int i)
    {
        while (--i >= 0)
            if (Closes(_t[i].Kind)) i = Opener(i); else if (Opens(_t[i].Kind)) return i;
        return -1;
    }

    private int LastOfExpr(int k)
    {
        int j = k;
        while (Kind(j) is not (Tok.Semi or Tok.Comma or Tok.Colon or Tok.Eof) && !Closes(Kind(j))) j = TopNext(j);
        return j > k ? j - 1 : k;
    }

    // ---- types ----

    private static string BareName(ClassInfo x) => Shared!.Name(x.Name);
    private static bool IsLib(CType t, string name) => IsClass(t) && !Info(t).User && BareName(Info(t)) == name;
    private static bool IsString(CType t) => IsLib(t, "basic_string");
    private static bool IsVector(CType t) => IsLib(t, "vector");

    private static CType Bared(CType t) => (IsRef(t) || t.IsPtr ? t.Base! : t).Unq;

    // ---- views of temporaries ----

    /// <summary>After <c>View v = init</c>, whose initializer began at a token.</summary>
    private void NoteView(Var v, in Given g, int from, int sym)
    {
        if (Kind(from) == Tok.Assign && g.E is { } init)
        {
            if (Warns(Warn.IteratorInvalidation) && init.Kind != ExprKind.List && _i > from + 2) IteratorDecl(v.Ty, sym, from + 1);
        }
        else if (g.Args is [{ } only]) init = only;
        else return;
        if (init.Kind != ExprKind.Obj || !IsView(v.Ty) || !OwnsStorage(init.Ty) || !Warns(Warn.Dangling)) return;
        string what = IsString(init.Ty) ? "string" : "vector";
        int last = Kind(from) == Tok.Assign ? _i - 1 : _i - 2;
        Report(Warn.Dangling, Marked(from + 1, last, $"'{v.Name}' views a temporary that is destroyed right away").Labelled($"this temporary {what} is destroyed at the end of the declaration")
            .Noted($"every later use of '{v.Name}' reads freed memory").Helped($"keep the {what} alive in a named variable and view that, or make '{v.Name}' a std::{what}"));
    }

    /// <summary>A reference member that a constructor binds to a converted copy.</summary>
    private void ReferenceMember(Field f, Expr? init, int pos)
    {
        if (!Warns(Warn.Dangling) || init == null || init.Kind is ExprKind.List or ExprKind.Ovl || f.Ty.Base!.Kind == TypeKind.Func || Related(f.Ty.Base, init.Ty, out _)) return;
        if (IsClass(init.Ty) && RefConv(init, f.Ty, true) is not { FromRvalue: true }) return;
        Report(Warn.Dangling, new Diagnostic(init.Pos != 0 ? init.Pos : pos, $"reference member '{_names.Name(f.Name)}' is bound to a temporary '{Shown(f.Ty.Base.Unq)}' converted from '{Shown(init.Ty.Unq)}', destroyed when the constructor returns"));
    }

    // ---- use after move ----

    private static readonly string[] EmptyWhenMoved = ["unique_ptr", "shared_ptr", "weak_ptr", "unique_lock", "shared_lock", "thread", "jthread", "any", "future", "shared_future", "promise", "packaged_task"];

    /// <summary>std::move(x) was read, up to its ')'.</summary>
    private void NoteMove(Expr made, Expr x)
    {
        int k = _i - 2;
        if (Kind(_i - 1) != Tok.RParen || !PlainNameX(k) || Kind(k - 1) != Tok.LParen || _fn == null) return;
        if (x.Kind != ExprKind.Var || LocalObject(x) is not { } v || v.Ty.Const || NameAt(k) != v.Name || !IsClass(v.Ty)) return;
        ClassInfo c = Info(v.Ty);
        if (c.Lambda || (!c.User && Array.IndexOf(EmptyWhenMoved, BareName(c)) >= 0)) return;
        if (!IsString(v.Ty) && !IsVector(v.Ty) && !c.Ctors.Exists(m => m.Ty.Params is [{ Kind: TypeKind.RRef } p] && p.Base!.Struct == v.Ty.Struct && m.X is { Defaulted: false, Synth: Synth.None })) return;
        if (!_moves.Exists(m => m.At == k)) _moves.Add((k, made, null, 0));
    }

    /// <summary>An argument goes to a parameter of the function chosen: what was moved may not be moved from there.</summary>
    private void MovedInto(Func f, int param, Expr arg)
    {
        if (!IsRef(f.Ty.Params[param])) return;
        for (int k = _moves.Count; --k >= 0 && k + 8 >= _moves.Count;)
            if (ReferenceEquals(_moves[k].E, arg)) { _moves[k] = _moves[k] with { Callee = f, Param = param }; return; }
    }

    private void MoveWarnings(int end)
    {
        foreach (var c in _moves)
        {
            int e = MovedSurely(c.At, end);
            if (e < 0 || (c.Callee != null && KeepsParam(c.Callee, c.Param)) || KeptByVisitor(c.At)) continue;
            int sym = _t[c.At].Sym, use = UseAfter(sym, e + 1, end);
            if (use < 0) continue;
            int from = c.At, to = c.At;
            if (Kind(from - 1) == Tok.LParen && Kind(from - 2) == Tok.Ident)
            {
                from -= Kind(from - 3) == Tok.ColonColon && Kind(from - 4) == Tok.Ident ? 4 : 2;
                if (Kind(to + 1) == Tok.RParen) to++;
            }
            string n = _names.Name(sym);
            Report(Warn.UseAfterMove, new Diagnostic(PosOf(use), $"'{n}' is used after it was moved from").Labelled("used here after the move")
                .Second(PosOf(from), SpanOf(from, to), "moved from here: its value is now unspecified").Helped($"give '{n}' a new value before using it again, or pass a copy instead of std::move"));
        }
    }

    /// <summary>The end of the statement when it runs once and in full whenever its block does; else -1.</summary>
    private int MovedSurely(int at, int end)
    {
        int s = at, sym = _t[at].Sym;
        for (int d = 0; s > 0; s--)
        {
            Tok k = _t[s - 1].Kind;
            if (k is Tok.RParen or Tok.RBracket) d++;
            if (k is Tok.LParen or Tok.LBracket && --d < 0)
            {
                if (k == Tok.LBracket || (s >= 2 && KwAt(s - 2) is Kw.If or Kw.While or Kw.For or Kw.Switch)) return -1;
                d = 0;
            }
            if (d <= 0 && k is Tok.Semi or Tok.LBrace or Tok.RBrace) break;
        }
        if (KwAt(s) is Kw.Else or Kw.Do or Kw.Case or Kw.Default or Kw.Return || Kind(s - 1) == Tok.RParen) return -1;
        for (int k = at, opened = 0; k > 1; k--)
        {
            Tok t = _t[k - 1].Kind;
            if (t is Tok.Semi or Tok.LBrace or Tok.RBrace) break;
            if (Closes(t)) opened++;
            else if (Opens(t) && opened > 0) opened--;
            else if (t == Tok.LParen && Named(k - 2, "try_emplace")) return -1;
        }
        int e = at;
        for (int d = 0; e < end; e++)
        {
            Tok k = _t[e].Kind;
            if (k is Tok.LParen or Tok.LBracket) d++;
            if (k is Tok.RParen or Tok.RBracket) d--;
            if (d <= 0 && k == Tok.Semi) break;
            if (k is Tok.LBrace or Tok.RBrace) return -1;
        }
        for (int k = s; k < e; k++)
        {
            if (_t[k].Kind is Tok.Question or Tok.AndAnd or Tok.OrOr || KwAt(k) is Kw.For or Kw.If or Kw.While or Kw.CoAwait or Kw.CoYield or Kw.Throw) return -1;
            if (k != at && _t[k].Kind == Tok.Ident && _t[k].Sym == sym && Kind(k + 1) == Tok.Assign && !IsMember(Kind(k - 1))) return -1;
        }
        return e;
    }

    private static readonly string[] MayRefill = ["getline", "swap", "move", "exchange", "addressof", "read", "scanf", "sscanf", "fscanf", "from_chars", "tie", "forward", "get"];

    /// <summary>The first use of a name after a token, when no way around it and nothing that gives it a value is seen.</summary>
    private int UseAfter(int sym, int from, int end)
    {
        bool last = false;
        for (int k = from, d = 0; k < end; k++)
        {
            Tok t = _t[k].Kind;
            if (last && t == Tok.Semi) return -1;
            Kw w = KwAt(k);
            if (w is Kw.Return or Kw.Throw or Kw.CoReturn) { last = true; continue; }
            if (t == Tok.LBrace && (Kind(k - 1) == Tok.RBracket || (Kind(k - 1) == Tok.RParen && Kind(Opener(k - 1) - 1) == Tok.RBracket))) { k = Closer(k); continue; }
            if (t == Tok.LBrace) d++;
            if (t == Tok.RBrace && d-- == 0) return -1;
            if (w is Kw.Goto or Kw.Case or Kw.Default or Kw.Break or Kw.Continue || IsLabel(k)) return -1;
            if (t != Tok.Ident || _t[k].Sym != sym) continue;
            Tok p = Kind(k - 1), n = Kind(k + 1);
            if (p is Tok.Dot or Tok.Arrow or Tok.ColonColon) continue;
            if (n == Tok.Assign || p is Tok.Amp or Tok.Gt or Tok.Star or Tok.AndAnd || (p == Tok.Ident && !(last && KwAt(k - 1) is Kw.Return or Kw.Throw or Kw.CoReturn or Kw.CxxCount))) return -1;
            if (n == Tok.Dot && Kind(k + 2) == Tok.Ident && NameAt(k + 2) is "clear" or "assign" or "reset" or "emplace" or "swap") return -1;
            int q = k + 1;
            while (Kind(q) == Tok.Dot && Kind(q + 1) == Tok.Ident && Kind(q + 2) != Tok.LParen) q += 2;
            Tok nq = Kind(q);
            if ((nq == Tok.Dot && Kind(q + 1) == Tok.Ident && NameAt(q + 1) is "empty" or "size" or "length" or "capacity" or "has_value" or "get_allocator") || nq is Tok.EqEq or Tok.Ne or Tok.Question || p == Tok.Bang) return -1;
            if (p is Tok.LParen or Tok.Comma && n is Tok.Comma or Tok.RParen)
            {
                int o = Around(k);
                if (o < 1 || _t[o].Kind != Tok.LParen || Kind(o - 1) != Tok.Ident || KwAt(o - 1) is not (Kw.CxxCount or Kw.This or Kw.New or Kw.Delete or Kw.Throw) || Array.IndexOf(MayRefill, NameAt(o - 1)) >= 0) return -1;
            }
            return k;
        }
        return -1;
    }

    /// <summary>Whether a function that takes T&amp;&amp; surely leaves the argument as it was.</summary>
    private bool KeepsParam(Func f, int i)
    {
        if (f.Ty.Params[i].Kind != TypeKind.RRef) return true;
        FuncInfo x = f.X!;
        if (f.Runtime || !IsUser(f)) return _names.Name(x.Name) == "forward_as_tuple";
        if (x.Virtual || x.Defaulted || x.Synth != Synth.None) return false;
        Src body = x.Body.Has ? x.Body : _readBodies.GetValueOrDefault(f);
        int j = i + f.Params.Count - f.Ty.Params.Length;
        if (!body.Has || (uint)j >= (uint)f.Params.Count) return false;
        Token[] t = _t;
        _t = body.T!;
        bool moves = BodyMoves(body.I, _names.Intern(f.Params[j].Name));
        _t = t;
        return !moves;
    }

    private bool IsUser(Func f) => (f.X!.Body.Has ? f.X.Body : _readBodies.GetValueOrDefault(f)) is { Has: true } b ? !ReferenceEquals(b.T, _libTokens) : f.X.Cls is { } c && Info(c).User;

    /// <summary>Whether a body, or the initializers before it, may change what the name means; at ':' or '{'.</summary>
    private bool BodyMoves(int from, int sym)
    {
        int body = from;
        if (Kind(from) == Tok.Colon) for (body = from + 1; Kind(body) != Tok.Eof && !(Kind(body) == Tok.LBrace && Kind(body - 1) is Tok.RParen or Tok.RBrace);) body = TopNext(body);
        if (Kind(body) != Tok.LBrace) return true;
        int end = Closer(body);
        for (int k = from + 1; k < end; k++)
        {
            if (_t[k].Kind != Tok.Ident || _t[k].Sym != sym) continue;
            Tok p = Kind(k - 1), n = Kind(k + 1);
            if (p is Tok.Dot or Tok.Arrow or Tok.ColonColon || (p == Tok.RParen && KwAt(k - 2) == Kw.Void && Kind(k - 3) == Tok.LParen)) continue;
            bool safe = n is Tok.Dot or Tok.Arrow or Tok.LBracket or Tok.EqEq or Tok.Ne or Tok.Lt or Tok.Gt or Tok.Le or Tok.Ge || p is Tok.Shl or Tok.EqEq or Tok.Ne or Tok.Lt or Tok.Le or Tok.Ge or Tok.Bang;
            if (!safe || p is Tok.Assign or Tok.Colon or Tok.RParen) return true;
            for (int j = k - 1; j >= from; j--)
            {
                Tok t = _t[j].Kind;
                if (t is Tok.Semi or Tok.LBrace or Tok.RBrace) break;
                if (Closes(t)) { if ((j = Opener(j)) < from) break; }
                else if (t == Tok.LParen && (Kind(j - 1) == Tok.Gt || (Kind(j - 1) == Tok.Ident && NameAt(j - 1) is "move" or "forward" or "exchange" or "move_if_noexcept"))) return true;
            }
        }
        return false;
    }

    /// <summary>std::visit([](auto&amp;&amp; v) { ... }, std::move(x)) whose lambda only looks.</summary>
    private bool KeptByVisitor(int at)
    {
        int q = at - 2;
        for (int d = 0; q > 1; q--)
        {
            Tok t = _t[q - 1].Kind;
            if (t == Tok.Semi && d == 0) break;
            if (Closes(t)) d++;
            if (Opens(t) && d-- == 0) break;
        }
        if (q <= 1 || Kind(q - 1) != Tok.LParen || !Named(q - 2, "visit") || Kind(q) != Tok.LBracket) return false;
        int k = Closer(q) + 1;
        if (Kind(k) != Tok.LParen) return false;
        var names = new List<int>();
        bool r = false;
        for (int d = 0; Kind(++k) != Tok.Eof;)
        {
            Tok t = _t[k].Kind;
            if (d == 0 && t is Tok.Comma or Tok.RParen)
            {
                if (!r || Kind(k - 1) != Tok.Ident) return false;
                names.Add(_t[k - 1].Sym);
                r = false;
                if (t == Tok.RParen) break;
                continue;
            }
            if (Opens(t)) d++;
            if (Closes(t)) d--;
            if (d == 0) { r |= t is Tok.Amp or Tok.AndAnd; if (t is Tok.Assign or Tok.Ellipsis) return false; }
        }
        while (Kind(++k) != Tok.LBrace) if (Kind(k) is Tok.Semi or Tok.LParen or Tok.Eof) return false;
        return names.Count > 0 && !names.Exists(s => BodyMoves(k, s));
    }

    // ---- iterators and references into vectors ----

    private static bool Reallocates(string m) => m is "push_back" or "emplace_back" or "insert" or "emplace" or "resize" or "reserve" or "clear" or "assign" or "shrink_to_fit" or "append_range" or "insert_range";

    /// <summary>A name that is a vector here, or a reference or pointer to one.</summary>
    private void NoteVectorView(int at, int name, int from, bool loop, bool isRef)
    {
        if (_fn == null || Find(_t[at].Sym) is not { Kind: SK.Var, V: { Global: false } v } || !IsVector(Bared(v.X?.Declared ?? v.Ty)) || _views.Exists(w => w.VecAt == at)) return;
        _views.Add((name, _t[at].Sym, at, from, loop, isRef));
    }

    /// <summary>it = v.begin(), r = v[i], p = &amp;v.back().</summary>
    private void IteratorDecl(CType t, int name, int from)
    {
        int k = from, end = _i;
        bool addr = Kind(k) == Tok.Amp;
        if (addr) k++;
        if (!PlainNameX(k)) return;
        int vec = k++;
        bool iter = false, elem = false;
        if (Kind(k) == Tok.Dot && Kind(k + 1) == Tok.Ident && Kind(k + 2) == Tok.LParen && Kind(k + 3) == Tok.RParen && k + 4 == end)
        {
            string m = NameAt(k + 1);
            iter = !addr && m is "begin" or "end" or "cbegin" or "cend" or "rbegin" or "rend" or "crbegin" or "crend" or "data";
            elem = m is "front" or "back";
        }
        else elem = Kind(k) == Tok.LBracket && Closer(k) + 1 == end;
        if (!iter && !(elem && (addr ? t.IsPtr : IsRef(t)))) return;
        int q = from;
        while (q > 0 && q + 16 > from && _t[q - 1].Kind is not (Tok.Semi or Tok.LBrace or Tok.RBrace or Tok.LParen)) q--;
        if (iter && Kind(q - 1) == Tok.LParen && KwAt(q - 2) == Kw.For) NoteVectorView(vec, name, Closer(q - 1) + 1, true, false);
        else NoteVectorView(vec, name, end, false, elem && !addr);
    }

    private bool Modifies(int k, int vec) => _t[k].Kind == Tok.Ident && _t[k].Sym == vec && Kind(k + 1) == Tok.Dot && Kind(k + 2) == Tok.Ident && Kind(k + 3) == Tok.LParen
        && Kind(k - 1) is not (Tok.Dot or Tok.Arrow or Tok.ColonColon) && Reallocates(NameAt(k + 2));

    private void ViewWarnings(int open, int end)
    {
        foreach (var c in _views)
        {
            string v = _names.Name(c.Vec), r = c.Ref == 0 ? "" : _names.Name(c.Ref);
            if (c.Ref == 0 || c.Loop) { LoopedVector(c.Ref, c.Vec, c.VecAt, c.From, c.Loop, end, v, r); continue; }
            bool reserved = false;
            for (int k = open + 1; k < c.VecAt && !reserved; k++) reserved = _t[k].Kind == Tok.Ident && _t[k].Sym == c.Vec && !IsMember(Kind(k - 1)) && Kind(k + 1) == Tok.Dot && Named(k + 2, "reserve");
            if (reserved || !UsedAfterChange(c, end, out int mod, out int use)) continue;
            bool cleared = NameAt(mod + 2) == "clear";
            Report(Warn.IteratorInvalidation, new Diagnostic(PosOf(use), cleared ? $"'{r}' is used after '{v}' was cleared" : $"'{r}' is used after '{v}' may have reallocated").Labelled($"'{r}' may be dangling here")
                .Second(PosOf(c.VecAt), SpanOf(c.VecAt, LastOfExpr(c.VecAt)), $"'{r}' points into '{v}' from here")
                .Second(PosOf(mod), SpanOf(mod, mod + 2), cleared ? $"destroys the elements of '{v}'" : $"may move the elements of '{v}' to new storage")
                .Helped($"use an index instead, or take '{r}' again after the call"));
        }
    }

    private bool UsedAfterChange((int Ref, int Vec, int VecAt, int From, bool Loop, bool IsRef) c, int end, out int mod, out int use)
    {
        mod = use = -1;
        int d = 0;
        for (int k = c.From; k < end; k++)
        {
            Tok t = _t[k].Kind;
            if (t == Tok.LBrace) d++;
            if (t == Tok.RBrace && --d < 0) return false;
            if ((d == 0 && IsJump(k)) || IsLabel(k)) return false;
            if (t != Tok.Ident) continue;
            if (_t[k].Sym == c.Ref)
            {
                Tok p = Kind(k - 1);
                if (p is Tok.Dot or Tok.Arrow or Tok.ColonColon) continue;
                if ((Kind(k + 1) == Tok.Assign && !c.IsRef) || p is Tok.Amp or Tok.Ident) return false;
                if (mod >= 0) { use = k; return true; }
            }
            else if (mod < 0 && d == 0 && Modifies(k, c.Vec))
            {
                mod = k;
                for (int pd = 0; k + 1 < end; k++)
                {
                    Tok n = _t[k + 1].Kind;
                    if (n == Tok.LParen) pd++;
                    if (n == Tok.RParen) pd--;
                    if ((pd == 0 && n == Tok.Semi) || n is Tok.LBrace or Tok.RBrace) break;
                }
                // The other branch does not see the change.
                for (int n = k + 1; Kind(n) is Tok.Semi or Tok.RBrace && KwAt(n + 1) == Kw.Else;)
                {
                    int b = n + 2;
                    for (int pd = 0, bd = 0; b < end; b++)
                    {
                        Tok x = _t[b].Kind;
                        if (x is Tok.LParen) pd++; else if (x is Tok.RParen) pd--; else if (x is Tok.LBrace) bd++; else if (x is Tok.RBrace) bd--;
                        if (pd == 0 && bd == 0 && x is Tok.Semi or Tok.RBrace) break;
                    }
                    if (b >= end) break;
                    n = k = b;
                }
            }
            else if (_t[k].Sym == c.Vec && Kind(k + 1) == Tok.Assign) return false;
        }
        return false;
    }

    private void LoopedVector(int name, int vec, int vecAt, int from, bool loop, int end, string v, string r)
    {
        int stop = from;
        if (Kind(from) == Tok.LBrace) stop = Math.Min(Closer(from), end);
        else
            for (int d = 0; stop < end; stop++)
            {
                Tok t = _t[stop].Kind;
                if (Opens(t)) d++;
                else if (t is Tok.RParen or Tok.RBracket) d--;
                else if ((t == Tok.RBrace && (d <= 0 || (--d == 0 && KwAt(stop + 1) != Kw.Else))) || (t == Tok.Semi && d == 0)) break;
            }
        for (int k = from; k < stop; k++)
        {
            if (KwAt(k) == Kw.For || (_t[k].Kind == Tok.LBracket && Kind(k + 1) != Tok.RBracket && Kind(k - 1) is not (Tok.Ident or Tok.RBracket or Tok.RParen))) return;
            if (_t[k].Kind == Tok.Ident && _t[k].Sym == vec && k > from && Kind(k - 1) is Tok.Ident or Tok.Gt && Kind(k + 1) is not (Tok.Dot or Tok.Arrow or Tok.LBracket)) return;
            if (!Modifies(k, vec) || (Kind(k - 1) == Tok.Assign && Kind(k - 2) == Tok.Ident && _t[k - 2].Sym == name)) continue;
            int semi = k;
            for (int d = 0; semi < stop; semi++)
            {
                if (_t[semi].Kind == Tok.LParen) d++; else if (_t[semi].Kind == Tok.RParen) d--;
                if (d == 0 && _t[semi].Kind == Tok.Semi) break;
            }
            int q = semi + 1;
            for (int j = q, depth = 0; j < stop; j++)
            {
                Tok t = _t[j].Kind;
                if (Opens(t)) depth++;
                else if (t is Tok.RParen or Tok.RBracket && depth > 0) depth--;
                else if (t == Tok.RBrace && depth-- == 0) break;
                else if (depth != 0) continue;
                else if (KwAt(j) is Kw.If or Kw.While or Kw.For or Kw.Switch or Kw.Do or Kw.Case or Kw.Default) break;
                else if (IsJump(j)) return;
            }
            while (q < stop && _t[q].Kind == Tok.RBrace) q++;
            if (q < stop && IsJump(q)) return;
            string m = NameAt(k + 2);
            int len = SpanOf(vecAt, LastOfExpr(vecAt));
            Report(Warn.IteratorInvalidation, loop
                ? Marked(k, k + 2, $"'{v}.{m}' inside a loop iterating over '{v}'").Labelled($"may reallocate '{v}' and invalidate '{r}'").Second(PosOf(vecAt), len, $"the loop walks '{v}' with the iterator '{r}'")
                    .Helped("loop over indices instead, or append after the loop")
                : Marked(k, k + 2, $"'{v}.{m}' inside a range-for over '{v}'").Labelled($"may reallocate '{v}' while the loop iterates over it").Second(PosOf(vecAt), len, $"the range-for holds iterators into '{v}' for the whole loop")
                    .Helped($"loop over indices instead ('for (size_t i = 0; i < {v}.size(); ++i)'), or append after the loop"));
            return;
        }
    }

    // ---- results nobody looks at ----

    /// <summary>A discarded call of a function of the user's that says in its result whether it worked.</summary>
    private bool Unchecked(Func f, int from)
    {
        if (f.X is not { Ctor: false, Conv: false } x || !Warns(Warn.UncheckedResult) || f.Ty.Base is not { } t || !IsClass(t) || !IsUser(f)) return false;
        string name = _names.Name(x.Name);
        if (name.Contains("operator", StringComparison.Ordinal) || (x.Cls != null && Info(x.Cls).Lambda) || Info(t).User) return false;
        string what = BareName(Info(t));
        if (what is not ("expected" or "optional" or "error_code")) return false;
        string call = TextOf(from, _i - 1, 48);
        if (call.Length == 0) call = name + "(...)";
        Report(Warn.UncheckedResult, Marked(from, _i - 1, $"the std::{what} returned by '{name}' is discarded").Labelled(what == "optional" ? "a missing value here would go unnoticed" : "an error here would go unnoticed")
            .Helped(what == "error_code" ? $"check it: 'if (auto ec = {call}) ...', or discard it explicitly: '(void){call};'" : $"check it: 'if (auto r = {call}; !r) ...', or discard it explicitly: '(void){call};'"));
        return true;
    }

    // ---- guards without a name ----

    private static bool IsGuardCtor(Func m, CType t) => Array.Exists(m.Ty.Params, p => p.Kind == TypeKind.Ref && (CvOf(p.Base!) & Quals.Const) == 0 && p.Base!.Struct != t.Struct);

    /// <summary>Guard(x); is gone before it guards anything.</summary>
    private void UnusedGuard(Expr e, int from)
    {
        CType t = e.Ty.Unq;
        if (!IsClass(t) || !Warns(Warn.UnusedRaii) || Info(t) is { TrivialDtor: true } || _i < from + 3) return;
        int close = _i - 1, open = Kind(close) is Tok.RParen or Tok.RBrace ? Opener(close) : -1;
        if (open <= from || open + 1 == close) return;
        int last = -1;
        for (int k = from, d = 0; k < open; k++)
        {
            Tok x = _t[k].Kind;
            if (x == Tok.Lt) d++;
            else if (x == Tok.Gt) d--;
            else if (x == Tok.Shr) d -= 2;
            else if (d == 0 && PlainNameX(k)) last = k;
            else if (d == 0 && x != Tok.ColonColon) return;
        }
        if (last < 0 || (NameAt(last) != _names.Name(Info(t).Name) && (Find(_t[last].Sym) is not { Kind: SK.Type or SK.Tag, Ty: { } alias } || alias.Unq.Struct != t.Struct))) return;
        if (!Any(e, x => Callee(x) is { X: { Ctor: true, Cls: { } c } } m && c.Struct == t.Struct && IsGuardCtor(m, t))) return;
        Report(Warn.UnusedRaii, new Diagnostic(PosOf(from), $"temporary '{Shown(t)}' is destroyed at the end of the statement: it guards nothing")
            .Helped("name the object so that it lives to the end of the scope").Fixed(new Edit(EditKind.AfterToken, " " + GuardName(), PosOf(open - 1)), false));
    }

    private Func? _guardFn;
    private int _guards;

    private string GuardName()
    {
        if (_guardFn != _fn) (_guardFn, _guards) = (_fn, 0);
        string n;
        do n = ++_guards == 1 ? "guard" : "guard" + _guards; while (Find(N(n)) != null);
        return n;
    }

    /// <summary>At the '(' of <c>Guard (x);</c>: a new variable x, hiding the one that was meant.</summary>
    private void GuardDeclared(CType t, int from)
    {
        if (_i <= from || !IsClass(t) || Kind(_i + 1) != Tok.Ident || Kind(_i + 2) != Tok.RParen || Kind(_i + 3) != Tok.Semi || Find(_t[_i + 1].Sym) is not { Kind: SK.Var, V: { } old }) return;
        t = t.Unq;
        Complete(t);
        ClassInfo x = Info(t);
        if (x.TrivialDtor || !x.Ctors.Exists(m => IsGuardCtor(m, t))) return;
        bool plain = x.CtorTmpls.Count > 0 || x.Ctors.Exists(m => m.Ty.Params.Length == 0 || m.X!.Defaults is [{ Has: true }, ..]);
        if (plain && !Warns(Warn.UnusedRaii)) return;
        string v = NameAt(_i + 1), shown = Shown(t);
        bool mutex = IsClass(old.Ty) && Shown(old.Ty.Unq).Contains("mutex", StringComparison.Ordinal);
        string message = $"this declares a new variable '{v}', not {(mutex ? $"a lock on the mutex '{v}'" : $"a guard of '{v}'")}";
        if (!plain) throw Err(PosOf(from), message);
        Report(Warn.UnusedRaii, Marked(from, _i + 2, message).Labelled($"declares '{shown} {v}'").Helped($"name the guard so it {(mutex ? "locks" : "guards")} '{v}' until the end of the scope")
            .Fixed(new Edit(EditKind.AfterToken, " " + GuardName(), PosOf(_i - 1)), false));
    }

    // ---- copies of what a destructor frees ----

    private sealed class Resource { public required CType Ty; public required string Verb; public int At, Field; public bool Reported; }

    private readonly Dictionary<StructDef, Resource> _resources = [];

    private static bool OwnCopies(ClassInfo x, int depth = 0)
    {
        if (depth > 8 || x.UserCopy || x.UserMove || x.UserCopyAssign || x.UserMoveAssign) return true;
        if (x.Ctors.Exists(m => m.X!.Synth == Synth.None && m.Ty.Params is [{ } p] && NoRef(p).Struct == x.Ty.Struct)) return true;
        if (!x.User && x.Tmpl != null) return true;
        if (x.Bases.Exists(b => OwnCopies(Info(b.Ty), depth + 1))) return true;
        return x.Ty.Struct!.Fields.Exists(f => IsClass(f.Ty) && !(Info(f.Ty) is { TrivialCopy: true, TrivialDtor: true }) && OwnCopies(Info(f.Ty), depth + 1));
    }

    /// <summary>A class whose destructor gives something back, but that is copied member by member.</summary>
    private void NoteResource(CType cls, ClassInfo x)
    {
        if (x.Dtor is not { X: { Defaulted: false, Body: { Has: true, I: var k } } } || x.Tmpl != null || x.Union || x.Lambda || x.Local || Kind(k) != Tok.LBrace || OwnCopies(x)) return;
        Field? FieldAt(int i)
        {
            if (KwAt(i) == Kw.This && Kind(i + 1) == Tok.Arrow) i += 2;
            return Kind(i) == Tok.Ident ? cls.Struct!.Fields.Find(f => f.Name == _t[i].Sym && (f.Ty.IsPtr || f.Ty.IsInteger)) : null;
        }
        int end = Math.Min(Closer(k), k + 4096);
        for (int i = k + 1; i < end; i++)
        {
            if (_t[i].Kind != Tok.Ident) continue;
            Field? f = null;
            string verb = "";
            int th = KwAt(i) == Kw.This ? 2 : 0;
            if (KwAt(i) == Kw.Delete) (f, verb) = (FieldAt(Kind(i + 1) == Tok.LBracket && Kind(i + 2) == Tok.RBracket ? i + 3 : i + 1), "delete");
            else if (Kind(i + 1) == Tok.LParen && !IsMember(Kind(i - 1)))
            {
                verb = NameAt(i) switch { "free" => "free", "munmap" => "unmap", "close" or "fclose" or "closedir" or "pclose" or "dlclose" => "close", _ => "" };
                if (verb.Length == 0) continue;
                f = Kind(i + 3 + (KwAt(i + 2) == Kw.This ? 2 : 0)) is Tok.RParen or Tok.Comma ? FieldAt(i + 2) : null;
            }
            else if (Kind(i + 1 + th) == Tok.Arrow && Kind(i + 2 + th) == Tok.Ident && NameAt(i + 2 + th) is "release" or "Release" or "destroy" && Kind(i + 3 + th) == Tok.LParen) (f, verb) = (FieldAt(i), "release");
            if (f == null || (verb is "delete" or "release" && !f.Ty.IsPtr)) continue;
            _resources[cls.Struct!] = new Resource { Ty = cls, Verb = verb, At = PosOf(i), Field = f.Name };
            return;
        }
    }

    private static string Past(string verb) => verb is "close" or "delete" or "free" or "release" ? verb + "s" : "unmaps";

    private void ResourceCopied(CType cls, Expr from, int pos, bool construct)
    {
        if (!_resources.TryGetValue(cls.Struct!, out Resource? r) || !Warns(Warn.ResourceCopy) || !from.IsLvalue || from.Ty.Struct != cls.Struct || from.X is { Temp: not null } || _fn?.X?.Cls?.Struct == cls.Struct) return;
        r.Reported = true;
        string c = _names.Name(Info(cls).Name), f = _names.Name(r.Field);
        Report(Warn.ResourceCopy, new Diagnostic(from.Pos != 0 ? from.Pos : pos, $"copying '{c}' would {r.Verb} '{f}' twice").Labelled(construct ? $"this copies '{c}' with the implicit copy constructor" : $"this assigns '{c}' with the implicit copy assignment")
            .Second(r.At, 0, $"'~{c}' {Past(r.Verb)} '{f}': the copy and the original would both do it")
            .Helped($"make '{c}' move-only: '{c}(const {c}&) = delete;' and a move constructor that empties the source"));
    }

    private void ResourceClasses()
    {
        if (Engine!.Asked(Warn.ResourceCopy))
            foreach (Resource r in _resources.Values)
            {
                if (r.Reported) continue;
                string c = _names.Name(Info(r.Ty).Name), f = _names.Name(r.Field);
                Report(Warn.ResourceCopy, new Diagnostic(r.At, $"'{c}' {Past(r.Verb)} '{f}' in its destructor but is copyable").Labelled($"a copy would {r.Verb} '{f}' a second time")
                    .Helped($"make it move-only: '{c}(const {c}&) = delete; {c}& operator=(const {c}&) = delete;'"));
            }
        _resources.Clear();
    }
}
