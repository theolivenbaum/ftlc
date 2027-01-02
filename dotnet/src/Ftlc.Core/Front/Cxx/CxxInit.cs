using Ftlc.Support;

namespace Ftlc.Front;

// Initialization: braced lists, aggregates, default and direct initialization, variables, structured bindings.
public sealed partial class Parser
{
    /// <summary>{ a, b, .c = d }</summary>
    private Expr BracedList()
    {
        var l = new Expr(ExprKind.List, ListTy, P);
        Expect(Tok.LBrace);
        bool g = _noGt;
        _noGt = false;
        List<int>? desig = null;
        bool bytes = _bytes;
        _bytes = false;
        var a = new List<Expr>();
        while (K != Tok.RBrace)
        {
            if (K == Tok.Dot && Peek() == Tok.Ident)
            {
                desig ??= [.. Enumerable.Repeat(0, a.Count)];
                Advance();
                desig.Add(Ident());
                if (K == Tok.Assign) { Advance(); a.Add(InitClause()); } else a.Add(BracedList());
            }
            else if (!_lib && IsName && Peek() == Tok.Colon)
            {
                // GNU's old form: { name: value }
                desig ??= [.. Enumerable.Repeat(0, a.Count)];
                desig.Add(Ident());
                Advance();
                a.Add(InitClause());
            }
            else if (K == Tok.LBracket && Peek() == Tok.Num && _t[_i + 2].Kind == Tok.RBracket && _t[_i + 3].Kind == Tok.Assign)
            {
                // GNU's array designators, when they only say where things are anyway.
                Advance();
                if (XConstInt() != a.Count) throw Unsupported(P, "array designators out of order in C++");
                Expect(Tok.RBracket);
                Expect(Tok.Assign);
                a.Add(InitClause());
            }
            else if (K == Tok.EmbedData) EmbedElements(a, bytes);
            else { Element(a, InitClause); if (desig != null) while (desig.Count < a.Count) desig.Add(0); }
            if (!Accept(Tok.Comma)) break;
        }
        Expect(Tok.RBrace);
        _noGt = g;
        l.Args = [.. a];
        if (desig != null) l.X = new ExprInfo { Desig = [.. desig] };
        return l;
    }

    // ---- which conversion a list is ----

    private Ics? ListConv(Expr e, CType to, bool user)
    {
        if (IsRef(to))
        {
            CType r = to.Base!;
            if (e.Args.Length == 1 && e.X?.Desig == null && e.Args[0].Kind is not (ExprKind.List or ExprKind.Ovl) && Related(r, e.Args[0].Ty, out _) && RefConv(e.Args[0], to, false) is { } one) return one;
            if (to.Kind == TypeKind.Ref && (CvOf(r) & Quals.Const) == 0) return null;
            Ics? c = ListConv(e, r.Kind == TypeKind.Array ? r : r.Unq, user);
            if (c == null) return null;
            return new Ics { Ref = true, RRef = to.Kind == TypeKind.RRef, FromRvalue = true, Rank = c.Rank, From = c.From, To = c.To, User = c.User, ByCtor = c.ByCtor, Second = c.Second, Ambiguous = c.Ambiguous, ToInitList = c.ToInitList, ArrayList = c.ArrayList, Elems = c.Elems };
        }
        CType t = to.Unq;
        if (t.Kind == TypeKind.Array)
        {
            CType el = t.Base!;
            if (e.Args.Length == 1 && IsStrFor(e.Args[0], t)) return new Ics { From = t, To = t };
            if (t.Count >= 0 && e.Args.Length > t.Count) return null;
            Ics? worst = Worst(e.Args, el, user);
            if (worst == null) return null;
            return new Ics { Rank = worst.Rank, From = t, To = t, ArrayList = true, Elems = t.Count >= 0 ? t.Count : e.Args.Length, User = worst.User, ByCtor = worst.ByCtor, Second = worst.Second };
        }
        if (IsClass(t))
        {
            Complete(t, soft: true);
            ClassInfo x = Info(t);
            if (!x.Laid) return null;
            if (e.X?.Desig == null && e.Args.Length == 1 && e.Args[0].Kind is not (ExprKind.List or ExprKind.Ovl) && IsClass(e.Args[0].Ty) && (e.Args[0].Ty.Struct == t.Struct || DerivedFrom(e.Args[0].Ty, t))) return Implicit(e.Args[0], t, user);
            if (IsInitList(t, out CType el))
            {
                Ics? w = Worst(e.Args, el, user);
                return w == null ? null : new Ics { Rank = w.Rank, From = t, To = t, ToInitList = true, User = w.User, ByCtor = w.ByCtor, Second = w.Second };
            }
            if (!user || _convDepth > 12) return null;
            if (x.Aggregate && !x.UserCtor) return CanAggregate(t, e) ? new Ics { Rank = 3, From = ListTy, To = t, ByCtor = true, User = x.Ctors[0] } : null;
            if (e.X?.Desig != null) return null;
            _convDepth++;
            try
            {
                Func? f = ListCtor(t, e, e.Pos, out bool amb, out _);
                return f == null && !amb ? null : new Ics { Rank = 3, From = ListTy, To = t, ByCtor = true, User = f, Ambiguous = amb };
            }
            finally { _convDepth--; }
        }
        if (e.X?.Desig != null) return null;
        if (e.Args.Length == 0) return new Ics { From = t, To = t };
        if (e.Args.Length > 1) return null;
        return e.Args[0].Kind == ExprKind.List ? null : Implicit(e.Args[0], t, user);
    }

    private Ics? Worst(Expr[] a, CType el, bool user)
    {
        var w = new Ics { From = el, To = el };
        foreach (Expr x in a)
        {
            Ics? c = Implicit(x, el, user);
            if (c == null) return null;
            if (c.Rank > w.Rank) w = c;
        }
        return w;
    }

    private bool CanAggregate(CType t, Expr l)
    {
        if (l.X?.Desig is { } d) foreach (int n in d) if (n != 0 && MemberOf(t, n) is not { Kind: SK.Field }) return false;
        if (l.Args.Length == 0) return true;
        // Whether every element finds a member: tried without keeping anything.
        _sfinae++;
        int lives = _lives;
        _unevaluated++;
        Var v = new() { Name = "", Ty = t };
        try { AggregateAt(t, new Expr(ExprKind.Var, t, l.Pos) { V = v }, CopyList(l), l.Pos); return true; }
        catch (CompileError e) when (!e.Fatal) { return false; }
        finally { _sfinae--; _unevaluated--; _lives = lives; }
    }

    /// <summary>A list whose elements may be used again.</summary>
    private Expr CopyList(Expr l)
    {
        if (l.Kind != ExprKind.List) return Again(l);
        return new Expr(ExprKind.List, ListTy, l.Pos) { X = l.X, Args = [.. l.Args.Select(CopyList)] };
    }

    /// <summary>A copy to try something with: what it does to the tree does not count.</summary>
    private static Expr Again(Expr e)
    {
        if (e.Kind is ExprKind.Int or ExprKind.Float or ExprKind.Str) return CopyLvalue(e, e.Pos);
        if (e.Kind == ExprKind.Ovl) return e;
        if (e.Kind == ExprKind.Obj) return new Expr(ExprKind.Obj, e.Ty, e.Pos) { V = new Var { Name = "", Ty = e.Ty }, B = e.B, A = e.A };
        return new Expr(e.Kind, e.Ty, e.Pos)
        {
            A = e.A, B = e.B, C = e.C, V = e.V, Fn = e.Fn, Fld = e.Fld, I = e.I, Hi = e.Hi, F = e.F, L = e.L, XVal = e.XVal, Op = e.Op, Name = e.Name, X = e.X, Calc = e.Calc, Label = e.Label, Args = e.Args, Body = e.Body, Items = e.Items,
            Post = e.Post, Throws = e.Throws,
        };
    }

    /// <summary>The constructor that a list chooses: first those that take an initializer_list, then all.</summary>
    private Func? ListCtor(CType t, Expr l, int pos, out bool ambiguous, out bool asList)
    {
        ClassInfo x = Info(t);
        asList = false;
        ambiguous = false;
        if (!(l.Args.Length == 0 && DefaultCtor(t) != null))
        {
            var fns = x.Ctors.FindAll(f => f.Ty.Params.Length > 0 && IsInitList(NoRef(f.Ty.Params[0]), out _) && (f.Ty.Params.Length == 1 || HasDefaultAt(f, 1)));
            List<Template> tm = x.CtorTmpls.FindAll(m => m.ParamPats.Length > 0 && NoRef(m.ParamPats[0]) is { } p && ((p.Kind == TypeKind.TInst && p.X!.Tmpl == InitListTemplate()) || IsInitList(p, out _)));
            if (fns.Count + tm.Count > 0)
            {
                Cand? c = Resolve(fns, tm, [l], null, null, pos, new ResolveOptions { Class = t }, out ambiguous);
                if (c != null) { asList = true; return c.F; }
                if (ambiguous) return null;
            }
        }
        Cand? d = Resolve(x.Ctors, x.CtorTmpls, [.. l.Args], null, null, pos, new ResolveOptions { Class = t, ListCtor = true }, out ambiguous);
        return d?.F;
    }

    // ---- the code ----

    private void CheckNarrow(Expr e, CType to, int pos)
    {
        if (!Narrows(e, to)) return;
        throw Err(pos, $"narrowing conversion of '{TypeText(e.Ty)}' to '{TypeText(to)}'");
    }

