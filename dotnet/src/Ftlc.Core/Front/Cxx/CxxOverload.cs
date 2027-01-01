using Ftlc.Support;

namespace Ftlc.Front;

// Overload resolution, and calls once the function is known.
public sealed partial class Parser
{
    private sealed class Cand
    {
        public Func F = null!;
        public Ics?[] Convs = [];       // with the object first, when there is one
        public Template? T;
        public bool Rewritten, Reversed;
        public byte Order;              // for operators: 0 as written, 1 '!' of ==, 2 from <=>
    }

    private struct ResolveOptions
    {
        public bool Quiet, NoUser, NoExplicit, ListCtor;
        public CType? Class;
    }

    private static readonly Ics AnyObj = new();

    private Cand? Resolve(List<Func>? fns, List<Template>? tmpls, List<Expr> args, Expr? obj, TArg[]? targs, int pos, ResolveOptions o, out bool ambiguous)
    {
        var l = new List<Cand>();
        Gather(l, fns, tmpls, args, obj, targs, pos, o);
        return BestOf(l, out ambiguous);
    }

    // FTLC_WHY=1 tells why each candidate of a call that fails was left out.
    private static readonly bool WhyOn = Environment.GetEnvironmentVariable("FTLC_WHY") != null;
    private bool _whying = Environment.GetEnvironmentVariable("FTLC_WHY") == "2";

    private void Why(string s) { if (_whying) Console.Error.WriteLine(new string(' ', _sfinae * 2) + s); }

    private void Why(Template t, string s, Exception? e = null) { if (_whying) Why($"{_names.Name(t.Name)} at {_map.Describe(_t == t.Body.T && t.Body.Has ? t.Body.T![t.Body.I].Pos : t.Pos)}: {s} {e?.Message.Split('\n')[0]}"); }

    private void Explained(List<Func>? fns, List<Template>? tmpls, List<Expr> args, Expr? obj, TArg[]? targs, int pos, ResolveOptions o)
    {
        if (!WhyOn || _sfinae > 0 || _whying) return;
        _whying = true;
        try { if (fns != null) foreach (Func f in fns) if (Viable(f, args, obj, o) == null) Why("not " + Pretty(f) + $" at {_map.Describe(f.Pos)}"); Gather([], null, tmpls, args, obj, targs, pos, o); }
        finally { _whying = false; }
    }

    /// <summary>Adds the viable functions.</summary>
    private void Gather(List<Cand> to, List<Func>? fns, List<Template>? tmpls, List<Expr> args, Expr? obj, TArg[]? targs, int pos, in ResolveOptions o)
    {
        if (fns != null && targs == null)
            for (int k = 0; k < fns.Count; k++)
            {
                Func f = fns[k];
                if (o.NoExplicit && f.X!.Explicit && IsExplicit(f)) continue;
                // pair<int&, T>: the library's own assignment templates do what the deleted operator would not.
                if (tmpls?.Count > 0 && f.X!.Deleted && f.X.Synth is Synth.CopyAssign or Synth.MoveAssign && f.X.Cls is { } own && Info(own).Tmpl is { Lib: true }) continue;
                if (Viable(f, args, obj, o) is { } c) to.Add(c);
            }
        if (tmpls == null) return;
        for (int k = 0; k < tmpls.Count; k++)
        {
            Template t = tmpls[k];
            if (o.NoExplicit && t.Proto!.Explicit && !t.Proto.ExplicitAt.Has) continue;
            int n = args.Count + (t.Xobj ? 1 : 0);
            if (n < t.MinArgs || (n > t.ParamPats.Length && !t.Variadic && !Array.Exists(t.ParamPats, p => p.Kind == TypeKind.Expand))) { Why(t, "wrong number of arguments"); continue; }
            if (obj != null && t.Owner != null && !t.Static && !t.Ctor && !t.Xobj && !CvAtLeast(t.ThisQ, t.Proto!.Lib ? CvOf(obj.Ty) & ~Quals.Volatile : CvOf(obj.Ty))) { Why(t, "const"); continue; }
            Func? f = null;
            _sfinae++;
            if (_sfinae > 200) throw Err(pos, "template argument deduction nested too deeply");
            try
            {
                var d = new Deduction(this, t);
                if (targs != null && !d.Explicit(targs)) { Why(t, "explicit arguments"); continue; }
                List<Expr> given = t.Xobj && obj != null ? [obj, .. args] : args;
                if (!d.Call(given, o.NoUser)) { Why(t, "deduction"); continue; }
                if (d.Finish(pos, given.Count) is not { } a) { Why(t, "not all deduced"); continue; }
                if (!Constrained(t, a)) { Why(t, "constraints with " + ArgsText(a)); continue; }
                f = InstFunc(t, a, pos);
            }
            catch (CompileError e) when (!e.Fatal) { Why(t, "", e); continue; }
            finally { _sfinae--; }
            if (o.NoExplicit && f.X!.Explicit && IsExplicit(f)) continue;
            // A constructor template never copies by value.
            if (t.Ctor && args.Count == 1 && f.Ty.Params.Length >= 1 && IsClass(f.Ty.Params[0]) && f.Ty.Params[0].Struct == t.Owner!.Struct) continue;
            if (Viable(f, args, obj, o) is not { } c) { Why(t, "not viable: " + Pretty(f)); continue; }
            c.T = t;
            to.Add(c);
        }
    }

    private bool _cCall;                // the function is C's: wchar_t is an int there

    private Cand? Viable(Func f, List<Expr> args, Expr? obj, in ResolveOptions o)
    {
        CType[] ps = f.Ty.Params;
        FuncInfo x = f.X!;
        bool member = x.Cls != null && !x.Static && !x.Ctor;
        int n = args.Count;
        if (n > ps.Length - (x.Xobj ? 1 : 0) && !f.Ty.Variadic && !f.Ty.NoProto) return null;
        if (x.Xobj)
        {
            if (obj == null) return null;
            if (n < ps.Length - 1 && !HasDefaultAt(f, n + 1)) return null;
        }
        else if (n < ps.Length && !HasDefaultAt(f, n)) return null;
        if (x.ReqAt.Has && !ReqOk(f)) return null;
        var c = new Cand { F = f, Convs = new Ics?[n + (obj != null ? 1 : 0)] };
        int at = 0;
        if (obj != null)
        {
            Ics? s = x.Xobj ? Implicit(obj, ps[0]) : member ? ObjectConv(obj, f) : AnyObj;
            if (s == null) return null;
            c.Convs[at++] = s;
        }
        else if (member && false) return null;
        int skip = x.Xobj ? 1 : 0;
        bool cc = _cCall;
        for (int k = 0; k < n; k++)
        {
            if (k + skip >= ps.Length) { c.Convs[at++] = Ellipsis; continue; }
            _cCall = f.Runtime;
            // X x{{...}}: no conversions by the program's functions for a copy of X.
            bool copy = o.ListCtor && n == 1 && args[0].Kind == ExprKind.List && x.Ctor && NoRef(ps[0]).Struct is { } ps0 && ps0 == o.Class!.Struct;
            Ics? s = Implicit(args[k], ps[k + skip], !o.NoUser && !copy);
            if (s == null && f.Runtime) s = CConv(args[k], ps[k + skip]);
            if (s != null && x.Lib && (x.Friend || x.Tmpl?.Friend == true) && !Deduces(x, ps[k + skip], args[k], s, k > 0 && c.Convs[at - 1]!.User != null)) return null;
            _cCall = cc;
            if (s == null) return null;
            c.Convs[at++] = s;
        }
        return c;
    }