    private bool Narrows(Expr e, CType to)
    {
        if (e.Kind is ExprKind.List or ExprKind.Ovl) return false;
        CType f = e.Ty.Unq, t = to.Unq;
        if (t.Kind == TypeKind.Bool && (f.IsPtr || f.Kind == TypeKind.MemPtr)) return true;
        if (!f.IsArith || !t.IsArith || f.Kind == TypeKind.Complex || t.Kind == TypeKind.Complex || t.Enum != null) return false;
        if (f.IsFloat && t.IsInteger) return true;
        bool Constant(out Const c) { c = default; return ConstEval(XRvalue(Again(e)), out c) && !c.IsAddress; }
        if (f.IsFloat)
        {
            if (f.Kind <= t.Kind) return false;
            if (!Constant(out Const c)) return true;
            return f.Kind == TypeKind.Double && t.Kind == TypeKind.Float && !double.IsInfinity(c.F) && double.IsInfinity((float)c.F);
        }
        if (t.IsFloat)
        {
            if (!Constant(out Const c)) return true;
            double d = f.IsUnsigned ? (ulong)c.I : c.I;
            if (t.Kind == TypeKind.Float) d = (float)d;
            return t.Kind != TypeKind.LDouble && (f.IsUnsigned ? d >= 18446744073709551616.0 || (ulong)d != (ulong)c.I : d >= 9223372036854775808.0 || (long)d != c.I);
        }
        long fs = IsBits(e) ? 0 : f.Size;
        int fb = IsBits(e) ? e.Fld!.BitWidth : (int)fs * 8, tb = (int)t.Size * 8;
        if (f.Kind == TypeKind.Bool) return false;
        if (t.Kind != TypeKind.Bool && (f.IsUnsigned == t.IsUnsigned ? fb <= tb : f.IsUnsigned && fb < tb)) return false;
        if (!Constant(out Const k)) return true;
        if (t.Kind == TypeKind.Bool) return k.I is not (0 or 1);
        if (f.Is128 || t.Is128) return t.IsUnsigned && !f.IsUnsigned && k.Hi < 0;
        return Wrap(k.I, AsInt(t)) != k.I || (f.IsUnsigned != t.IsUnsigned && k.I < 0);
    }

    private static CType AsInt(CType t) => t.Kind switch { TypeKind.WChar => CType.Int, TypeKind.Char32 => CType.UInt, TypeKind.Char16 => CType.UShort, TypeKind.Char8 => CType.UChar, _ => t };

    /// <summary>A prvalue of type <paramref name="t"/> from a braced list.</summary>
    private Expr ListInit(CType t, Expr l, int pos, bool direct)
    {
        direct |= l.X is { Direct: true };
        if (IsRef(t)) return BindRef(l, t, pos, direct);
        if (t.Kind == TypeKind.Array) return ArrayTemp(t.Count < 0 ? SizedBy(t, l, pos) : t, l, pos);
        t = t.Unq;
        if (!IsClass(t))
        {
            if (IsMany(t)) return ManyInit(t, l, pos);
            if (l.Args.Length == 0) return ZeroOf(t, pos);
            if (l.Args.Length > 1 || l.X?.Desig != null) throw Err(pos, $"scalar object requires one element in initializer of type '{TypeText(t)}'");
            Expr one = l.Args[0];
            if (one.Kind == ExprKind.List) { if (one.Args.Length == 0) return ZeroOf(t, pos); throw Err(pos, $"braces around scalar initializer for type '{TypeText(t)}'"); }
            if (direct && t.Enum is { Fixed: true } en && one.Ty.IsInteger && !SameType(one.Ty.Unq, t)) { CheckNarrow(one, en.Under, pos); return XCast(ImplicitTo(one, en.Under, pos), t, pos); }
            CheckNarrow(one, t, pos);
            return ParamValue(ImplicitTo(one, t, pos, direct), t);
        }
        Complete(t);
        ClassInfo x = Info(t);
        if (l.X?.Desig == null && l.Args is [{ Kind: not (ExprKind.List or ExprKind.Ovl) } s] && IsClass(s.Ty) && (s.Ty.Struct == t.Struct || (x.Aggregate && !x.UserCtor && DerivedFrom(s.Ty, t))) && !(x.UserCtor && x.Ctors.Exists(f => f.Ty.Params.Length > 0 && IsInitList(NoRef(f.Ty.Params[0]), out CType q) && Implicit(s, q) != null)))
            return ToClass(s, t, pos, true);
        if (IsInitList(t, out CType el)) return MakeInitList(t, el, l, pos);
        if (x.Abstract) throw Err(pos, $"cannot create an object of the abstract type '{TypeText(t)}'");
        if (x.Aggregate && !x.UserCtor) return MakeObj(t, pos, to => AggregateAt(t, to, l, pos));
        if (l.X?.Desig != null) throw Err(pos, $"designated initializers cannot be used with a non-aggregate type '{TypeText(t)}'");
        if (l.Args.Length == 0 && DefaultCtor(t) != null) return ConstructObj(t, [], pos, true);
        Func? g = ListCtor(t, l, pos, out bool amb, out bool asList);
        if (g == null && l.Args is [{ } only] && IsClass(only.Ty) && (amb ? x.Ctors is [{ X.Lib: true }, ..] : direct)) return ConstructObj(t, [only], pos, true);
        Func f = g ?? throw Err(pos, $"{(amb ? "call of overloaded" : "no matching function for call to")} '{TypeText(t)}::{_names.Name(x.Name)}({ArgTexts([.. l.Args])})'{(amb ? " is ambiguous" : "")}");
        if (!direct && IsExplicit(f)) throw Err(pos, $"converting to '{TypeText(t)}' from initializer list would use explicit constructor '{Pretty(f)}'");
        if (!asList) for (int k = 0; k < l.Args.Length && k < f.Ty.Params.Length; k++) if (NoRef(f.Ty.Params[k]) is { IsArith: true } pt && !(IsRef(f.Ty.Params[k]) && SameUnq(pt, l.Args[k].Ty))) CheckNarrow(l.Args[k], pt, l.Args[k].Pos);
        return MakeObj(t, pos, to => CtorCall(f, to, asList ? [l] : [.. l.Args], pos, true));
    }

    /// <summary>An initializer_list with an array behind it: static when its elements are constants.</summary>
    private Expr MakeInitList(CType t, CType el, Expr l, int pos)
    {
        List<Field> fs = t.Struct!.Fields;
        long n = l.Args.Length;
        CType at = CType.ArrayOf(el.With(Quals.Const), n);
        return MakeObj(t, pos, to =>
        {
            Expr F(int k) => new(ExprKind.Member, fs[k].Ty, pos) { A = CopyLvalue(to, pos), Fld = fs[k] };
            Expr Set(int k, Expr v) => new(ExprKind.Assign, fs[k].Ty.Unq, pos) { A = F(k), B = v };
            Expr count = Set(1, IntLit(n, pos, CType.Long));
            if (n == 0) return new Expr(ExprKind.Comma, CType.Void, pos) { A = Set(0, new Expr(ExprKind.Int, fs[0].Ty.Unq, pos)), B = count };
            Expr First(Var v) => new(ExprKind.Cast, fs[0].Ty.Unq, pos) { A = AddrOfVar(v, pos) };
            if (_unevaluated == 0 && _nest < 800 && l.Args.All(a => Plainly(a)) && !IsClass(el))
            {
                Var g = NewStatic(".il", at, pos);
                g.Runtime = false;
                Expr code = AggregateAt(at, new Expr(ExprKind.Var, at, pos) { V = g }, l, pos);
                if (ConstBuild(g, code)) { UseVar(g); return new Expr(ExprKind.Comma, CType.Void, pos) { A = Set(0, First(g)), B = count }; }
                _prog.Globals.Remove(g);
                throw Err(pos, "a constant list");
            }
            Var v = NewTemp(at, pos);
            v.Ty = CType.ArrayOf(el.Unq, n);
            v.X ??= new VarInfo { Kept = true };
            Expr init = AggregateAt(v.Ty, VarRef(v, pos), l, pos);
            if (Destroy(VarRef(v, pos), pos) is { } d) { init = MakeLive(init, d); init.V = v; init.Name = "il"; }
            return new Expr(ExprKind.Comma, CType.Void, pos) { A = init, B = new Expr(ExprKind.Comma, CType.Void, pos) { A = Set(0, First(v)), B = count } };
        });
    }

    private static bool Plainly(Expr e) => e.Kind is ExprKind.Int or ExprKind.Float or ExprKind.LdConst || (e.Kind == ExprKind.List && Array.TrueForAll(e.Args, Plainly)) || (e.Kind == ExprKind.Str);

    private static bool IsCharTy(CType t) => t.Kind is TypeKind.Char or TypeKind.SChar or TypeKind.UChar or TypeKind.WChar or TypeKind.Char8 or TypeKind.Char16 or TypeKind.Char32;

    private static bool IsStrFor(Expr e, CType arr) => e is { Kind: ExprKind.Str, V: { } } && IsCharTy(arr.Base!) && (e.Ty.Base!.Kind == arr.Base!.Kind || (e.Ty.Base.Kind is TypeKind.Char or TypeKind.Char8 && arr.Base.Size == 1));

    /// <summary>T[] with as many elements as the list gives.</summary>
    private CType SizedBy(CType t, Expr l, int pos)
    {
        if (l.Kind == ExprKind.Str) return CType.ArrayOf(t.Base!, l.Ty.Count);
        if (l.Kind != ExprKind.List) throw Err(pos, "an array needs a braced list or a string to initialize it");
        if (l.Args is [{ } one] && IsStrFor(one, t)) return CType.ArrayOf(t.Base!, one.Ty.Count);
        // With inner braces left out elements are shared out among the subobjects.
        CType el = t.Base!;
        if (l.X is not { Paren: true } && (el.Kind == TypeKind.Array || (IsClass(el) && Info(el) is { Aggregate: true, UserCtor: false })) && l.Args.Any(a => a.Kind != ExprKind.List && !(IsClass(el) && Implicit(a, el) != null) && !(el.Kind == TypeKind.Array && IsStrFor(a, el))))
        {
            var c = new Cursor { L = l };
            long n = 0;
            _unevaluated++;
            int lives = _lives;
            try
            {
                var v = new Var { Name = "", Ty = el };
                while (c.I < l.Args.Length) { int was = c.I; FillOne(el, c, new Expr(ExprKind.Var, el, pos) { V = v }, 0, [], pos); if (c.I == was) throw Err(pos, "too many initializers"); n++; }
            }
            finally { _unevaluated--; _lives = lives; }
            return CType.ArrayOf(el, n);
        }
        return CType.ArrayOf(el, l.Args.Sum(a => IsEmbed(a) ? a.Ty.Count : 1));
    }

    private sealed class Cursor
    {
        public Expr L = null!;
        public int I;
        public bool Paren => L.X is { Paren: true };
    }

    /// <summary>Code that initializes the array or aggregate <paramref name="to"/> (an lvalue without side effects) from a list.</summary>
    private Expr AggregateAt(CType t, Expr to, Expr list, int pos)
    {
        var items = new List<InitItem>();
        var c = new Cursor { L = list };
        int lives = _lives;
        if (t.Kind == TypeKind.Array && list.Args is [{ } s] && IsStrFor(s, t)) { StringItem(t, s, 0, items, pos); c.I = 1; }
        else Fill(t, c, to, 0, items, pos);
        if (c.I < list.Args.Length) throw Err(list.Args[c.I].Pos, $"too many initializers for '{TypeText(t)}'");
        Expr r = new(ExprKind.Init, CType.Void, pos) { A = to, Items = items };
        // What was built goes again when something later throws: only until all is there.
        return _lives != lives && items.Exists(i => i.Value.Kind == ExprKind.Live && i.Value.Post) ? new Expr(ExprKind.Guard, CType.Void, pos) { A = r } : r;
    }


    private void StringItem(CType t, Expr s, long off, List<InitItem> items, int pos)
    {
        if (t.Count >= 0 && s.Ty.Count > t.Count + 0 && !(s.Ty.Count == t.Count + 1 && false)) throw Err(pos, $"initializer-string for '{TypeText(t)}' is too long");
        items.Add(new InitItem(off, s.Ty, null, s));
    }

    private bool _flexible;
    private long _flexEnd;

    private void Fill(CType t, Cursor c, Expr to, long off, List<InitItem> items, int pos)
    {
        if (t.Kind == TypeKind.Array)
        {
            CType el = t.Base!;
            // A flexible array member takes what there is.
            long n = t.Count >= 0 ? t.Count : _flexible ? c.L.Args.Length - c.I : throw Err(pos, "an array of unknown size"), k = 0;
            if (t.Count < 0) _flexEnd = Math.Max(_flexEnd, off + n * el.Size);
            for (; k < n && c.I < c.L.Args.Length; k++)
                if (IsEmbed(c.L.Args[c.I]))
                {
                    Expr s = c.L.Args[c.I];
                    if (s.Ty.Count > n - k) break;
                    c.I++;
                    items.Add(new InitItem(off + k, s.Ty, null, s));
                    k += s.Ty.Count - 1;
                }
                else FillOne(el, c, Placeless(el) ? to : ElementAt(to, el, k, pos), off + k * el.Size, items, pos);
            Rest(el, to, k, n, off, items, pos);
            return;
        }
        ClassInfo x = Info(t);
        foreach (BaseInfo b in x.Bases)
        {
            Expr bo = BaseAt(AddrOf(CopyLvalue(to, pos), pos), b.Ty, b.Offset, pos);
            if (c.I < c.L.Args.Length) FillOne(b.Ty, c, bo, off + b.Offset, items, pos);
            else FillNone(b.Ty, bo, off + b.Offset, null, x, to, items, pos);
        }
        bool union = t.Struct!.IsUnion, any = false;
        int[]? desig = c.L.X?.Desig;
        if (union && c.I >= c.L.Args.Length)
        {
            foreach (Field f in t.Struct.Fields) if (f.X!.Init.Has) { FillNone(f.Ty, FieldPlace(to, f, pos), off + f.Offset, f, x, to, items, pos); return; }
            return;
        }
        foreach (Field f in t.Struct.Fields)
        {
            if (f.X is { IsVptr: true }) continue;
            if (f.Name == 0 && f.BitWidth > 0) continue;
            if (f.Name == 0 && !IsClass(f.Ty)) continue;
            bool have = c.I < c.L.Args.Length;
            if (have && desig != null && desig[c.I] != 0)
            {
                int name = desig[c.I];
                bool here = f.Name == name || (f.Name == 0 && IsClass(f.Ty) && MemberOf(f.Ty, name) is { Kind: SK.Field });
                if (!here) have = false;
                else if (f.Name == 0)
                {
                    // Into the anonymous union.
                    Fill(f.Ty, c, FieldPlace(to, f, pos), off + f.Offset, items, pos);
                    if (union) return;
                    continue;
                }
            }
            if (union && !have) { if (desig != null) continue; return; }
            Expr place = Placeless(f.Ty) ? to : FieldPlace(to, f, pos);
            if (have) { any = true; FillOne(f.Ty, c, place, off + f.Offset, items, pos, f); }
            else FillNone(f.Ty, place, off + f.Offset, f, x, to, items, pos);
            if (union) return;
        }
        _ = any;
        if (desig != null && c.I < c.L.Args.Length && desig[c.I] != 0) throw Err(pos, $"designator '.{_names.Name(desig[c.I])}' names no later member of '{TypeText(t)}'");
    }

    /// <summary>What becomes one item of a list: nothing asks for its place as an lvalue. (Tables have many.)</summary>
    private static bool Placeless(CType t) => t.Kind != TypeKind.Array && !IsClass(t);

    /// <summary>The field as an lvalue to initialize: of a reference the pointer.</summary>
    private static Expr FieldPlace(Expr o, Field f, int pos) => IsRef(f.Ty) ? RefField(CopyLvalue(o, pos), f, pos) : new Expr(ExprKind.Member, f.Ty.Unq, pos) { A = CopyLvalue(o, pos), Fld = f };

    private Expr ElementAt(Expr arr, CType el, long k, int pos)
    {
        arr = CopyLvalue(arr, pos);
        Expr p = new(ExprKind.Decay, el.Ptr, pos) { A = arr };
        return new Expr(ExprKind.Deref, el, pos) { A = k == 0 ? p : new Expr(ExprKind.Add, el.Ptr, pos) { A = p, B = IntLit(k * el.Size, pos, CType.Long) } };
    }

    /// <summary>The same with the array's qualifiers, and to be moved from where the array is.</summary>
    private Expr ElementOf(Expr arr, long k, int pos)
    {
        Expr e = ElementAt(arr, AddQ(arr.Ty.Base!, CvOf(arr.Ty)), k, pos);
        e.XVal = !IsLv(arr);
        return e;
    }

    /// <summary>One element or member from the list, which goes on inside it when its own braces are left out.</summary>
    private void FillOne(CType t, Cursor c, Expr to, long off, List<InitItem> items, int pos, Field? bits = null)
    {
        Expr a = c.L.Args[c.I];
        CType u = t.Unq;
        if (t.Kind == TypeKind.Array)
        {
            if (IsStrFor(a, t)) { c.I++; StringItem(t, a, off, items, pos); return; }
            if (a.Kind == ExprKind.List)
            {
                c.I++;
                if (a.Args is [{ } s] && IsStrFor(s, t)) { StringItem(t, s, off, items, pos); return; }
                var inner = new Cursor { L = a };
                Fill(t, inner, to, off, items, pos);
                if (inner.I < a.Args.Length) throw Err(a.Pos, $"too many initializers for '{TypeText(t)}'");
                return;
            }
            if (c.Paren) throw Err(pos, "an array is initialized by a braced list");
            Fill(t, c, to, off, items, pos);
            return;
        }
        if (IsClass(t))
        {
            Complete(t);
            ClassInfo x = Info(t);
            if (a.Kind != ExprKind.List && !c.Paren && x.Aggregate && !x.UserCtor && Implicit(a, u) == null) { FillObject(t, c, to, off, items, pos); return; }
            c.I++;
            if (a.Kind == ExprKind.List && x.Aggregate && !x.UserCtor && !IsInitList(u, out _) && !(a.Args is [{ } one] && one.Kind is not (ExprKind.List or ExprKind.Ovl) && IsClass(one.Ty)))
            {
                var inner = new Cursor { L = a };
                FillObject(t, inner, to, off, items, pos);
                if (inner.I < a.Args.Length) throw Err(a.Pos, $"too many initializers for '{TypeText(t)}'");
                return;
            }
            AddObject(Coerce(a, u, a.Pos), to, off, u, items, pos);
            return;
        }
        c.I++;
        if (IsRef(t))
        {
            Expr p = PtrValue(Coerce(a, t, pos), pos);
            // What it is bound to lives as long as the aggregate.
            if (!c.Paren) foreach (Var tmp in Temps(p)) { if (LiveOf(p, tmp) is { } live) live.Name = "il"; if (tmp.X == null) tmp.X = new VarInfo { Kept = true }; }
            items.Add(new InitItem(off, t.Base!.Ptr, null, p));
            return;
        }
        if (!c.Paren && a.Kind != ExprKind.List) CheckNarrow(a, u, a.Pos);
        items.Add(new InitItem(off, u, bits is { BitWidth: > 0 } ? bits : null, ParamValue(Coerce(a, u, a.Pos), u)));
    }

    /// <summary>An aggregate inside another: one with a destructor is destroyed as a whole when what follows throws.</summary>
    private void FillObject(CType t, Cursor c, Expr to, long off, List<InitItem> items, int pos)
    {
        if (Info(t).TrivialDtor || _unevaluated > 0) { Fill(t, c, to, off, items, pos); return; }
        var own = new List<InitItem>();
        int lives = _lives;
        Fill(t, c, to, 0, own, pos);
        Expr r = new(ExprKind.Init, CType.Void, pos) { A = CopyLvalue(to, pos), Items = own };
        if (_lives != lives && own.Exists(i => i.Value.Kind == ExprKind.Live && i.Value.Post)) r = new Expr(ExprKind.Guard, CType.Void, pos) { A = r };
        if (Destroy(to, pos) is { } d) r = MakeLive(r, d, true);
        items.Add(new InitItem(off, t.Unq, null, r));
    }