    /// <summary>
    /// A friend of a library's string or container, which the standard has as a template outside: std::operator==(const
    /// basic_string&lt;C, T, A&gt;&amp;, ...). Its parameters are deduced, so they take no conversions by a program's function; of two
    /// string_views, one does. An operand of a string's operator is a string, a pointer or a character itself, and nothing that
    /// converts to one (s == 0, s + 65); of other characters than char the library takes a pointer as a string.
    /// </summary>
    private bool Deduces(FuncInfo x, CType p, Expr arg, Ics s, bool second)
    {
        CType? of = null;
        for (Scope? at = x.Scope; of == null && at != null; at = at.Parent) if (at.Kind == ScopeKind.Class) of = at.Cls;
        bool own = s.User is { X.Lib: false };
        p = NoRef(p);
        if (!_lib && x.Scope.Kind == ScopeKind.Class && of?.Struct?.Name == "basic_string" && x.Tmpl == null && _names.Name(x.Name).StartsWith("operator", StringComparison.Ordinal))
        {
            CType a = Decayed(arg.Ty);
            if (arg.Kind is ExprKind.List or ExprKind.Ovl) return false;
            if (p.Kind == TypeKind.Struct ? !a.IsPtr && a.Kind != TypeKind.Struct : p.IsPtr ? !a.IsPtr : !SameType(a.Unq, p.Unq)) return false;
        }
        if (!own) return true;
        if (p.Struct?.X is { } c) return !(c.Tmpl is { Lib: true } t && (second || _names.Name(t.Name) != "basic_string_view"));
        return of == null || Info(of).Tmpl == null;
    }

    /// <summary>What C's functions take besides: pointers to integers of the same size.</summary>
    private Ics? CConv(Expr e, CType to)
    {
        if (e.Kind is ExprKind.List or ExprKind.Ovl) return null;
        CType f = Decayed(e.Ty);
        if (!f.IsPtr || !to.IsPtr) return null;
        CType a = f.Base!, b = to.Base!;
        if (_lib && a.Kind == TypeKind.Void) return new Ics { Rank = 2, From = f, To = to.Unq };
        while (a.IsPtr && b.IsPtr) { a = a.Base!; b = b.Base!; }
        return a.IsInteger && b.IsInteger && a.Size == b.Size && a.Enum == null && a.Kind != b.Kind && (a.Kind is TypeKind.WChar or TypeKind.Char16 or TypeKind.Char32 or TypeKind.Char8 || b.Kind == TypeKind.Void) || (a.Kind == TypeKind.Struct && b.Kind == TypeKind.Struct && a.Struct!.Name == b.Struct!.Name)
            ? new Ics { Rank = 2, From = f, To = to.Unq } : null;
    }

    private static bool HasDefaultAt(Func f, int k) => f.X!.Defaults is { } d && k < d.Length && d[k].Has || (f.X.Tmpl != null && k >= f.Ty.Params.Length);

    /// <summary>The object's conversion to the implicit object parameter.</summary>
    private Ics? ObjectConv(Expr obj, Func f)
    {
        CType cls = f.X!.Cls!, ot = obj.Ty;
        if (ot.Kind != TypeKind.Struct) return null;
        Quals q = f.Ty.X?.FnQ ?? 0;
        byte r = f.Ty.X?.FnRef ?? 0;
        // The library's own members do for volatile objects too: those of atomic.
        bool vol = f.X.Lib && ((ot.Q & ~q) & Quals.Volatile) != 0;
        if (!CvAtLeast(q, vol ? CvOf(ot) & ~Quals.Volatile : CvOf(ot))) return null;
        bool lv = IsLv(obj);
        if (r == 1 && !lv && (q & Quals.Const) == 0) return null;
        if (r == 2 && lv) return null;
        bool same = ot.Struct == cls.Struct;
        if (!same && !DerivedFrom(ot, cls)) return null;
        return new Ics { Rank = same && !vol ? 0 : 2, From = ot, To = cls.Unq.With(q), Ref = true, RRef = r == 2, FromRvalue = !lv, ObjNoRef = r == 0, Object = true };
    }

    private Cand? BestOf(List<Cand> l, out bool ambiguous)
    {
        ambiguous = false;
        if (l.Count == 0) return null;
        Cand b = l[0];
        for (int k = 1; k < l.Count; k++) if (Better(l[k], b) > 0) b = l[k];
        foreach (Cand c in l) if (c != b && c.F != b.F && Better(b, c) <= 0) { if (WhyOn) { _whying = true; foreach (Cand a in l) Why("viable " + Pretty(a.F) + $" at {_map.Describe(a.F.Pos)}"); _whying = false; } ambiguous = true; return null; }
        return b;
    }

    /// <summary>Positive when a is the better candidate, negative when b is.</summary>
    private int Better(Cand a, Cand b)
    {
        int r = 0;
        for (int k = 0; k < a.Convs.Length && k < b.Convs.Length; k++)
        {
            Ics x = a.Convs[k]!, y = b.Convs[k]!;
            if (x == AnyObj || y == AnyObj) continue;
            if (k == 0 && x.Object && y.Object && a.F.X!.Cls!.Struct != b.F.X!.Cls!.Struct)
            {
                // One of them came by a using-declaration: as if it were a member of the same class.
                x = new Ics { From = x.From, To = x.From.Unq.With(x.To.Q), Ref = true, RRef = x.RRef, FromRvalue = x.FromRvalue, ObjNoRef = x.ObjNoRef };
                y = new Ics { From = x.From, To = x.From.Unq.With(y.To.Q), Ref = true, RRef = y.RRef, FromRvalue = y.FromRvalue, ObjNoRef = y.ObjNoRef };
            }
            int c = CompareIcs(x, y);
            if (c == 0) continue;
            if (r != 0 && (r > 0) != (c < 0)) return 0;
            r = c < 0 ? 1 : -1;
        }
        if (r != 0) return r;
        if (a.T == null != (b.T == null)) return a.T == null ? 1 : -1;
        if (a.T != null && a.T != b.T)
        {
            bool ab = MoreSpecialized(a.T, b.T!, a.Convs.Length, a.Reversed != b.Reversed), ba = MoreSpecialized(b.T!, a.T, a.Convs.Length, a.Reversed != b.Reversed);
            if (ab != ba) return ab ? 1 : -1;
        }
        if (a.T == null && (a.F.X!.ReqAt.Has || b.F.X!.ReqAt.Has))
        {
            bool ab = MoreConstrainedFn(a.F, b.F), ba = MoreConstrainedFn(b.F, a.F);
            if (ab != ba) return ab ? 1 : -1;
        }
        FuncInfo p = a.F.X!, q = b.F.X!;
        if (p.Ctor && q.Ctor && p.Synth == Synth.InheritCtor != (q.Synth == Synth.InheritCtor) && SameParams(a.F, b.F, a.Convs.Count(c => c is not { Object: true }))) return p.Synth == Synth.InheritCtor ? -1 : 1;
        if (a.Rewritten != b.Rewritten) return a.Rewritten ? -1 : 1;
        if (a.Reversed != b.Reversed) return a.Reversed ? -1 : 1;
        if (a.Order != b.Order) return a.Order < b.Order ? 1 : -1;
        return 0;
    }

    /// <summary>Whether the parameters for the first arguments have the same types.</summary>
    private static bool SameParams(Func f, Func g, int count)
    {
        for (int k = 0; k < Math.Min(count, Math.Min(f.Ty.Params.Length, g.Ty.Params.Length)); k++) if (!SameType(f.Ty.Params[k], g.Ty.Params[k])) return false;
        return true;
    }

    private bool ReqOk(Func f)
    {
        FuncInfo x = f.X!;
        if (x.ReqChecked) return x.ReqOk;
        x.ReqOk = CheckReq(x.ReqAt, x.ParamScope ?? x.Scope, x);
        x.ReqChecked = true;
        return x.ReqOk;
    }