    private void AddObject(Expr o, Expr to, long off, CType t, List<InitItem> items, int pos, int since = -1)
    {
        Expr code = BuildInto(o, CopyLvalue(to, pos), pos);
        if (o.Kind != ExprKind.Obj) code = CopyObj(CopyLvalue(to, pos), o, pos);
        if (since >= 0) code = Whole(ToVoid(code, pos), since);
        if (_unevaluated == 0 && Destroy(to, pos) is { } d) code = MakeLive(ToVoid(code, pos), d, true);
        items.Add(new InitItem(off, t, null, ToVoid(code, pos)));
    }

    /// <summary>A member without an initializer in the list: its own, or an empty one.</summary>
    private void FillNone(CType t, Expr to, long off, Field? f, ClassInfo of, Expr self, List<InitItem> items, int pos)
    {
        if (f != null && f.X!.Init.Has)
        {
            Expr a = MemberInit(f, of, self);
            var c = new Cursor { L = new Expr(ExprKind.List, ListTy, pos) { Args = [a], X = new ExprInfo { Paren = a.Kind != ExprKind.List } } };
            FillOne(t, c, to, off, items, pos, f);
            return;
        }
        if (IsRef(t)) throw Err(pos, $"member '{_names.Name(f?.Name ?? 0)}' is an uninitialized reference");
        if (t.Kind == TypeKind.Array) { Rest(t.Base!, to, 0, t.Count, off, items, pos); return; }
        if (!IsClass(t)) { if (f is not { BitWidth: > 0 }) items.Add(new InitItem(off, t.Unq, null, ZeroOf(t.Unq, pos))); return; }
        Complete(t);
        ClassInfo x = Info(t);
        if (x.Aggregate && !x.UserCtor) { FillObject(t, new Cursor { L = new Expr(ExprKind.List, ListTy, pos) }, to, off, items, pos); return; }
        // An array element without an initializer is a full expression of its own.
        int lives = _lives;
        AddObject(ListInit(t.Unq, new Expr(ExprKind.List, ListTy, pos), pos, false), to, off, t.Unq, items, pos, f == null ? lives : -1);
    }

    /// <summary>A default member initializer, read with 'this' being the object.</summary>
    private Expr MemberInit(Field f, ClassInfo of, Expr self)
    {
        Expr p = AddrOf(CopyLvalue(self, P), P);
        return CalledAt(_i > 0 && _t[_i - 1].Kind == Tok.RBrace ? _t[_i - 1].Pos : P, () => At(f.X!.Init, of.Scope, () =>
        {
            Expr? old = _this;
            _this = p.Ty.Base!.Struct == of.Ty.Struct ? p : new Expr(ExprKind.Cast, of.Ty.Ptr, P) { A = p };
            _pat = false;
            if (K == Tok.Assign) { try { return AfterAssign(); } finally { _this = old; } }
            try
            {
                // T m{x}: explicit constructors count.
                Expr l = BracedList();
                (l.X ??= new ExprInfo()).Direct = true;
                return l;
            }
            finally { _this = old; }
        }));
    }

    /// <summary>The elements k..n of an array that the list says nothing about.</summary>
    private void Rest(CType el, Expr arr, long k, long n, long off, List<InitItem> items, int pos)
    {
        if (k >= n) return;
        CType e = el;
        while (e.Kind == TypeKind.Array) e = e.Base!;
        if (!IsClass(e)) return;                       // zeros
        Complete(e);
        ClassInfo x = Info(e);
        if (x is { Aggregate: true, UserCtor: false } && ZeroInit(e)) return;
        if (n - k <= 4 && el.Kind != TypeKind.Array)
        {
            for (; k < n; k++) FillNone(el, ElementAt(arr, el, k, pos), off + k * el.Size, null, x, arr, items, pos);
            return;
        }
        long total = (n - k) * (el.Size / Math.Max(e.Size, 1));
        Expr p = new(ExprKind.Cast, e.Unq.Ptr, pos) { A = AddrOf(ElementAt(arr, el, k, pos), pos) };
        Expr code = ConstructMany(p, IntLit(total, pos, CType.Long), 0, pos, o => BuildInto(ListInit(e.Unq, new Expr(ExprKind.List, ListTy, pos), pos, false), o, pos));
        // They go again when what follows throws.
        if (_unevaluated == 0 && !x.TrivialDtor) code = MakeLive(ToVoid(code, pos), DestroyMany(new Expr(ExprKind.Cast, e.Unq.Ptr, pos) { A = AddrOf(ElementAt(arr, el, k, pos), pos) }, IntLit(total, pos, CType.Long), pos), true);
        items.Add(new InitItem(off + k * el.Size, CType.ArrayOf(el, n - k), null, code));
    }

    /// <summary>Whether {} makes nothing but zeros of it.</summary>
    private bool ZeroInit(CType t)
    {
        if (t.Kind == TypeKind.Array) return ZeroInit(t.Base!);
        if (IsRef(t)) return false;
        if (!IsClass(t)) return true;
        ClassInfo x = Info(t);
        if (!x.TrivialDefault && !(x.Aggregate && !x.UserCtor)) return false;
        if (x.UserCtor && !x.TrivialDefault) return false;
        if (x.HasVptr) return false;
        return x.Bases.TrueForAll(b => ZeroInit(b.Ty)) && t.Struct!.Fields.TrueForAll(f => !f.X!.Init.Has && ZeroInit(f.Ty));
    }

    // ---- variables ----

    /// <summary>An initializer as it is written. Form 0: none, '=', '(' or '{'.</summary>
    private struct Given
    {
        public Tok Form;
        public Expr? E;                 // after '=', or the list
        public List<Expr>? Args;        // between parentheses
        public readonly bool None => E == null && Args == null;
    }

    private Given ReadInit() => ReadInit(null);

    private Given ReadInit(CType? t)
    {
        var g = new Given();
        _bytes = t is { Kind: TypeKind.Array, Base.Kind: TypeKind.Char or TypeKind.SChar or TypeKind.UChar };
        switch (K)
        {
            case Tok.Assign: g.Form = K; Advance(); g.E = InitClause(); break;
            case Tok.LBrace: g.Form = K; g.E = BracedList(); break;
            case Tok.LParen: g.Form = K; Advance(); g.Args = ListOf(Tok.RParen, InitClause); break;
        }
        _bytes = false;
        return g;
    }

    private bool _bytes;                // the list that is read next is for an array of characters

    /// <summary>The bytes of #embed: numbers, or for an array of characters one string without its end.</summary>
    private void EmbedElements(List<Expr> a, bool bytes)
    {
        byte[] data = _names.Bytes(_t[_i].Sym).ToArray();
        if (bytes) { Expr s = MakeString(data, CType.Char, P); s.X = new ExprInfo { Embed = true }; a.Add(s); }
        else foreach (byte b in data) a.Add(IntLit(b, P, CType.Int));
        Advance();
    }

    private static bool IsEmbed(Expr e) => e is { Kind: ExprKind.Str, X.Embed: true };

    /// <summary>The type a declaration means, with its initializer known.</summary>
    private CType Settle(CType t, in Given g, Template? ctad, int pos)
    {
        CType? a = AutoIn(t);
        if (a != null)
        {
            if (a.X!.Tmpl is { } ct || (ct = ctad!) != null)
            {
                List<Expr> args = g.Args ?? (g.E == null ? [] : g.Form == Tok.LBrace || g.E.Kind == ExprKind.List ? [.. g.E.Args] : [g.E]);
                return Replace(t, DeduceClass(ct, args, g.E is { Kind: ExprKind.List }, pos));
            }
            if (g.None) throw Err(pos, $"declaration of a variable with 'auto' has no initializer");
            Expr e = g.E ?? (g.Args!.Count == 1 ? g.Args[0] : throw Err(pos, "'auto' needs one initializer"));
            // auto x{1} is an int.
            if (g.Form == Tok.LBrace) e = e.Args.Length == 1 ? e.Args[0] : throw Err(pos, "direct-list-initialization of 'auto' requires exactly one element");
            return DeduceAuto(t, e, pos);
        }
        if (t.Kind == TypeKind.Array && t.Count < 0 && !t.IsVla && !g.None)
        {
            Expr l = g.E ?? new Expr(ExprKind.List, ListTy, pos) { Args = [.. g.Args!], X = new ExprInfo { Paren = true } };
            return SizedBy(t, l, pos);
        }
        return t;
    }

    /// <summary>The code that initializes <paramref name="to"/>; null when there is nothing to do.</summary>
    private Expr? InitCode(CType t, Expr to, in Given g, int pos, string name)
    {
        if (IsRef(t))
        {
            if (g.None) throw Err(pos, $"'{name}' declared as reference but not initialized");
            Expr r = g.E ?? (g.Args!.Count == 1 ? g.Args[0] : IsClass(t.Base!) && g.Args.Count > 1 ? ConstructObj(t.Base!.Unq, g.Args, pos, true) : throw Err(pos, "a reference takes one initializer"));
            Expr slot = new(ExprKind.Var, t.Base!.Ptr, pos) { V = to.V, Kind = to.Kind, A = to.A, Fld = to.Fld };
            return new Expr(ExprKind.Assign, slot.Ty.Unq, pos) { A = slot, B = PtrValue(Coerce(r, t, pos, g.Form != Tok.Assign), pos) };
        }
        if (g.None) return DefaultInit(t, to, pos);
        if (t.Kind == TypeKind.Array)
        {
            if (g.E is { Kind: ExprKind.Str } s && IsStrFor(s, t)) return AggregateAt(t, to, new Expr(ExprKind.List, ListTy, pos) { Args = [s] }, pos);
            if (g.Args is [{ Kind: ExprKind.Str } ps] && IsStrFor(ps, t)) return AggregateAt(t, to, new Expr(ExprKind.List, ListTy, pos) { Args = [ps] }, pos);
            if (g.E is { Kind: ExprKind.List } l) return AggregateAt(t, to, l, pos);
            if (g.Args is [{ Kind: not (ExprKind.List or ExprKind.Ovl) } whole] && whole.Ty.Kind == TypeKind.Array && !IsLv(whole) && SameUnq(whole.Ty, t)) return new Expr(ExprKind.Assign, t.Unq, pos) { A = to, B = whole };
            if (g.Args != null) return AggregateAt(t, to, new Expr(ExprKind.List, ListTy, pos) { Args = [.. g.Args], X = new ExprInfo { Paren = true } }, pos);
            if (g.E is { Kind: ExprKind.Deref, X.Temp: { } tv, A: { Kind: ExprKind.Comma } } && SameUnq(g.E.Ty, t)) return new Expr(ExprKind.Assign, t.Unq, pos) { A = to, B = g.E };
            throw Err(pos, "array must be initialized with a brace-enclosed initializer");
        }
        if (IsClass(t))
        {
            Complete(t);
            Expr o;
            if (g.Args != null) o = g.Args.Count == 0 ? ConstructObj(t, [], pos, true) : g.Args.Count == 1 && g.Args[0].Kind != ExprKind.List ? Coerce(g.Args[0], t.Unq, pos, true) : ConstructObj(t, g.Args, pos, true);
            else o = Coerce(g.E!, t.Unq, pos, g.Form == Tok.LBrace);
            return o.Kind == ExprKind.Obj ? BuildInto(o, to, pos) : CopyObj(to, o, pos);
        }
        Expr v;
        if (g.Args != null) v = g.Args.Count == 0 ? ZeroOf(t.Unq, pos) : g.Args.Count == 1 ? Coerce(g.Args[0], t.Unq, pos, true) : throw Err(pos, $"too many initializers for '{TypeText(t)}'");
        else v = Coerce(g.E!, t.Unq, pos, g.Form == Tok.LBrace);
        return new Expr(ExprKind.Assign, t.Unq, pos) { A = to, B = ParamValue(v, t.Unq) };
    }

    private Expr? DefaultInit(CType t, Expr to, int pos)
    {
        CType e = t;
        while (e.Kind == TypeKind.Array) e = e.Base!;
        if (!IsClass(e)) return null;
        Complete(e);
        ClassInfo x = Info(e);
        if (x.Abstract && _noAbstract == 0) throw Err(pos, $"cannot declare variable to be of abstract type '{TypeText(e)}'");
        Func d = DefaultCtor(e.Unq) ?? throw Err(pos, $"no matching function for call to '{TypeText(e.Unq)}::{_names.Name(x.Name)}()'");
        if (d.X!.Deleted) throw Err(pos, $"use of deleted function '{Pretty(d)}'");
        CheckAccess(e, d.X.Access, pos, d);
        if (d.X.Synth == Synth.DefaultCtor && x.TrivialDefault) return null;
        if (t.Kind != TypeKind.Array) return CtorCall(d, to, [], pos, true);
        Expr p = new(ExprKind.Cast, e.Unq.Ptr, pos) { A = AddrOf(to, pos) };
        return ConstructMany(p, IntLit(e.Size == 0 ? 0 : t.Size / e.Size, pos, CType.Long), 0, pos, o => CtorCall(d, o, [], pos, true));
    }

    private Expr InitFrom(CType t, Expr e, int pos, bool direct)
    {
        var v = new Var { Name = "", Ty = t };
        return InitCode(t, new Expr(ExprKind.Var, t, pos) { V = v }, new Given { Form = direct ? Tok.LBrace : Tok.Assign, E = e }, pos, "") ?? IntLit(0, pos);
    }

    /// <summary>A full-expression: its temporaries go at its end.</summary>
    private Expr MakeFullOf(Func<Expr> read)
    {
        int l = _lives;
        Expr e = read();
        return Whole(e, l);
    }

    private Expr Whole(Expr e, int since) => _lives == since ? e : new Expr(ExprKind.Full, e.Ty, e.Pos) { A = e };

    private void LocalVar(in XSpec s, XDecl d, CType t, Scope at, Stmt into)
    {
        int pos = d.Pos;
        string name = _names.Name(d.Name);
        bool isAuto = AutoIn(t) != null;
        if (at.Find(d.Name) is { } old && !(old.Kind is SK.Tag or SK.Type && !old.Using && old.Kind == SK.Tag) && name != "_") throw Err(pos, $"redeclaration of '{name}'");
        if (at.Kind == ScopeKind.Block && at.Parent is { Kind: ScopeKind.Params } pp && pp.Find(d.Name) != null) throw Err(pos, $"declaration of '{TypeText(t)} {name}' shadows a parameter");
        var v = new Var { Name = name, Ty = t, Pos = pos, Align = d.A.Align, X = new VarInfo { Owner = _fn } };
        var sym = new Sym { Kind = SK.Var, V = v, User = true };
        if (!isAuto) at.Put(d.Name, sym);
        if (t.IsVla) { at.Put(d.Name, sym); LocalVla(v, t, into, pos); return; }
        int lives = _lives, init = _i;
        Given g = AtLoadInit ? LoadInit(t, _names.Name(d.Name)) : ReadInit(t);
        t = Settle(t, g, s.Ctad, pos);
        if (s.Constexpr) t = AddQ(t, Quals.Const);
        v.Ty = t;
        at.Put(d.Name, sym);
        if (t.Kind == TypeKind.Void) throw Err(pos, $"variable or field '{name}' declared void");
        if (!IsRef(t)) { CType e = t; while (e.Kind == TypeKind.Array) e = e.Base!; if (IsClass(e)) Complete(e); if (!t.IsComplete) throw Err(pos, $"'{TypeText(t)} {name}' has incomplete type"); }
        if (g.None && !IsRef(t) && (CvOf(t) & Quals.Const) != 0 && !IsClass(ElementOf(t))) throw Err(pos, $"uninitialized 'const {name}'");
        AddLocal(v, g, into, pos, lives, s.Constexpr);
        if (d.A.Cleanup is { } cf && into.Items![^1] is { Kind: StmtKind.Decl } st)
        {
            // The attribute's function, and then the destructor.
            Expr c = ToVoid(BuildCall(cf, null, [XRvalue(AddrOf(new Expr(ExprKind.Var, t, pos) { V = v }, pos))], pos), pos);
            st.Drop = st.Drop == null ? c : new Expr(ExprKind.Comma, CType.Void, pos) { A = c, B = st.Drop };
        }
        if (!_warnTokens) return;
        NoteLocal(v, new Declared { Name = d.Name, A = d.A }, !g.None || s.Static);
        NoteView(v, g, init, d.Name);
    }

    private static CType ElementOf(CType t) { while (t.Kind == TypeKind.Array) t = t.Base!; return t; }

    private void LocalVla(Var v, CType t, Stmt into, int pos)
    {
        if (IsClass(ElementOf(t))) throw Unsupported(pos, "a variable-length array of class type yet (C# port)");
        bool zero = false;
        if (K is Tok.Assign or Tok.LBrace)
        {
            Accept(Tok.Assign);
            if (K != Tok.LBrace || Peek() != Tok.RBrace) throw Err(pos, "a variable-length array cannot be initialized");
            Advance(); Advance();
            zero = true;
        }
        if (_state!.Co != null) { HeapVla(v, zero, into, pos); return; }
        _fn!.Locals.Add(v);
        into.HasVla = true;
        _fn.UsesVla = true;
        into.Items!.Add(new Stmt(StmtKind.Decl, pos) { V = v, E = SizeOf(t, pos), Lo = zero ? 1 : 0 });
    }

    /// <summary>The declaration of a local whose type and initializer are known.</summary>
    private void AddLocal(Var v, in Given g, Stmt into, int pos, int lives, bool isConstexpr)
    {
        CType t = v.Ty;
        _fn!.Locals.Add(v);
        Expr? code = InitCode(t, new Expr(ExprKind.Var, t, pos) { V = v }, g, pos, v.Name);
        if (IsRef(t))
        {
            // What a reference is bound to directly lives as long as it does.
            if (code!.B is { } p) foreach (Var tmp in Temps(p)) Extend(p, tmp, into, pos);
            v.X!.Declared = t;
            if (isConstexpr || !HasEffects(code.B!)) Settled(v, code.B!, isConstexpr, pos);
        }
        else
        {
            bool cst = (CvOf(t) & Quals.Const) != 0 && (CvOf(t) & Quals.Volatile) == 0;
            if ((isConstexpr || cst) && (!g.None || (isConstexpr && code != null)))
            {
                if (t.IsScalar && code is { Kind: ExprKind.Assign, B: { } b })
                {
                    if ((isConstexpr || t.IsInteger) && ConstEval(b, out Const c)) { v.X!.Const = ArgValue(new TArg { VTy = t.Unq, C = c }, pos); if (!c.IsAddress) code.B = CopyLvalue(v.X.Const, pos); }
                    else if (isConstexpr && _unevaluated == 0) throw NotConst(pos);
                }
                else if (isConstexpr && _unevaluated == 0)
                {
                    // The object as a constant, once for all calls.
                    Var c = NewStatic(v.Name, t, pos);
                    c.Runtime = false;
                    c.Align = v.Align;
                    c.X = new VarInfo { Constexpr = true };
                    Var was = v;
                    Retarget(code!, was, c);
                    if (!ConstBuild(c, code!)) throw NotConst(pos);
                    v.X!.Alias = new Expr(ExprKind.Var, t, pos) { V = c };
                    UseVar(c);
                    _fn.Locals.Remove(v);
                    return;
                }
            }
            if ((IsClass(t) || t.Kind == TypeKind.Array) && code != null) ExtendLists(code, into, pos);
        }
        var st = new Stmt(StmtKind.Decl, pos) { V = v };
        if (code != null)
        {
            code = Whole(code, lives);
            if (t.IsScalar && !IsRef(t) && code is { Kind: ExprKind.Assign, B: { } b2 }) st.E = b2;
            else st.E = ToVoid(code, pos);
        }
        if (!IsRef(t)) st.Drop = Destroy(new Expr(ExprKind.Var, t.Unq, pos) { V = v }, pos);
        into.Items!.Add(st);
    }