    /// <summary>Makes sure that a function's result type is known: with 'auto' its body tells.</summary>
    private void NeedType(Func f)
    {
        if (!f.X!.AutoRet) return;
        if (f.X.Parsing) throw Err(P, $"use of '{Pretty(f)}' before deduction of 'auto'");
        BodyNow(f);
        if (f.X.AutoRet) throw Err(P, $"use of '{Pretty(f)}' before deduction of 'auto'");
    }

    private string Pretty(Func f)
    {
        FuncInfo? x = f.X;
        if (x == null) return f.Name;
        string n = (x.Cls != null ? ClassText(x.Cls) + "::" : ScopeText(x.Scope)) + (x.Ctor ? _names.Name(Info(x.Cls!).Name) : x.Dtor ? "~" + _names.Name(Info(x.Cls!).Name) : f.Name);
        return n + "(" + string.Join(", ", f.Ty.Params.Select(TypeText)) + (f.Ty.Variadic ? ", ..." : "") + ")";
    }

    private string ArgTexts(List<Expr> args) => string.Join(", ", args.Select(a => a.Kind == ExprKind.List ? "<brace-enclosed initializer list>" : a.Kind == ExprKind.Ovl ? "<overloaded function>" : TypeText(a.Ty)));

    // ---- calls ----

    public static CType CallTyOf(Func f)
    {
        FuncInfo x = f.X!;
        if (x.CallTy != null) return x.CallTy;
        if (x.This == null) return x.CallTy = f.Ty;
        var ps = new List<CType> { x.This.Ty };
        if (NeedsComplete(f)) ps.Add(CType.Void.Ptr);
        ps.AddRange(f.Ty.Params);
        return x.CallTy = new CType(TypeKind.Func) { Base = f.Ty.Base, Params = [.. ps], Variadic = f.Ty.Variadic };
    }

    /// <summary>Constructors and destructors of classes with virtual bases are told whether the object is complete.</summary>
    private static bool NeedsComplete(Func f) => f.X is { } x && ((x.Ctor && Info(x.Cls!).VBases.Count > 0) || (x.Dtor && (Info(x.Cls!).VBases.Count > 0)));

    /// <summary>The arguments as the parameters take them, defaults filled in.</summary>
    private void PassArgs(Func f, List<Expr> args, List<Expr> to, int pos, int from = 0)
    {
        CType[] ps = f.Ty.Params;
        for (int k = from; k < ps.Length; k++)
        {
            Expr a;
            if (k - from < args.Count)
            {
                a = args[k - from];
                if (_moves.Count > 0) MovedInto(f, k, a);
                if (f.Runtime && a.Kind is not (ExprKind.List or ExprKind.Ovl) && ps[k].IsPtr && Implicit(a, ps[k]) == null && CConv(a, ps[k]) != null) a = new Expr(ExprKind.Cast, ps[k].Unq, a.Pos) { A = XRvalue(a) };
                else a = Coerce(a, ps[k], a.Pos);
            }
            else a = DefaultArg(f, k, pos);
            to.Add(ParamValue(a, ps[k]));
        }
        for (int k = ps.Length - from; k < args.Count; k++) to.Add(VarArg(args[k]));
    }

    private Expr ParamValue(Expr a, CType p)
    {
        if (_resources.Count > 0 && _warn && !IsRef(p) && IsClass(p)) ResourceCopied(p, a, a.Pos, true);
        if (!IsRef(p) && IsClass(p)) return a.Kind == ExprKind.Obj ? AsTemp(a) : a;
        if (p.IsMemory) return a;
        return a.IsLvalue ? new Expr(ExprKind.Cast, a.Ty.Unq, a.Pos) { A = a } : a;
    }

    private Expr VarArg(Expr a)
    {
        if (a.Kind == ExprKind.List) throw Err(a.Pos, "a braced list as a variable argument");
        if (IsClass(a.Ty))
        {
            // One that is not trivial goes as the address of a copy.
            return _unevaluated > 0 || TrivialToPass(a.Ty) ? a : PtrValue(AddrOf(Materialize(Coerce(a, a.Ty.Unq, a.Pos)), a.Pos), a.Pos);
        }
        a = XRvalue(a);
        if (a.Ty.Kind == TypeKind.Void) throw Err(a.Pos, "a void argument");
        if (a.Ty.Kind == TypeKind.NullPtr) return Then2(a, new Expr(ExprKind.Int, CType.Void.Ptr, a.Pos));
        if (a.Ty is { Kind: TypeKind.Float, Variant: 0 }) return Cast(a, CType.Double);
        return a.Ty.IsInteger ? XCast(a, a.Ty.Enum is { Scoped: true } s ? s.Under : PromotedTy(a), a.Pos) : a;
    }

    private Expr DefaultArg(Func f, int k, int pos)
    {
        FuncInfo x = f.X!;
        Src s = x.Defaults is { } d && k < d.Length ? d[k] : default;
        if (!s.Has) throw Err(pos, $"too few arguments to function '{Pretty(f)}'");
        CType p = f.Ty.Params[k];
        if (x.Ctor && _i > 0 && _t[_i - 1] is { Kind: Tok.RParen or Tok.RBrace } end) pos = end.Pos;       // after T() and T{}
        return At(s, x.DefaultScope ?? x.ParamScope ?? x.Scope, () =>
        {
            Expr? t = _this;
            _this = null;
            _pat = false;
            try { return CalledAt(pos, () => Coerce(K == Tok.LBrace ? BracedList() : XAssignment(), p, P)); }
            finally { _this = t; }
        });
    }

    /// <summary>Reads a default argument or initializer for something at <paramref name="pos"/>.</summary>
    private T CalledAt<T>(int pos, Func<T> f)
    {
        int outer = _defaultPos;
        if (outer == 0) _defaultPos = pos;
        try { return f(); }
        finally { _defaultPos = outer; }
    }

    private int _defaultPos;            // where the call is whose default argument is read, for source_location

    /// <summary>A call of a known function. <paramref name="obj"/>: the object of a member; <paramref name="direct"/>: not through its table.</summary>
    private Expr BuildCall(Func f, Expr? obj, List<Expr> args, int pos, bool direct = false)
    {
        FuncInfo x = f.X!;
        if (x.Deleted) throw Err(pos, $"use of deleted function '{Pretty(f)}'");
        if (x.AutoRet) NeedType(f);
        if (x.Synth is Synth.CopyAssign or Synth.MoveAssign && obj != null && Trivially(x.Cls!, x.Synth) && args.Count == 1) return TrivialAssign(obj, args[0], x, pos);
        var a = new List<Expr>();
        Expr? callee = null, before = null;
        if (x.Xobj) args = [obj ?? throw Err(pos, $"cannot call member function '{Pretty(f)}' without object"), .. args];
        else if (x.Cls != null && !x.Static)
        {
            if (obj == null) throw Err(pos, $"cannot call member function '{Pretty(f)}' without object");
            Expr p = AddrOf(obj, pos);
            if (obj.Ty.Struct != x.Cls.Struct) p = UpPtr(p, x.Cls, pos, false, false);
            if (_warn && !direct && IsVirtualCallInCtor(f) && (IsThis(p) || (p.Kind == ExprKind.Cast && IsThis(p.A!)))) _ctorCalls.Add((f, _fn!, pos));
            if (x.Virtual && !direct && !Info(x.Cls).Final && !x.Final && !(obj is { Kind: ExprKind.Var, V.Global: false } && obj.Ty.Struct == x.Cls.Struct) )
            {
                if (!(IsThis(p) || (p is { Kind: ExprKind.Var } && !p.V!.Global) || IsSimple(p))) { var (set, v) = Once(p); before = set; p = VarRef(v, pos); }
                CType ct = CallTyOf(f);
                Expr table = new(ExprKind.Cast, ct.Ptr.Ptr, pos) { A = VptrOf(p, x.Cls, pos) };
                callee = SlotOf(table, f, ct, pos);
            }
            a.Add(SameType(p.Ty.Unq, x.This!.Ty.Unq) ? AsValueOf(p) : new Expr(ExprKind.Cast, x.This.Ty.Unq, pos) { A = p });
            if (NeedsComplete(f)) a.Add(new Expr(ExprKind.Int, CType.Void.Ptr, pos) { I = 1 });
        }
        else if (obj != null && HasEffects(obj)) before = Discarded(obj);
        PassArgs(f, args, a, pos);
        if (f.Runtime && f.Name == "sqrt" && _unevaluated == 0) return new Expr(ExprKind.Builtin, CType.Double, pos) { Name = "sqrt", Args = [.. a] };
        if (callee == null)
        {
            if (_unevaluated == 0) Refer(f); else if (_onlyUser != null) NoteUser(f);
            callee = new Expr(ExprKind.FuncRef, CallTyOf(f).Ptr, pos) { Fn = f };
        }
        Expr r = Called(callee, a, f.Ty.Base!, pos, !IsNoThrow(f) && !(f.Runtime && !CallsBack(f)));
        if (x.Consteval && _unevaluated == 0 && !InConsteval()) r = Immediate(r, pos);
        return before == null ? r : Before(before, r);
    }