    private const bool _labelsSeen = false;

    /// <summary>A reference that means a known object is that object.</summary>
    private void Settled(Var v, Expr p, bool must, int pos)
    {
        if (ConstEval(p, out Const c) && c.Base is { Global: true } b && c.I == 0 && SameUnq(b.Ty, v.Ty.Base!))
        { v.X!.Const = new Expr(ExprKind.Var, v.Ty.Base!, pos) { V = b }; v.X.RefConst = true; UseVar(b); }
    }

    private static void Retarget(Expr e, Var from, Var to) => Walk(e, x => { if (x.V == from) x.V = to; if (x.V?.Place is { } p) Retarget(p, from, to); });

    private static void Walk(Expr? e, Action<Expr> each)
    {
        if (e == null) return;
        each(e);
        Walk(e.A, each); Walk(e.B, each); Walk(e.C, each);
        foreach (Expr a in e.Args) Walk(a, each);
        if (e.Items != null) foreach (InitItem i in e.Items) Walk(i.Value, each);
        if (e.Body != null) Walk(e.Body, each);
    }

    /// <summary>What belongs to the initializer itself: not what calls in it are given.</summary>
    private static void WalkOwn(Expr? e, Action<Expr> each)
    {
        if (e == null || e.Kind == ExprKind.Call) return;
        each(e);
        WalkOwn(e.A, each); WalkOwn(e.B, each); WalkOwn(e.C, each);
        if (e.Items != null) foreach (InitItem i in e.Items) WalkOwn(i.Value, each);
    }

    private static void Walk(Stmt? s, Action<Expr> each)
    {
        if (s == null) return;
        Walk(s.E, each); Walk(s.Step, each); Walk(s.Drop, each);
        Walk(s.Init, each); Walk(s.Body, each); Walk(s.Else, each);
        if (s.Items != null) foreach (Stmt x in s.Items) Walk(x, each);
    }

    /// <summary>The temporaries that a pointer may point into.</summary>
    private static List<Var> Temps(Expr p)
    {
        var l = new List<Var>();
        void Look(Expr? e)
        {
            switch (e?.Kind)
            {
                case ExprKind.Comma: Look(e.B); break;
                case ExprKind.Cond: Look(e.B); Look(e.C); break;
                case ExprKind.Deref when e.A!.Kind is not (ExprKind.Comma or ExprKind.Cast or ExprKind.Add or ExprKind.AddrOf or ExprKind.Decay or ExprKind.Cond): break;
                case ExprKind.Cast or ExprKind.Decay or ExprKind.Member or ExprKind.Add or ExprKind.Deref: Look(e.A); break;
                case ExprKind.AddrOf: if (e.A is { Kind: ExprKind.Var, V: { Global: false } v }) { if (!l.Contains(v)) l.Add(v); } else Look(e.A); break;
                case ExprKind.Var when e.Ty.Kind == TypeKind.Array && !e.V!.Global: if (!l.Contains(e.V)) l.Add(e.V); break;
            }
        }
        Look(p);
        return l;
    }

    private static Expr? LiveOf(Expr e, Var tmp)
    {
        Expr? live = null;
        Walk(e, x => { if (x.Kind == ExprKind.Live && x.V == tmp && !x.Post) live = x; });
        return live;
    }

    private void Extend(Expr e, Var tmp, Stmt into, int pos)
    {
        if (LiveOf(e, tmp) is { } live) Outlive(live, into, pos);
        // An aggregate or list inside it whose own temporaries it refers to.
        ExtendLists(e, into, pos);
    }

    private void ExtendLists(Expr e, Stmt into, int pos)
    {
        var l = new List<Expr>();
        WalkOwn(e, x => { if (x is { Kind: ExprKind.Live, Post: false, Name: "il" }) l.Add(x); });
        foreach (Expr x in l) Outlive(x, into, pos);
    }

    /// <summary>The cleanup waits for the end of the block instead; it is there before what it cleans, which a flag then tells.</summary>
    private void Outlive(Expr live, Stmt into, int pos)
    {
        Var flag = NewTemp(CType.Int, pos);
        into.Items!.Add(new Stmt(StmtKind.Decl, pos) { V = flag, E = IntLit(0, pos) });
        into.Items.Add(new Stmt(StmtKind.Cleanup, pos) { E = new Expr(ExprKind.Cond, CType.Void, pos) { A = Truth(VarRef(flag, pos)), B = ToVoid(live.B!, pos), C = new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) } } });
        live.Kind = ExprKind.Comma;
        live.B = new Expr(ExprKind.Cast, CType.Void, pos) { A = new Expr(ExprKind.Assign, CType.Int, pos) { A = VarRef(flag, pos), B = IntLit(1, pos) } };
        live.V = null;
        live.Name = "";
    }

    // ---- globals and static locals ----

    private Func? _initFn;                                  // runs the dynamic initializers of this unit
    private readonly List<Stmt> _libInits = [], _inits = [];
    private readonly List<(int Priority, Stmt S)> _early = [];      // init_priority

    private Func InitFn => _initFn ??= MakeInitFn();

    private Func MakeInitFn()
    {
        var f = new Func { Name = "__ftl_init", Ty = CType.Function(CType.Void, [], false, false), Static = true, NoInline = true, X = new FuncInfo { Scope = _global, NoThrowKnown = true } };
        _prog.Funcs.Add(f);
        return f;
    }

    /// <summary>After the declarator of a variable with static storage.</summary>
    private void GlobalInit(Var v, in XSpec s, XDecl d, Stmt? into, Scope at)
    {
        VarInfo x = v.X!;
        x.Scope = _scope;
        x.CtadOf = s.Ctad;
        if (_lib && into == null && x.Tmpl == null)
        {
            // Nothing of the library's is looked at before it is used.
            x.Init = Here;
            x.LazyInit = true;
            while (K is not (Tok.Semi or Tok.Comma or Tok.Eof)) { if (K is Tok.LParen or Tok.LBrace or Tok.LBracket) SkipBalanced(); else if (K == Tok.Lt && OpensAngle(_i)) { _i = SkipAngles(_i) - 1; Advance(); } else Advance(); }
            return;
        }
        v.X!.Priority = Math.Max(s.A.Priority, d.A.Priority);
        InitGlobal(v, into, s.Constexpr || s.Constinit, into != null ? at : null, d.Name);
    }

    /// <summary>Makes sure that a variable's type and value are known when they are used.</summary>
    private void NeedInit(Var v)
    {
        VarInfo x = v.X!;
        if (!x.LazyInit) { if (x.Cls != null && !v.Defined && !x.Initing && _unevaluated == 0) OutsideVar(v); return; }
        if (_unevaluated > 0 && !x.Constexpr && AutoIn(v.Ty) == null && !(v.Ty.Kind == TypeKind.Array && v.Ty.Count < 0)) return;
        x.LazyInit = false;
        x.Initing = true;
        Scope at = x.Scope!;
        if (!x.Init.Has) x.Init = _emptyInit;
        At(x.Init, at, () =>
        {
            Spot p = Save();
            _pat = false; _this = null; _unevaluated = 0; _noGt = false;
            if (ReferenceEquals(_t, _emptyInit.T)) _lib = false;
            byte a = _access;
            InitGlobal(v, null, x.Constexpr, null, 0);
            _access = a;
            return 0;
        });
        x.Initing = false;
        if (x.Cls != null && !x.Inline && !v.Defined) OutsideVar(v);
    }

    private static readonly Src _emptyInit = new([new Token { Kind = Tok.Semi }, new Token { Kind = Tok.Eof }], 0);

    /// <summary>template &lt;class T&gt; int A&lt;T&gt;::n = 1;</summary>
    private void OutsideVar(Var v)
    {
        CType cls = v.X!.Cls!;
        if (v.X.Tmpl != null) return;
        foreach (Outside o in OutsideOf(cls))
        {
            if (o.T.Kind == TK.Class || _names.Name(o.T.Name) != v.Name) continue;
            bool found = At(o.T.Decl, Bind(o.T, o.Args), () =>
            {
                if (!InnerHeads(o) || IsX(Kw.Template)) return false;
                v.Defined = true;
                _pat = false; _fn = null; _state = null; _this = null; _unevaluated = 0;
                XSpec s = MemberSpecs();
                var d = new XDecl { A = s.A };
                CType ty = XDeclarator(s.Ty, d);
                if (v.Ty.Kind == TypeKind.Array && v.Ty.Count < 0) v.Ty = ty;
                InitGlobal(v, null, false, null, 0);
                return true;
            });
            if (found) return;
        }
    }

    private void InitGlobal(Var v, Stmt? into, bool must, Scope? at, int name, Func<Expr>? from = null)
    {
        int pos = v.Pos;
        VarInfo x = v.X!;
        Func? fn = _fn;
        FnState? st = _state;
        Func owner = into != null ? _fn! : InitFn;
        if (into == null) { _fn = owner; _state = _initState ??= new FnState(); _initState.F = owner; }
        int lives = _lives;
        bool lib = _lib;
        Given g = from != null ? new Given { Form = Tok.Assign, E = from() } : AtLoadInit ? LoadInit(v.Ty, v.Name) : ReadInit(v.Ty);
        CType t = from != null ? RefTo(v.Ty, !IsLv(g.E!)) : Settle(v.Ty, g, x.CtadOf, pos);
        if (x.Constexpr) t = AddQ(t, Quals.Const);
        v.Ty = t;
        if (!IsRef(t))
        {
            CType e = ElementOf(t);
            if (IsClass(e)) Complete(e);
            if (!t.IsComplete) throw Err(pos, $"'{TypeText(t)} {v.Name}' has incomplete type");
            if (g.None && (CvOf(t) & Quals.Const) != 0 && !IsClass(e) && !x.Inline && x.Cls == null) throw Err(pos, $"uninitialized 'const {v.Name}'");
        }
        else x.Declared = t;
        (_flexible, _flexEnd) = (true, 0);
        Expr? code;
        try { code = InitCode(t, new Expr(ExprKind.Var, t, pos) { V = v }, g, pos, v.Name); }
        finally { _flexible = false; }
        if (_flexEnd > t.Size) v.Data = new byte[_flexEnd];
        Expr? drop = IsRef(t) ? null : Destroy(new Expr(ExprKind.Var, t.Unq, pos) { V = v }, pos);
        var before = new Stmt(StmtKind.Block, pos) { Items = [] };
        if (code != null)
        {
            if (ConstBuild(v, code)) code = null;
            else if (must) throw NotConst(pos, v.Name);
        }
        if (v.Data != null && (CvOf(t) & (Quals.Const | Quals.Volatile)) == Quals.Const && t.IsScalar && (t.IsInteger || x.Constexpr))
        {
            if (v.Relocs.Count == 0 && !t.IsMemory) { Const c = default; Read(v.Data, AsInt(t.Unq), ref c); x.Const = ArgValue(new TArg { VTy = t.Unq, C = c }, pos); }
        }
        else if (code == null && !g.None && (CvOf(t) & (Quals.Const | Quals.Volatile)) == Quals.Const && t.IsInteger && !t.Is128 && v.Relocs.Count == 0) x.Const = IntLit(0, pos, t.Unq);
        if (IsRef(t) && code == null && v.Relocs is [{ Offset: 0, Target: { } rt, Addend: 0 }] && SameUnq(rt.Ty, t.Base!)) { x.Const = new Expr(ExprKind.Var, t.Base!, pos) { V = rt }; x.RefConst = true; }
        if (code != null || drop != null)
        {
            // What a reference is bound to, and the arrays of lists, live as long as the variable.
            var kept = new HashSet<Var>();
            if (IsRef(t) && code!.B is { } p) kept.UnionWith(Temps(p).Where(q => q.X is null or { Kept: true }));
            WalkOwn(code, e => { if (e is { Kind: ExprKind.Var, V: { Global: false, X.Kept: true } k }) kept.Add(k); });
            foreach (Var tmp in kept) Immortal(code!, tmp);
            if (code != null) before.Items!.Add(new Stmt(StmtKind.Expr, pos) { E = Whole(ToVoid(code, pos), lives) });
            if (drop != null) DropAtExit(v, t, drop, before, pos);
            UseVar(v);
            x.DynInit = true;
            if (into != null)
            {
                into.Items!.Add(v.Tls ? ThreadGuarded(before, v, pos) : Guarded(before, v, pos));
            }
            else if (v.Tls) { TlsInit(v, before, pos); }
            else if (_initOf.TryAdd(before, v) && x.Priority > 0) _early.Add((x.Priority, before));
            else (lib || _lib ? _libInits : _inits).Add(before);
        }
        if (into != null && at != null && name != 0 && at.Find(name) == null) at.Put(name, new Sym { Kind = SK.Var, V = v, User = true });
        if (into == null) { _fn = fn; _state = st; }
    }

    private FnState? _initState;

    /// <summary>The temporary a global reference is bound to is static itself.</summary>
    private void Immortal(Expr code, Var tmp)
    {
        tmp.Global = tmp.Static = tmp.Defined = true;
        (tmp.X ??= new VarInfo()).DynInit = true;
        _fn!.Locals.Remove(tmp);
        AddGlobal(tmp);
        UseVar(tmp);
        Walk(code, x => { if (x.Kind == ExprKind.Live && x.V == tmp) { x.Kind = ExprKind.Comma; x.B = AtExit(tmp, x.B!, x.Pos); } });
    }

    /// <summary>Registers a function that destroys the variable.</summary>
    private Expr AtExit(Var v, Expr drop, int pos)
    {
        var f = new Func { Name = "~" + v.Name, Ty = CType.Function(CType.Void, [], false, false), Pos = pos, Static = true, X = new FuncInfo { Scope = _global, NoThrowKnown = true } };
        f.Body = new Stmt(StmtKind.Block, pos) { Items = [new Stmt(StmtKind.Expr, pos) { E = drop }] };
        Walk(drop, x => { if (x.V is { Global: false } l && _fn!.Locals.Remove(l)) f.Locals.Add(l); });
        _prog.Funcs.Add(f);
        if (!v.Tls)
        {
            Var record = NewStatic("drop", InSpace(_std, N("__ftl_drop"))!.Ty!, pos);
            record.Runtime = false;
            return LibCall("__ftl_drop_at_exit", pos, AddrOfVar(record, pos), FuncPtr(f, pos));
        }
        if (_prog.Runtime.TryGetValue("__ftl_tls_fini", out Func? fini)) fini.Fallback ??= LibFunc("__ftl_tls_run", pos);
        return LibCall("__ftl_tls_atexit", pos, FuncPtr(f, pos));
    }

    private Stmt Guarded(Stmt body, Var v, int pos)
    {
        Var g = NewStatic("guard", CType.Long, pos);
        g.Runtime = false;
        v.X!.Guard = g;
        UseVar(g);
        // Above 0: done. The library's functions see to threads.
        Expr done = new(ExprKind.Gt, CType.Int, pos) { A = new Expr(ExprKind.Deref, CType.Long.With(Quals.Volatile), pos) { A = new Expr(ExprKind.Cast, CType.Long.With(Quals.Volatile).Ptr, pos) { A = AddrOfVar(g, pos) } }, B = IntLit(0, pos, CType.Long) };
        Expr Call(string n) => LibCall(n, pos, AddrOfVar(g, pos));
        var b = new Stmt(StmtKind.Block, pos) { Items = [] };
        if (MayThrow(body)) b.Items!.Add(new Stmt(StmtKind.Cleanup, pos) { E = Call("__ftl_guard_abort"), Lo = 1 });
        b.Items!.AddRange(body.Items!);
        b.Items.Add(new Stmt(StmtKind.Expr, pos) { E = Call("__ftl_guard_release") });
        var inner = new Stmt(StmtKind.If, pos) { E = Truth(Call("__ftl_guard_acquire")), Body = b };
        return new Stmt(StmtKind.If, pos) { E = Not(done), Body = inner };
    }

    private Stmt ThreadGuarded(Stmt body, Var v, int pos)
    {
        Var g = NewStatic("guard", CType.Int, pos);
        g.Runtime = false;
        g.Tls = true;
        UseVar(g);
        body.Items!.Insert(0, new Stmt(StmtKind.Expr, pos) { E = MakeAssign(VarRef(g, pos), IntLit(1, pos), pos) });
        return new Stmt(StmtKind.If, pos) { E = Not(VarRef(g, pos)), Body = body };
    }

    /// <summary>A thread_local with an initializer that runs: the first use in each thread runs it.</summary>
    private void TlsInit(Var v, Stmt body, int pos)
    {
        Func f = v.X!.TlsInit ?? TlsInitFn(v, pos);
        f.NoInline = true;
        Walk(body, x => { if (x.V is { Global: false } l && _initFn!.Locals.Remove(l)) f.Locals.Add(l); });
        f.Body = new Stmt(StmtKind.Block, pos) { Items = [ThreadGuarded(body, v, pos)] };
    }

    /// <summary>What the first use in a thread calls. A definition gives it a body, perhaps in another file.</summary>
    private Func TlsInitFn(Var v, int pos)
    {
        var f = new Func { Name = "init " + v.Name, Ty = CType.Function(CType.Void, [], false, false), Pos = pos, Static = true, X = new FuncInfo { Scope = _global, NoThrowKnown = true }, Body = new Stmt(StmtKind.Block, pos) { Items = [] } };
        _prog.Funcs.Add(f);
        return v.X!.TlsInit = f;
    }

    // ---- structured bindings ----

    /// <summary>At what follows 'auto': [a, b], &amp;[a, b] or &amp;&amp;[a, b].</summary>
    private bool IsBinding()
    {
        int i = _i;
        if (_t[i].Kind is Tok.Amp or Tok.AndAnd) i++;
        return _t[i].Kind == Tok.LBracket && _t[i + 1].Kind == Tok.Ident || (_t[i].Kind == Tok.LBracket && _t[i + 1].Kind == Tok.Ellipsis);
    }

    private void StructuredBinding(in XSpec s, Stmt? into)
    {
        int pos = P;
        CType t = s.Ty;
        if (K is Tok.Amp or Tok.AndAnd) { t = RefTo(t, K == Tok.AndAnd); Advance(); }
        Expect(Tok.LBracket);
        var names = new List<int>();
        int pack = -1;
        do
        {
            if (Accept(Tok.Ellipsis)) pack = names.Count;
            names.Add(Ident());
            var none = new Attrs();
            Attributes(ref none);
        } while (Accept(Tok.Comma));
        Expect(Tok.RBracket);
        BindNames(t, names, pack, into, pos, s, null);
        Expect(Tok.Semi);
    }

    /// <summary>The variable behind a structured binding, and the names for its parts. <paramref name="from"/>: what initializes it, for range-for.</summary>
    private void BindNames(CType t, List<int> names, int pack, Stmt? into, int pos, in XSpec s, Expr? from)
    {
        Scope at = _scope;
        bool global = into == null || s.Static;
        Var v;
        if (global)
        {
            v = new Var { Name = "binding", Ty = t, Pos = pos, Global = true, Static = true, Defined = true, X = new VarInfo { Constexpr = s.Constexpr } };
            _prog.Globals.Add(v);
            InitGlobal(v, into, s.Constexpr, null, 0);
        }
        else
        {
            int lives = _lives;
            Given g = from != null ? new Given { Form = Tok.Assign, E = from } : ReadInit(t);
            bool direct = g.Form is Tok.LBrace or Tok.LParen;
            if (direct) { Expr one = g.Form == Tok.LBrace ? g.E!.Args.Length == 1 ? g.E.Args[0] : throw Err(pos, "a structured binding takes one initializer") : g.Args is [{ } o] ? o : throw Err(pos, "a structured binding takes one initializer"); g = new Given { Form = Tok.Assign, E = one }; }
            // An array is copied element by element.
            CType bt;
            if (g.E is { Kind: not (ExprKind.List or ExprKind.Ovl) } ae && ae.Ty.Kind == TypeKind.Array && !IsRef(t))
            {
                bt = CType.ArrayOf(ae.Ty.Base!.Unq.With(t.Q), ae.Ty.Count);
                v = new Var { Name = "binding", Ty = bt, Pos = pos, X = new VarInfo { Owner = _fn } };
                _fn!.Locals.Add(v);
                var st = new Stmt(StmtKind.Block, pos) { Items = [] };
                into!.Items!.Add(new Stmt(StmtKind.Decl, pos) { V = v, E = CopyArray(new Expr(ExprKind.Var, bt, pos) { V = v }, ae, pos, false, direct), Drop = Destroy(new Expr(ExprKind.Var, bt, pos) { V = v }, pos) });
            }
            else
            {
                bt = Settle(t, g, null, pos);
                if (s.Constexpr) bt = AddQ(bt, Quals.Const);
                v = new Var { Name = "binding", Ty = bt, Pos = pos, X = new VarInfo { Owner = _fn } };
                AddLocal(v, g, into!, pos, lives, s.Constexpr);
            }
        }
        CType c = NoRef(v.Ty);
        Expr E() => NameVar(v, pos);
        var parts = new List<Sym>();
        int Count(int have)
        {
            if (pack < 0) { if (names.Count != have) throw Err(pos, $"{names.Count} names provided for structured binding, while '{TypeText(c)}' decomposes into {have} elements"); return 0; }
            if (names.Count - 1 > have) throw Err(pos, "too many names in a structured binding");
            return have - (names.Count - 1);
        }
        Sym Part(Expr lv, CType declared)
        {
            var p = new Var { Name = "part", Ty = declared, Pos = pos, X = new VarInfo { Alias = lv, Declared = declared, Owner = into != null ? _fn : null } };
            if (global) { p.Global = true; p.Defined = true; p.X.Owner = null; }
            return new Sym { Kind = SK.Var, V = p, User = !_lib };
        }
        int extra;
        if (c.Kind == TypeKind.Array)
        {
            extra = Count((int)c.Count);
            for (int k = 0; k < c.Count; k++) parts.Add(Part(ElementAt(E(), c.Base!, k, pos), c.Base!));
        }
        else if (IsMany(c))
        {
            int n = c.IsComplex ? 2 : (int)c.Count;
            extra = Count(n);
            for (int k = 0; k < n; k++) parts.Add(Part(new Expr(ExprKind.Member, c.Base!.With(CvOf(c)), pos) { A = E(), Fld = new Field { Ty = c.Base!, Offset = k * c.Base!.Size } }, c.Base!));
        }
        else if (!IsClass(c)) throw Err(pos, $"cannot decompose non-class, non-array type '{TypeText(c)}'");
        else if (TupleSize(c, pos) is >= 0 and var n)
        {
            extra = Count(n);
            for (int k = 0; k < n; k++)
            {
                CType et = TupleElement(c, k, pos);
                int lives = _lives;
                Expr Get()
                {
                    Expr src = E();
                    if (!IsRef(v.Ty) || v.Ty.Kind == TypeKind.RRef) src = new Expr(ExprKind.Deref, src.Ty, pos) { A = AddrOf(src, pos), XVal = true };
                    return TupleGet(src, k, pos);
                }
                if (global)
                {
                    var gr = new Var { Name = "part", Ty = et, Pos = pos, Global = true, Static = true, Defined = true, X = new VarInfo { Constexpr = s.Constexpr } };
                    _prog.Globals.Add(gr);
                    InitGlobal(gr, into, s.Constexpr, null, 0, Get);
                    gr.X.Declared = et;
                    parts.Add(new Sym { Kind = SK.Var, V = gr, User = !_lib });
                    continue;
                }
                Expr got = Get();
                CType rt = RefTo(et, !IsLv(got));
                var r = new Var { Name = "part", Ty = rt, Pos = pos, X = new VarInfo { Owner = _fn, Declared = et } };
                AddLocal(r, new Given { Form = Tok.Assign, E = got }, into!, pos, lives, false);
                r.X.Declared = et;
                parts.Add(new Sym { Kind = SK.Var, V = r, User = !_lib });
            }
        }
        else
        {
            // All members are of one class, which may be a base.
            CType home = c;
            Expr obj = E();
            while (home.Struct!.Fields.TrueForAll(f => f.X is { IsVptr: true }) && Info(home).Bases.Count > 0)
            {
                BaseInfo? b = Info(home).Bases.Find(q => HasFields(q.Ty));
                if (b == null) break;
                obj = AsBase(obj, b.Ty, pos, false);
                home = b.Ty;
            }
            List<Field> fs = home.Struct.Fields.FindAll(f => f.X is not { IsVptr: true } && f.Name != 0);
            if (fs.Count != home.Struct.Fields.Count(f => f.X is not { IsVptr: true, IsBase: false } || f.Name != 0) && home.Struct.Fields.Exists(f => f.Name == 0 && IsClass(f.Ty) && !f.X!.IsBase)) throw Err(pos, $"cannot decompose class type '{TypeText(c)}' because it has an anonymous union member");
            extra = Count(fs.Count);
            foreach (Field f in fs)
            {
                if (f.X!.Access != 0) CheckAccess(home, f.X.Access, pos, _names.Name(f.Name));
                parts.Add(Part(FieldOf(CopyLvalue(obj, pos), f, pos), IsRef(f.Ty) ? f.Ty : AddQ(f.Ty, f.X.Mutable ? 0 : CvOf(c))));
            }
        }
        for (int k = 0, j = 0; k < names.Count; k++)
        {
            if (k == pack) { at.Put(names[k], new Sym { Kind = SK.Pack, SElems = [.. parts.GetRange(j, extra)], User = true }); j += extra; continue; }
            parts[j].V!.Name = _names.Name(names[k]);
            at.Put(names[k], parts[j++]);
        }
    }

    private static bool HasFields(CType t) => t.Struct!.Fields.Exists(f => f.X is not { IsVptr: true }) || Info(t).Bases.Exists(b => HasFields(b.Ty));

    /// <summary>Copies an array's elements to a new one.</summary>
    private Expr CopyArray(Expr to, Expr from, int pos, bool move = false, bool direct = true)
    {
        CType el = to.Ty.Base!;
        CType e = ElementOf(to.Ty);
        bool lv = IsLv(from) && !move;
        if (!IsClass(e) || (lv ? Info(e).TrivialCopy : Info(e).TrivialMove)) return ToVoid(new Expr(ExprKind.Assign, to.Ty.Unq, pos) { A = to, B = from }, pos);
        var (set, src) = Once(new Expr(ExprKind.Cast, ElementOf(from.Ty).Ptr, pos) { A = AddrOf(from, pos) });
        var (s2, dst) = Once(new Expr(ExprKind.Cast, e.Unq.Ptr, pos) { A = AddrOf(to, pos) });
        long n = to.Ty.Size / e.Size;
        _ = el;
        Expr many = ConstructMany(VarRef(dst, pos), IntLit(n, pos, CType.Long), 0, pos, o =>
        {
            // The element's index: its distance from the first.
            Expr i = new(ExprKind.Sub, CType.Long, pos) { A = new Expr(ExprKind.Cast, CType.Long, pos) { A = AddrOf(CopyLvalue(o, pos), pos) }, B = new Expr(ExprKind.Cast, CType.Long, pos) { A = VarRef(dst, pos) } };
            Expr s = new(ExprKind.Deref, src.Ty.Base!, pos) { A = new Expr(ExprKind.Add, src.Ty, pos) { A = VarRef(src, pos), B = i }, XVal = !lv };
            return ConstructAt(e.Unq, o, [s], pos, direct, false, true);
        });
        return new Expr(ExprKind.Comma, CType.Void, pos) { A = new Expr(ExprKind.Comma, CType.Void, pos) { A = set, B = ToVoid(s2, pos) }, B = many };
    }

    private int TupleSize(CType c, int pos)
    {
        if (InSpace(_std, N("tuple_size")) is not { Kind: SK.Template } s) return -1;
        CType i = InstClass(s.T!, [TArg.Of(c.Unq)], pos);
        Complete(i, soft: true);
        if (!Info(i).Laid) return -1;
        if (MemberOf(i, N("value")) is not { } m) return -1;
        Expr e = m.Kind == SK.Var ? NameVar(m.V!, pos) : m.Val!;
        return ConstEval(XRvalue(e), out Const k) ? (int)k.I : -1;
    }

    private CType TupleElement(CType c, int k, int pos)
    {
        Sym s = InSpace(_std, N("tuple_element")) ?? throw Err(pos, "no std::tuple_element");
        CType i = InstClass(s.T!, [TArg.Value(CType.ULong, k), TArg.Of(c)], pos);
        Complete(i);
        return MemberOf(i, N("type"))?.Ty ?? throw Err(pos, $"std::tuple_element<{k}, {TypeText(c)}> has no 'type'");
    }

    private Expr TupleGet(Expr e, int k, int pos)
    {
        int get = N("get");
        TArg[] targs = [TArg.Value(CType.ULong, k)];
        if (MemberOf(e.Ty, get) is { Kind: SK.Func, Tmpls: { } tm } m && tm.Exists(t => t.Params is [{ Kind: 1 }, ..]))
            return CallExprX(new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Tmpls = m.Tmpls, Obj = e, Named = e.Ty, Name = get, Targs = targs, NoAdl = true } }, [], pos);
        return CallExprX(new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Name = get, Targs = targs } }, [e], pos);
    }
}