    /// <summary>f(a, b), but not a op b: with effects in several arguments the last comes first, as with GCC.</summary>
    private static Expr FromRight(Expr r)
    {
        Expr? c = r;
        while (c != null && c.Kind != ExprKind.Call) c = c.Kind is ExprKind.Comma ? c.B : c.Kind is ExprKind.Deref or ExprKind.Obj ? c.A : null;
        if (c is { A: { Kind: ExprKind.FuncRef, Fn: { } f }, Args.Length: > 1 }) (c.Post, c.I) = (true, f.X?.This != null ? 1 : 0);
        return r;
    }

    private static Expr AsValueOf(Expr p) => p.IsLvalue ? new Expr(ExprKind.Cast, p.Ty.Unq, p.Pos) { A = p } : p;

    private static bool CallsBack(Func f) => f.Name is "qsort" or "bsearch" or "qsort_r" or "atexit" or "call_once" or "pthread_once";

    private static bool IsSimple(Expr e) => e.Kind switch
    {
        ExprKind.Var or ExprKind.Int => true,
        ExprKind.Cast or ExprKind.AddrOf or ExprKind.Member or ExprKind.Deref => IsSimple(e.A!),
        ExprKind.Add => IsSimple(e.A!) && IsSimple(e.B!),
        _ => false,
    };

    private static bool HasEffects(Expr e) => e.Kind switch
    {
        ExprKind.Var or ExprKind.Int or ExprKind.Float or ExprKind.Str or ExprKind.FuncRef => false,
        ExprKind.Cast or ExprKind.AddrOf or ExprKind.Member or ExprKind.Deref => HasEffects(e.A!),
        ExprKind.Add => HasEffects(e.A!) || HasEffects(e.B!),
        _ => true,
    };

    /// <summary>Something done before an expression whose category is kept.</summary>
    private Expr Before(Expr first, Expr e)
    {
        int pos = e.Pos;
        if (e.Kind == ExprKind.Obj) { e.A = new Expr(ExprKind.Comma, e.A!.Ty, pos) { A = first, B = e.A }; return e; }
        if (IsGl(e) && e.Ty.Kind != TypeKind.Func && !IsBits(e))
            return new Expr(ExprKind.Deref, e.Ty, pos) { A = new Expr(ExprKind.Comma, e.Ty.Ptr, pos) { A = first, B = AddrOf(e, pos) }, XVal = e.XVal };
        Expr v = XRvalue(e);
        return new Expr(ExprKind.Comma, v.Ty.Unq, pos) { A = first, B = v };
    }

    private Expr Called(Expr callee, List<Expr> a, CType ret, int pos, bool throws)
    {
        if (ret.Kind != TypeKind.Void && !IsRef(ret)) { if (IsClass(ret)) { if (_unevaluated == 0) Complete(ret); } else if (!ret.IsComplete) throw Err(pos, $"a call that returns the incomplete type '{TypeText(ret)}'"); }
        if (callee is { Kind: ExprKind.FuncRef, Fn: { Runtime: true, Name: "setjmp" or "sigsetjmp" or "_setjmp" or "__sigsetjmp" } } && _fn != null) _fn.CallsSetjmp = true;
        if (callee is { Kind: ExprKind.FuncRef, Fn: { Runtime: true, Name: "sqrt" } }) return new Expr(ExprKind.Builtin, ret.Unq, pos) { Name = "sqrt", Args = [.. a] };
        if (IsRef(ret))
        {
            CType t = ret.Base!;
            var c = new Expr(ExprKind.Call, t.Ptr, pos) { A = callee, Args = [.. a], Throws = throws };
            return new Expr(ExprKind.Deref, t, pos) { A = c, XVal = ret.Kind == TypeKind.RRef && t.Kind != TypeKind.Func, X = new ExprInfo { RefTy = ret } };
        }
        if (IsClass(ret))
            return MakeObj(ret, pos, to => new Expr(ExprKind.Call, ret.Unq, pos) { A = callee, Args = [.. a], Throws = throws, C = to });
        return new Expr(ExprKind.Call, ret.Unq, pos) { A = callee, Args = [.. a], Throws = throws };
    }

    private Expr CallMethod(Func f, Expr obj, List<Expr> args, int pos) => BuildCall(f, obj, args, pos);

    private Expr CallCtor(Func f, CType t, List<Expr> args, int pos)
    {
        if (Info(t).Abstract && _noAbstract == 0) throw Err(pos, $"cannot declare or create an object of the abstract type '{TypeText(t)}'");
        return MakeObj(t, pos, to => CtorCall(f, to, args, pos, true));
    }

    private int _noAbstract;            // constructing a base

    /// <summary>The call of a constructor on the object <paramref name="to"/>.</summary>
    private Expr CtorCall(Func f, Expr to, List<Expr> args, int pos, bool complete)
    {
        FuncInfo x = f.X!;
        if (x.Deleted) throw Err(pos, $"use of deleted function '{Pretty(f)}'");
        CheckAccess(x.Cls!, x.Access, pos, f);
        if (x.Synth is Synth.CopyCtor or Synth.MoveCtor && args.Count == 1 && Trivially(x.Cls!, x.Synth) && to.Ty.Struct == x.Cls!.Struct)
        {
            Expr s = args[0];
            if (s.Ty.Struct != x.Cls.Struct && !DerivedFrom(s.Ty, x.Cls)) return ToVoid(BuildInto(Coerce(s, x.Cls, pos), to, pos), pos);
            if (s.Ty.Struct != x.Cls.Struct) s = AsBase(s, x.Cls, pos);
            return CopyObj(to, s, pos);
        }
        if (x.Synth == Synth.DefaultCtor && Info(x.Cls!).TrivialDefault) return new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) };
        var a = new List<Expr> { new(ExprKind.Cast, x.This!.Ty.Unq, pos) { A = MakeAddr(to, pos) } };
        if (NeedsComplete(f)) a.Add(new Expr(ExprKind.Int, CType.Void.Ptr, pos) { I = complete ? 1 : 0 });
        PassArgs(f, args, a, pos);
        var c = new Expr(ExprKind.Call, CType.Void, pos) { A = new Expr(ExprKind.FuncRef, CallTyOf(f).Ptr, pos) { Fn = f }, Args = [.. a], Throws = !IsNoThrow(f) };
        if (x.Consteval && _unevaluated == 0 && !InConsteval() && ImmediateObject(c, to, pos) is { } made) return made;
        if (_unevaluated == 0) Refer(f); else if (_onlyUser != null) NoteUser(f);
        return c;
    }

    /// <summary>The bytes of an object; without the tail that a derived class may use, when that matters.</summary>
    private Expr CopyObj(Expr to, Expr from, int pos)
    {
        ClassInfo x = Info(to.Ty);
        if (_resources.Count > 0 && _warn) ResourceCopied(to.Ty, from, pos, true);
        if (x.Empty) return Discarded(from);
        if (from.Kind == ExprKind.Obj) return BuildInto(from, to, pos);
        if (x.NvSize < to.Ty.Size && !to.Ty.Struct!.IsUnion && x.NvSize > 0 && !IsWhole(to))
            return new Expr(ExprKind.Init, CType.Void, pos) { A = null, B = AddrOf(to, pos), C = AddrOf(from, pos), I = x.NvSize };
        return new Expr(ExprKind.Assign, to.Ty.Unq, pos) { A = to, B = from };
    }

    /// <summary>obj = from, by its bytes.</summary>
    private Expr TrivialAssign(Expr obj, Expr from, FuncInfo x, int pos)
    {
        CType c = x.Cls!;
        if (_resources.Count > 0 && _warn) ResourceCopied(c, from, pos, false);
        obj = Lvalued(Materialize(obj));
        if (obj.Ty.Struct != c.Struct) obj = AsBase(obj, c, pos, false);
        if (from.Kind is ExprKind.List or ExprKind.Ovl || from.Ty.Struct != c.Struct || !IsClass(from.Ty)) from = DerefOf(Coerce(from, NoRefOf(x), pos), pos);
        ClassInfo i = Info(c);
        if (from.Kind == ExprKind.Obj) AsTemp(from);
        if (i.Empty) return Before(Discarded(from), obj);
        if (i.NvSize == c.Size || c.Struct!.IsUnion || IsWhole(obj)) return AsLv(new Expr(ExprKind.Assign, c.Unq, pos) { A = obj, B = Lvalued(from) }, obj.Ty);
        if (!HasEffects(obj)) return Before(CopyObj(CopyLvalue(obj, pos), from, pos), obj);
        var (set, p) = Once(AddrOf(obj, pos));
        return Before(set, Before(CopyObj(DerefOf(VarRef(p, pos), pos), from, pos), DerefOf(VarRef(p, pos), pos)));
    }

    private static CType NoRefOf(FuncInfo x) => RefTo(Info(x.Cls!).Ty.With(Quals.Const), false);

    /// <summary>Not a base or member whose tail holds something else.</summary>
    private static bool IsWhole(Expr e) => e.Kind == ExprKind.Var;

    /// <summary>For its side effects.</summary>
    private Expr Discarded(Expr e)
    {
        if (e.Kind == ExprKind.List) throw Err(e.Pos, "a braced list as an expression");
        if (e.Kind == ExprKind.Ovl) e = Single(e);
        if (e.Kind == ExprKind.Obj) { AsTemp(e); return new Expr(ExprKind.Cast, CType.Void, e.Pos) { A = e.A }; }
        if (e.Kind == ExprKind.Pseudo) throw Err(e.Pos, "invalid use of a pseudo-destructor");
        while (e is { Kind: ExprKind.Deref, A: { Kind: ExprKind.Comma, B: { } b, A: { } first } } && !HasEffects(b) && !e.Ty.Volatile) e = first;
        while (e is { Kind: ExprKind.Deref, A: { } p } && !e.Ty.Volatile) e = p;
        if (e.Ty.Kind is TypeKind.Func or TypeKind.Array) e = XRvalue(e);
        e = Plained(e);
        return e.Ty.Kind == TypeKind.Void ? e : new Expr(ExprKind.Cast, CType.Void, e.Pos) { A = e };
    }

    /// <summary>An object of class type from constructor arguments.</summary>
    private Expr ConstructObj(CType t, List<Expr> args, int pos, bool direct, bool list = false)
    {
        t = t.Unq;
        Complete(t);
        ClassInfo x = Info(t);
        // A prvalue of the same type is the object.
        if (args.Count == 1 && args[0].Kind == ExprKind.Obj && args[0].Ty.Struct == t.Struct) { args[0].Ty = t; return args[0]; }
        if (x.Abstract && _noAbstract == 0) throw Err(pos, $"cannot create an object of the abstract type '{TypeText(t)}'");
        if (args.Count == 0 && ZeroesFirst(x))
        {
            // Value-initialization: zeros first, then the constructor when it does something.
            return MakeObj(t, pos, to => ValueInit(t, to, pos));
        }
        return MakeObj(t, pos, to => ConstructAt(t, to, args, pos, direct, list, true));
    }

    /// <summary>Whether T() makes zeros before it calls a constructor: there is none that the program wrote.</summary>
    private bool ZeroesFirst(ClassInfo x) => !x.UserCtor || DefaultCtor(x.Ty) is { X.Synth: Synth.DefaultCtor };

    private Expr ValueInit(CType t, Expr to, int pos, bool complete = true)
    {
        ClassInfo x = Info(t);
        Expr zero = new(ExprKind.Init, CType.Void, pos) { A = to, Items = [] };
        if (!complete && x.VBases.Count > 0) zero = ZeroMembers(t, to, pos);          // the pointers to the virtual bases stay
        else if (!complete && x.NvSize < t.Size && x.NvSize > 0) zero.A = DerefOf(new Expr(ExprKind.Cast, CType.ArrayOf(CType.Char, x.NvSize).Ptr, pos) { A = AddrOf(to, pos) }, pos);     // its tail is someone else's
        Func? d = DefaultCtor(t);
        if (d == null) { if (x.Aggregate) return AggregateAt(t, to, new Expr(ExprKind.List, ListTy, pos), pos); throw Err(pos, $"no matching function for call to '{TypeText(t)}::{x.Name}()'"); }
        if (d.X!.Deleted) throw Err(pos, $"use of deleted function '{Pretty(d)}'");
        if (x.TrivialDefault && d.X.Synth != Synth.None) return x.Empty ? new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) } : zero;
        Expr c = CtorCall(d, to, [], pos, complete);
        return x.Empty || d.X.Synth == Synth.None ? c : new Expr(ExprKind.Comma, CType.Void, pos) { A = zero, B = c };
    }

    private Expr ZeroMembers(CType t, Expr to, int pos)
    {
        Expr r = new(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) };
        void Add(Expr e) => r = new Expr(ExprKind.Comma, CType.Void, pos) { A = r, B = e };
        foreach (BaseInfo b in Info(t).Bases) if (!b.Virtual) Add(ZeroMembers(b.Ty, AsBase(CopyLvalue(to, pos), b.Ty, pos, false), pos));
        foreach (Field f in Members(t))
        {
            Expr m = new(ExprKind.Member, f.Ty, pos) { A = CopyLvalue(to, pos), Fld = f };
            Add(f.BitWidth != 0 ? ToVoid(new Expr(ExprKind.Assign, f.Ty.Unq, pos) { A = m, B = new Expr(ExprKind.Int, f.Ty.Unq, pos) }, pos) : new Expr(ExprKind.Init, CType.Void, pos) { A = m, Items = [] });
        }
        return r;
    }

    /// <summary>Runs the constructor that the arguments choose on an object. <paramref name="complete"/>: not as a base.</summary>
    private Expr ConstructAt(CType t, Expr to, List<Expr> args, int pos, bool direct, bool list, bool complete)
    {
        ClassInfo x = Info(t);
        if (args.Count == 1 && complete && args[0].Kind == ExprKind.Obj && args[0].Ty.Struct == t.Struct) return BuildInto(args[0], to, pos);
        Cand? c = Resolve(x.Ctors, x.CtorTmpls, args, null, null, pos, new ResolveOptions { NoExplicit = !direct && !list, Class = t }, out bool amb);
        if (c == null && !amb && !list && direct && x.Aggregate && !x.UserCtor && args.Count > 0 && !(args.Count == 1 && IsClass(args[0].Ty) && args[0].Ty.Struct == t.Struct))
            return AggregateAt(t, to, new Expr(ExprKind.List, ListTy, pos) { Args = [.. args], X = new ExprInfo { Paren = true } }, pos);
        // T(x) where x has an explicit conversion to T: the parameter of the copy constructor may use it.
        // (year_month_day of a year_month_day_last has a constructor of its own in the standard, a conversion in the library.)
        if (c == null && (!amb || x.Ctors is [{ X.Lib: true }, ..]) && direct && args.Count == 1 && IsClass(args[0].Ty) && ConvertBy(args[0], t, true) is { Ambiguous: false } u && CallMethod(u.F, args[0], [], pos) is { } made && made.Ty.Struct == t.Struct)
            return ConstructAt(t, to, [made], pos, true, false, complete);
        if (c == null && !amb) Explained(x.Ctors, x.CtorTmpls, args, null, null, pos, new ResolveOptions { NoExplicit = !direct && !list, Class = t });
        if (c == null) throw Err(pos, $"{(amb ? "call of overloaded" : "no matching function for call to")} '{TypeText(t)}::{_names.Name(x.Name)}({ArgTexts(args)})'{(amb ? " is ambiguous" : "")}");
        if (list && !direct && IsExplicit(c.F)) throw Err(pos, $"converting to '{TypeText(t)}' from initializer list would use explicit constructor '{Pretty(c.F)}'");
        return CtorCall(c.F, to, args, pos, complete);
    }

    private Func? DefaultCtor(CType t)
    {
        ClassInfo x = Info(t);
        Cand? c = Resolve(x.Ctors, x.CtorTmpls, [], null, null, P, new ResolveOptions { Class = t }, out _);
        return c?.F;
    }

    // ---- calling what an expression names ----

    private Expr CallExprX(Expr callee, List<Expr> args, int pos)
    {
        if (callee.Kind == ExprKind.Pseudo) return Discarded(callee.A!);
        if (callee.Kind == ExprKind.Ovl)
        {
            ExprInfo x = callee.X!;
            if (callee.B is { } pm) return CallThroughMember(x.Obj!, pm, args, pos);
            return CallSet(callee, args, pos);
        }
        if (IsClass(callee.Ty)) return CallObject(callee, args, pos);
        callee = XRvalue(callee);
        if (!callee.Ty.IsPtr || callee.Ty.Base!.Kind != TypeKind.Func) throw Err(pos, $"expression of type '{TypeText(callee.Ty)}' cannot be used as a function");
        if (callee is { Kind: ExprKind.FuncRef, Fn.X: not null }) return FromRight(BuildCall(callee.Fn, null, Checked(callee.Fn, args, pos), pos));
        return CallPointer(callee, callee.Ty.Base!, args, null, pos);
    }

    private List<Expr> Checked(Func f, List<Expr> args, int pos)
    {
        if (args.Count > f.Ty.Params.Length && !f.Ty.Variadic && !f.Ty.NoProto) throw Err(pos, $"too many arguments to function '{Pretty(f)}'");
        return args;
    }

    private Expr CallPointer(Expr callee, CType ft, List<Expr> args, Expr? self, int pos)
    {
        if (args.Count < ft.Params.Length || (args.Count > ft.Params.Length && !ft.Variadic)) throw Err(pos, $"too {(args.Count < ft.Params.Length ? "few" : "many")} arguments to '{TypeText(ft)}'");
        var a = new List<Expr>();
        if (self != null) a.Add(self);
        for (int k = 0; k < args.Count; k++) a.Add(k < ft.Params.Length ? ParamValue(Coerce(args[k], ft.Params[k], args[k].Pos), ft.Params[k]) : VarArg(args[k]));
        Expr r = Called(callee, a, ft.Base!, pos, !(ft.X?.NoThrow ?? false));
        return self == null && callee.Kind == ExprKind.FuncRef ? FromRight(r) : r;
    }

    private Expr CallThroughMember(Expr obj, Expr pm, List<Expr> args, int pos)
    {
        CType mt = pm.Ty.Unq, ft = mt.Base!, self = mt.X!.Class!.With(ft.X?.FnQ ?? 0).Ptr;
        var call = new CType(TypeKind.Func) { Base = ft.Base, Params = [self, .. ft.Params], Variadic = ft.Variadic };
        return CallPointer(new Expr(ExprKind.Cast, call.Ptr, pos) { A = pm }, ft, args, new Expr(ExprKind.Cast, self, pos) { A = AddrOf(obj, pos) }, pos);
    }

    private Expr CallObject(Expr obj, List<Expr> args, int pos)
    {
        Complete(obj.Ty);
        Sym? s = MemberOf(obj.Ty, N("operator()"));
        var l = new List<Cand>();
        obj = obj.Kind == ExprKind.Obj ? Materialize(obj) : obj;
        if (s != null) Gather(l, s.Fns, s.Tmpls, args, obj, null, pos, default);
        if (l.Count == 0)
        {
            // Through a conversion to a pointer to function.
            var fns = new List<Func>();
            Conversions(obj.Ty, fns, []);
            foreach (Func f in fns)
                if (Decayed(NoRef(f.Ty.Base!)) is { Kind: TypeKind.Ptr, Base.Kind: TypeKind.Func } pt && ObjectConv(obj, f) != null && pt.Base.Params.Length == args.Count)
                    return CallExprX(XRvalue(CallMethod(f, obj, [], pos)), args, pos);
        }
        Cand? c = BestOf(l, out bool amb);
        if (c == null) throw Err(pos, amb ? $"call of '({TypeText(obj.Ty)}) ({ArgTexts(args)})' is ambiguous" : $"no match for call to '({TypeText(obj.Ty)}) ({ArgTexts(args)})'");
        CheckAccess(c.F.X!.Cls!, c.F.X.Access, pos, "operator()");
        return FromRight(BuildCall(c.F, obj, args, pos));
    }

    private Expr CallSet(Expr callee, List<Expr> args, int pos)
    {
        ExprInfo x = callee.X!;
        List<Func> fns = x.Fns ?? [];
        List<Template> tmpls = x.Tmpls ?? [];
        bool classMember = x.Named != null;
        if (!x.Qualified && !x.NoAdl && !classMember && x.Name != 0)
        {
            fns = [.. fns];
            tmpls = [.. tmpls];
            Adl(x.Name, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(args), fns, tmpls);
            // Iterators are pointers here, which name no namespace: find(v.begin(), v.end(), x) means std's.
            if (fns.Count == 0 && tmpls.Count == 0 && _sfinae == 0 && !_lib && args.Exists(a => a.Ty.IsPtr) && InSpace(_std, x.Name) is { Kind: SK.Func } s) { fns.AddRange(s.Fns ?? []); tmpls.AddRange(s.Tmpls ?? []); }
        }
        Expr? obj = x.Obj;
        Format(x, ref args, pos);
        Cand? c = Resolve(fns, tmpls, args, obj, x.Targs, callee.Pos, default, out bool amb);
        if (c == null && !amb && !classMember && x.Name != 0 && _prog.Runtime.TryGetValue(_names.Name(x.Name), out Func? rf) && !fns.Contains(rf))
        {
            rf.X ??= new FuncInfo { Scope = _root, CLinkage = true, Name = x.Name };
            c = Viable(rf, args, null, default) is { } v ? v : null;
        }
        if (c == null)
        {
            if (!amb) Explained(fns, tmpls, args, obj, x.Targs, callee.Pos, default);
            else if (WhyOn && _sfinae == 0) { var l = new List<Cand>(); Gather(l, fns, tmpls, args, obj, x.Targs, callee.Pos, default); foreach (Cand k in l) Console.Error.WriteLine($"candidate {Pretty(k.F)} at {_map.Describe(k.F.Pos)}"); }
            string n = x.Name != 0 ? _names.Name(x.Name) : "function";
            string full = (x.Named != null ? TypeText(x.Named.Unq) + "::" : "") + n;
            if (amb) throw Err(pos, $"call of overloaded '{full}({ArgTexts(args)})' is ambiguous");
            if (fns.Count == 0 && tmpls.Count == 0) throw Undeclared(n, callee.Pos);
            if (fns.Count == 1 && tmpls.Count == 0 && _sfinae == 0) Explain(fns[0], args, obj, pos);
            throw Err(pos, $"no matching function for call to '{full}({ArgTexts(args)})'");
        }
        Func f = c.F;
        if (f.Runtime && Classify(f.Name, args, pos) is { } test) return test;
        if (f.X!.Cls != null)
        {
            CheckAccess(f.X.Cls, f.X.Access, callee.Pos, f, x.Obj?.Ty ?? x.Named);
            if (!f.X.Static && obj == null) throw Err(pos, $"cannot call member function '{Pretty(f)}' without object");
        }
        return FromRight(BuildCall(f, obj, args, pos, x.Qualified));
    }

    /// <summary>The runtime has isnan and the like for double only: C's are macros, those of C++ take every type.</summary>
    private Expr? Classify(string n, List<Expr> args, int pos)
    {
        if (n is not ("isnan" or "isinf" or "isfinite" or "isnormal" or "signbit" or "fpclassify" or "isgreater" or "isgreaterequal" or "isless" or "islessequal" or "islessgreater" or "isunordered")) return null;
        List<Expr> a = args.ConvertAll(XRvalue);
        if (!a.TrueForAll(e => e.Ty.IsFloat || e.Ty.IsInteger)) return null;
        if (n != "fpclassify") return XCast(FloatTest(n, null, a, pos), CType.Bool, pos);
        // FP_NAN, FP_INFINITE, FP_NORMAL, FP_SUBNORMAL, FP_ZERO
        return FloatTest(n, null, [IntLit(0, pos), IntLit(1, pos), IntLit(4, pos), IntLit(3, pos), IntLit(2, pos), a[0]], pos);
    }

    /// <summary>Why the only function there is does not take these arguments.</summary>
    private void Explain(Func f, List<Expr> args, Expr? obj, int pos)
    {
        CType[] ps = f.Ty.Params;
        if (args.Count > ps.Length && !f.Ty.Variadic) throw Err(pos, $"too many arguments to function '{Pretty(f)}'");
        if (args.Count < ps.Length && !HasDefaultAt(f, args.Count)) throw Err(pos, $"too few arguments to function '{Pretty(f)}'");
        for (int k = 0; k < args.Count && k < ps.Length; k++) if (Implicit(args[k], ps[k]) == null) throw NoConv(args[k], ps[k], args[k].Pos);
        if (obj != null && f.X!.Cls != null && !f.X.Static && ObjectConv(obj, f) == null) throw Err(pos, $"passing '{TypeText(obj.Ty)}' as 'this' argument discards qualifiers");
    }

    // ---- operators ----

    private static bool Overloadable(CType t) => t.Kind == TypeKind.Struct || t.Enum != null;

    private void GatherOp(List<Cand> l, int name, List<Expr> args, int pos, byte order, bool reversed)
    {
        List<Expr> a = reversed ? [args[1], args[0]] : args;
        int at = l.Count;
        if (IsClass(a[0].Ty))
        {
            Complete(a[0].Ty, soft: true);
            if (Info(a[0].Ty).Laid || Info(a[0].Ty).Completing)
                if (MemberOf(a[0].Ty, name) is { Kind: SK.Func } m)
                    Gather(l, m.Fns, m.Tmpls, a.Count > 1 ? [.. a.Skip(1)] : [], a[0], null, pos, default);
        }
        if (_names.Name(name) is not ("operator=" or "operator()" or "operator[]" or "operator->"))
        {
            var fns = new List<Func>();
            var tmpls = new List<Template>();
            if (FindOperator(name) is { } s) { if (s.Fns != null) fns.AddRange(s.Fns); if (s.Tmpls != null) tmpls.AddRange(s.Tmpls); }
            Adl(name, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(a), fns, tmpls);
            Gather(l, fns, tmpls, a, null, null, pos, default);
        }
        for (int k = l.Count - 1; k >= at; k--)
        {
            Cand c = l[k];
            if (order == 0 && !reversed) continue;
            c.Order = order;
            c.Rewritten = true;
            c.Reversed = reversed;
            if (reversed)
            {
                // The same function as written the other way round needs no second candidate.
                (c.Convs[0], c.Convs[1]) = (c.Convs[1], c.Convs[0]);
            }
            if (_names.Name(name) == "operator==" && (reversed || order != 0) && HasNotEqual(c, args)) l.RemoveAt(k);
        }
    }

    /// <summary>An operator== with a matching operator!= is not rewritten.</summary>
    private bool HasNotEqual(Cand c, List<Expr> args)
    {
        FuncInfo x = c.F.X!;
        int ne = N("operator!=");
        Sym? s = x.Cls != null ? MemberOf(x.Cls, ne) : x.Scope.Space is var sp && x.Tmpl != null ? sp.Find(ne) : x.Scope.Space.Find(ne);
        if (s?.Fns != null) foreach (Func f in s.Fns) if (f.X!.Cls == x.Cls && f.Ty.Params.Length == c.F.Ty.Params.Length && f.Ty.Params.Zip(c.F.Ty.Params).All(p => SameType(p.First.Unq, p.Second.Unq))) return true;
        if (s?.Tmpls != null && c.T != null) foreach (Template t in s.Tmpls) if (t.ParamPats.Length == c.T.ParamPats.Length && t.ParamPats.Zip(c.T.ParamPats).All(p => SameType(p.First, p.Second))) return true;
        return false;
    }

    /// <summary>Unqualified lookup that passes over members.</summary>
    private Sym? FindOperator(int name)
    {
        for (Scope? s = _scope; s != null; s = s.Parent)
        {
            if (s.Kind is ScopeKind.Class or ScopeKind.Template or ScopeKind.Enum) continue;
            if (s.Kind == ScopeKind.Namespace)
            {
                if (InSpace(s, name) is { Kind: SK.Func } y) return y;
                continue;
            }
            if (s.Map != null && s.Map.TryGetValue(name, out Sym? f) && f.Kind == SK.Func) return f;
            if (s.Used != null) foreach (Scope u in s.Used) if (InSpace(u, name) is { Kind: SK.Func } y) return y;
        }
        return null;
    }

    private static string OpText(ExprKind op) => op switch
    {
        ExprKind.Add => "+", ExprKind.Sub => "-", ExprKind.Mul => "*", ExprKind.Div => "/", ExprKind.Rem => "%", ExprKind.Shl => "<<", ExprKind.Shr => ">>",
        ExprKind.BitAnd => "&", ExprKind.BitOr => "|", ExprKind.BitXor => "^", ExprKind.Eq => "==", ExprKind.Ne => "!=", ExprKind.Lt => "<", ExprKind.Le => "<=",
        ExprKind.Gt => ">", ExprKind.Ge => ">=", ExprKind.LogAnd => "&&", ExprKind.LogOr => "||", _ => "?",
    };

    /// <summary>A user-defined operator for these operands, called; null: the built-in one is meant.</summary>
    private Expr? UserOp(string op, List<Expr> args, int pos)
    {
        bool any = false, cls = false;
        foreach (Expr a in args) if (a.Kind is not (ExprKind.List or ExprKind.Ovl) && Overloadable(a.Ty)) { any = true; cls |= a.Ty.Kind == TypeKind.Struct; }
        if (!any) return null;
        for (int k = 0; k < args.Count; k++) if (args[k].Kind == ExprKind.Obj && args[k].V!.Place == null && op != "=") { }
        var l = new List<Cand>();
        GatherOp(l, N("operator" + op), args, pos, 0, false);
        if (args.Count == 2)
        {
            if (op == "==") GatherOp(l, N("operator=="), args, pos, 0, true);
            else if (op == "!=") { GatherOp(l, N("operator=="), args, pos, 1, false); GatherOp(l, N("operator=="), args, pos, 1, true); }
            else if (op is "<" or ">" or "<=" or ">=") { GatherOp(l, N("operator<=>"), args, pos, 2, false); GatherOp(l, N("operator<=>"), args, pos, 2, true); }
            else if (op == "<=>") GatherOp(l, N("operator<=>"), args, pos, 0, true);
        }
        if (l.Count == 0 && WhyOn && !_whying && _sfinae == 0) { _whying = true; GatherOp(l, N("operator" + op), args, pos, 0, false); _whying = false; }
        if (l.Count == 0) return null;
        Cand? c = BestOf(l, out bool amb);
        if (amb) { if (!cls) return null; if (WhyOn && _sfinae == 0) foreach (Cand k in l) Console.Error.WriteLine($"candidate {Pretty(k.F)} at {_map.Describe(k.F.Pos)}"); throw Err(pos, $"ambiguous overload for 'operator{op}' (operand types are {string.Join(" and ", args.Select(a => $"'{ArgTexts([a])}'"))})"); }
        // Among enumerations and numbers the built-in operator competes: it promotes exactly the enumerations.
        if (!cls && Array.Exists(c!.Convs, x => x!.Rank > 0)) return null;
        if (cls && c!.Convs.Length > 0 && Array.Exists(c.Convs, x => x!.Rank >= 3) && !FitsBetter(c, args) && BuiltinFits(args, args.Count == 2 && op[^1] == '=' && op is not ("==" or "!=" or "<=" or ">=")) && op is not ("=" or "[]" or "->" or ",")) return null;
        Func f = c!.F;
        if (c.Reversed) args = [args[1], args[0]];
        bool assigns = args.Count == 2 && op[^1] == '=' && op is not ("==" or "!=" or "<=" or ">=");
        if (assigns && HasEffects(args[0]) && HasEffects(args[1])) return AssignCall(f, args, op, pos);
        Expr r;
        if (f.X!.Cls != null && !f.X.Static)
        {
            CheckAccess(f.X!.Cls!, f.X.Access, pos, f, args[0].Ty);
            r = BuildCall(f, args[0], [.. args.Skip(1)], pos);
        }
        else if (f.X.Cls != null) r = BuildCall(f, args[0], [.. args.Skip(1)], pos);
        else r = BuildCall(f, null, args, pos);
        if (c.Order == 1) return XNot(r, pos);
        if (c.Order == 2 || (op == "<=>" && c.Reversed))
        {
            Expr zero = IntLit(0, pos);
            zero.X = new ExprInfo { NullLit = true };
            if (op == "<=>") return XBinaryOp("<=>", zero, r, pos);
            return c.Reversed ? XBinaryOp(op, zero, r, pos) : XBinaryOp(op, r, zero, pos);
        }
        return r;
    }

    /// <summary>A call of an assignment operator: its right operand is evaluated first.</summary>
    private Expr AssignCall(Func f, List<Expr> args, string op, int pos)
    {
        FuncInfo x = f.X!;
        bool member = x.Cls != null && !x.Static && !x.Xobj;
        if (x.Cls != null) CheckAccess(x.Cls, x.Access, pos, "operator" + op);
        if (x.AutoRet) NeedType(f);
        CType p = f.Ty.Params[member ? 0 : 1];
        Expr r = Coerce(args[1], p, pos), first;
        if (IsRef(p))
        {
            var (set, v) = Once(PtrValue(r, pos));
            first = set;
            r = DerefOf(VarRef(v, pos), pos);
            r.XVal = p.Kind == TypeKind.RRef;
        }
        else if (IsClass(p)) return member ? BuildCall(f, args[0], [r], pos) : BuildCall(f, null, [args[0], r], pos);
        else
        {
            var (set, v) = Once(ParamValue(r, p));
            first = set;
            r = VarRef(v, pos);
        }
        return Before(first, member ? BuildCall(f, args[0], [r], pos) : BuildCall(f, null, [args[0], r], pos));
    }

    /// <summary>Whether the function takes an object as it is, which the built-in operator would convert, and converts none that the other would not.</summary>
    private static bool FitsBetter(Cand c, List<Expr> args)
    {
        bool better = false;
        for (int k = 0; k < args.Count && k < c.Convs.Length; k++)
        {
            if (IsClass(args[k].Ty)) better |= c.Convs[k]!.Rank < 3;
            else if (c.Convs[k]!.Rank >= 3) return false;
        }
        return better;
    }

    /// <summary>Whether the operands convert to numbers or pointers with no more than a conversion function.</summary>
    private bool BuiltinFits(List<Expr> args, bool assigns = false)
    {
        foreach (Expr a in args)
        {
            if (a.Kind is ExprKind.List or ExprKind.Ovl) return false;
            if (!IsClass(a.Ty)) continue;
            var fns = new List<Func>();
            Conversions(a.Ty, fns, []);
            if (!fns.Exists(f => !f.X!.Explicit && NoRef(f.Ty.Base!).IsScalar && (!assigns || a != args[0] || f.Ty.Base!.Kind == TypeKind.Ref))) return false;
        }
        return true;
    }

    /// <summary>A class operand of a built-in operator, by its conversion function.</summary>
    private Expr ScalarOperand(Expr e, string op, int pos, CType? like = null)
    {
        if (!IsClass(e.Ty)) return e;
        var fns = new List<Func>();
        Conversions(e.Ty, fns, []);
        Func? one = null;
        int score = -1;
        bool amb = false;
        foreach (Func f in fns)
        {
            if (f.X!.Explicit && IsExplicit(f)) continue;
            if (f.X.AutoRet) NeedType(f);
            CType t = Decayed(NoRef(f.Ty.Base!));
            if (!t.IsScalar || ObjectConv(e, f) == null) continue;
            int s = like != null && SameType(t, Decayed(like)) ? 3 : like != null && t.IsArith && like.IsArith ? 1 : like is { IsPtr: true } == t.IsPtr ? 1 : 0;
            if (s == score && one != null)
            {
                int c = CompareIcs(ObjectConv(e, f)!, ObjectConv(e, one)!);
                if (c < 0) (one, amb) = (f, false);
                else if (c == 0 && !SameType(NoRef(one.Ty.Base!).Unq, NoRef(f.Ty.Base!).Unq)) amb = true;
            }
            if (s > score) { (one, score, amb) = (f, s, false); }
        }
        if (one == null && like is { Kind: TypeKind.Ptr or TypeKind.MemPtr or TypeKind.Array }) one = ConversionTo(e.Ty, Decayed(like), pos);
        if (one == null || amb) throw Err(pos, $"no match for 'operator{op}' (operand type '{TypeText(e.Ty)}')");
        return CallMethod(one, e, [], pos);
    }

    /// <summary>A class on the left of a built-in assignment or increment, by its conversion function to a reference.</summary>
    private Expr? AssignableOperand(Expr e, int pos)
    {
        var fns = new List<Func>();
        Conversions(e.Ty, fns, []);
        Func? one = null;
        foreach (Func f in fns)
        {
            if (f.X!.Explicit && IsExplicit(f)) continue;
            if (f.X.AutoRet) NeedType(f);
            if (f.Ty.Base is not { Kind: TypeKind.Ref } t || (CvOf(t.Base!) & Quals.Const) != 0 || !t.Base!.IsScalar || ObjectConv(e, f) is not { } c) continue;
            int order = one == null ? -1 : CompareIcs(c, ObjectConv(e, one)!);
            if (order == 0) return null;
            if (order < 0) one = f;
        }
        return one == null ? null : CallMethod(one, e, [], pos);
    }
}
