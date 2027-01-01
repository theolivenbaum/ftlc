using Ftlc.Support;

namespace Ftlc.Front;

// What the compiler adds to classes: special members, destruction, virtual tables, thunks, type information.
public sealed partial class Parser
{
    // ---- special members ----

    /// <summary>A null pointer's object: something of a type to ask overload resolution about.</summary>
    private static Expr Probe(CType t, bool lvalue) => new(ExprKind.Deref, t, 0) { A = new Expr(ExprKind.Int, t.Ptr, 0), XVal = !lvalue };

    /// <summary>The constructor or assignment that a class's own special members use for a base or member of type <paramref name="m"/>.</summary>
    private Func? SpecialFn(CType m, Synth k, bool constSrc = true)
    {
        Complete(m, soft: true);
        ClassInfo x = Info(m);
        CType q = m.Unq, src = constSrc ? q.With(Quals.Const) : q;
        bool amb;
        switch (k)
        {
            case Synth.DefaultCtor: return DefaultCtor(q);
            case Synth.CopyCtor: return Resolve(x.Ctors, x.CtorTmpls, [Probe(src, true)], null, null, P, new ResolveOptions { Class = q }, out amb)?.F;
            case Synth.MoveCtor: return Resolve(x.Ctors, x.CtorTmpls, [Probe(q, false)], null, null, P, new ResolveOptions { Class = q }, out amb)?.F;
            case Synth.Dtor: return x.Dtor;
            default:
            {
                Sym? s = MemberOf(q, N("operator="));
                return Resolve(s?.Fns, s?.Tmpls, [k == Synth.CopyAssign ? Probe(src, true) : Probe(q, false)], Probe(q, true), null, P, default, out amb)?.F;
            }
        }
    }

    private static Synth BodyKind(Func f) => f.X!.Synth;

    /// <summary>What a special member of a base or member can do.</summary>
    private Can Ability(CType m, Synth k)
    {
        while (m.Kind == TypeKind.Array) m = m.Base!;
        if (!IsClass(m)) return new Can(true, true, true);
        ClassInfo x = Info(m);
        ref Can? c = ref x.Specials[k - Synth.DefaultCtor];
        if (c != null) return c;
        Func? f;
        _sfinae++;
        try { f = SpecialFn(m, k); if (f == null && k is Synth.CopyCtor or Synth.CopyAssign) { f = SpecialFn(m, k, false); if (f != null) return c = new Can(!f.X!.Deleted, f.X.Synth == k && TrivialFlag(x, k), false, false); } }
        catch (CompileError e) when (!e.Fatal) { f = null; }
        finally { _sfinae--; }
        if (f == null) return x.Laid ? c = new Can(k == Synth.Dtor, k == Synth.Dtor, k == Synth.Dtor) : new Can(k == Synth.Dtor, false, false);
        FuncInfo y = f.X!;
        bool trivial = (y.Synth == k || (y.Synth is Synth.CopyCtor && k == Synth.MoveCtor) || (y.Synth == Synth.CopyAssign && k == Synth.MoveAssign)) && TrivialFlag(x, y.Synth);
        return c = new Can(!y.Deleted && y.Access == 0, trivial, false, !(y.Synth == k || k is Synth.CopyCtor or Synth.CopyAssign) || f.Ty.Params.Length == 0 || (CvOf(NoRef(f.Ty.Params[0])) & Quals.Const) != 0 || !IsRef(f.Ty.Params[0]));
    }

    private static bool TrivialFlag(ClassInfo x, Synth k) => k switch
    {
        Synth.DefaultCtor => x.TrivialDefault, Synth.CopyCtor => x.TrivialCopy, Synth.MoveCtor => x.TrivialMove, Synth.CopyAssign => x.TrivialAssign,
        Synth.MoveAssign => x.TrivialMoveAssign, _ => x.TrivialDtor,
    };

    private bool Trivially(CType cls, Synth k) => TrivialFlag(Info(cls), k);

    /// <summary>Copied by its bytes, and never destroyed: what '...' and registers may take.</summary>
    private bool TrivialToPass(CType t) => !IsClass(t) || Info(t) is { TrivialDtor: true } x && (x.TrivialCopy || x.TrivialMove);

    /// <summary>For lowering: an object of the class may be passed as its members.</summary>
    public bool MayMove(CType t)
    {
        if (Info(t) is not { TrivialDtor: true } x || x.Dtor is { X.Deleted: true }) return false;
        bool any = false;
        foreach (Synth k in (ReadOnlySpan<Synth>)[Synth.CopyCtor, Synth.MoveCtor])
        {
            if (!Ability(t.Unq, k).Ok) continue;
            if (!Trivially(t.Unq, k)) return false;
            any = true;
        }
        return any;
    }

    private Func NewSpecial(CType cls, Synth k, CType fn)
    {
        ClassInfo x = Info(cls);
        int name = k is Synth.DefaultCtor or Synth.CopyCtor or Synth.MoveCtor ? x.Name : k == Synth.Dtor ? N("~") : N("operator=");
        var f = new Func
        {
            Name = k == Synth.Dtor ? "~" + cls.Struct!.Name : name == 0 ? cls.Struct!.Name : _names.Name(name), Ty = fn, Pos = x.Pos, Inline = true, Static = true,
            X = new FuncInfo { Name = name, Scope = x.Scope, Cls = cls, Ctor = k is Synth.DefaultCtor or Synth.CopyCtor or Synth.MoveCtor, Dtor = k == Synth.Dtor, Synth = k, Constexpr = true, Make = SynthBody, Defaulted = true },
        };
        f.X.This = new Var { Name = "this", Ty = x.Ty.Ptr, Pos = f.Pos, X = new VarInfo { Owner = f } };
        f.Params = [f.X.This, .. fn.Params.Select(p => new Var { Name = "", Ty = p, Pos = f.Pos, X = new VarInfo { Owner = f } })];
        _prog.Funcs.Add(f);
        return f;
    }

    /// <summary>= default</summary>
    private void SynthesizeDefault(Func f, int pos)
    {
        FuncInfo x = f.X!;
        if (x.Cls == null || (!x.Ctor && !x.Dtor && _names.Name(x.Name) != "operator="))
        {
            string n = f.Name;
            if (!n.StartsWith("operator", StringComparison.Ordinal)) throw Err(pos, $"'{Pretty(f)}' cannot be defaulted");
            x.Synth = Synth.Compare;
            x.Make = SynthBody;
            x.Constexpr = true;
            f.Inline = true;
            if (n == "operator<=>")
            {
                // It brings an operator== with it, when the class declares none.
                CType cls = x.Cls ?? NoRef(f.Ty.Params[0]).Unq;
                if (IsClass(cls)) Info(cls).DefaultDone = true;
            }
            if (x.AutoRet) { }
            return;
        }
        CType c = x.Cls;
        CType[] ps = f.Ty.Params;
        x.Synth = x.Dtor ? Synth.Dtor : x.Ctor ? ps.Length == 0 || NoRef(ps[0]).Struct != c.Struct ? Synth.DefaultCtor : ps[0].Kind == TypeKind.RRef ? Synth.MoveCtor : Synth.CopyCtor
            : ps[0].Kind == TypeKind.RRef ? Synth.MoveAssign : Synth.CopyAssign;
        x.Make = SynthBody;
        x.Constexpr = true;
        ClassInfo i = Info(c);
        if (i.Laid) { x.UserProvided = true; SettleSpecial(c, i, f); if (x.Deleted) throw Err(pos, $"'{Pretty(f)}' is implicitly deleted because the default definition would be ill-formed"); if (!_lib) NeedBody(f); }
        if (!x.NoexceptAt.Has) x.NoThrowKnown = false;
    }

    private void DeclareSpecials(CType cls)
    {
        ClassInfo x = Info(cls);
        CType q = x.Ty, cr = RefTo(q.With(Quals.Const), false), rr = RefTo(q, true);
        bool noCtor = x.Ctors.TrueForAll(c => c.X!.Synth == Synth.InheritCtor) && x.CtorTmpls.TrueForAll(t => t.InheritedFrom != null);
        bool userCopyAny = x.UserCopy || x.UserMove || x.UserCopyAssign || x.UserMoveAssign;
        x.TrivialDtor = x.TrivialDefault = x.TrivialCopy = x.TrivialMove = x.TrivialAssign = x.TrivialMoveAssign = true;
        x.UserCtor = !noCtor || x.CtorTmpls.Count > 0 || x.Ctors.Count > 0;
        if (x.Lambda) x.UserCtor = x.Aggregate = false;
        // The destructor first: constructors' deletion depends on it.
        if (x.Dtor == null)
        {
            Func d = NewSpecial(cls, Synth.Dtor, FnType(CType.Void, [], false, 0, 0, true));
            d.X!.NoThrowKnown = true;
            d.X.Virtual = x.Bases.Exists(b => Info(b.Ty).Dtor!.X!.Virtual);
            x.Dtor = d;
        }
        SettleSpecial(cls, x, x.Dtor);
        if (noCtor)
        {
            x.Ctors.RemoveAll(c => c.Ty.Params.Length == 0);        // an inherited one
            Func f = NewSpecial(cls, Synth.DefaultCtor, FnType(CType.Void, [], false));
            f.X!.Deleted = x.Captures;
            x.Ctors.Insert(0, f);
        }
        if (!x.UserCopy)
        {
            bool cst = SourceConst(x, cls, Synth.CopyCtor);
            Func f = NewSpecial(cls, Synth.CopyCtor, FnType(CType.Void, [cst ? cr : RefTo(q, false)], false));
            if (x.UserMove || x.UserMoveAssign) f.X!.Deleted = true;
            x.Ctors.Add(f);
        }
        if (!userCopyAny && !x.UserDtor) x.Ctors.Add(NewSpecial(cls, Synth.MoveCtor, FnType(CType.Void, [rr], false)));
        int eq = N("operator=");
        Sym? y = x.Scope.Find(eq);
        if (y == null) y = x.Scope.Put(eq, new Sym { Kind = SK.Func, Fns = [], User = true });
        y.Fns ??= [];
        if (!x.UserCopyAssign)
        {
            bool cst = SourceConst(x, cls, Synth.CopyAssign);
            Func f = NewSpecial(cls, Synth.CopyAssign, FnType(RefTo(q, false), [cst ? cr : RefTo(q, false)], false));
            if (x.UserMove || x.UserMoveAssign || (x.Lambda && cls.Struct!.Fields.Count > 0)) f.X!.Deleted = true;
            if (x.Bases.Count > 0 && Overridden(cls, f) != null) f.X!.Virtual = true;
            y.Fns.Add(f);
        }
        if (!userCopyAny && !x.UserDtor && !(x.Lambda && cls.Struct!.Fields.Count > 0)) y.Fns.Add(NewSpecial(cls, Synth.MoveAssign, FnType(RefTo(q, false), [rr], false)));
        foreach (Func f in x.Ctors.ToArray())
        {
            if (f.X!.Synth is Synth.DefaultCtor or Synth.CopyCtor or Synth.MoveCtor) SettleSpecial(cls, x, f);
            else if (f.Ty.Params.Length == 0 || HasDefaultAt(f, 0)) x.TrivialDefault = false;
            if (f.X.Synth == Synth.None && f.Ty.Params.Length > 0 && NoRef(f.Ty.Params[0]).Struct == cls.Struct && (f.Ty.Params.Length == 1 || HasDefaultAt(f, 1)))
            { if (f.Ty.Params[0].Kind == TypeKind.RRef) x.TrivialMove = f.X.Deleted && x.TrivialMove; else x.TrivialCopy = f.X.Deleted && x.TrivialCopy; }
        }
        if (!x.Ctors.Exists(f => f.X!.Synth == Synth.DefaultCtor || f.Ty.Params.Length == 0)) x.TrivialDefault = false;
        foreach (Func f in y.Fns.ToArray())
        {
            if (f.X!.Synth is Synth.CopyAssign or Synth.MoveAssign && f.X.Cls == cls) SettleSpecial(cls, x, f);
            else if (f.X.Cls == cls && f.Ty.Params.Length == 1 && NoRef(f.Ty.Params[0]).Struct == cls.Struct) { if (f.Ty.Params[0].Kind == TypeKind.RRef) x.TrivialMoveAssign = f.X.Deleted && x.TrivialMoveAssign; else x.TrivialAssign = f.X.Deleted && x.TrivialAssign; }
        }
        // A move that would be deleted is not there: copies are made.
        x.Ctors.RemoveAll(f => f.X!.Synth == Synth.MoveCtor && f.X.Deleted && f.X.UserProvided == false && !f.X.InClass);
        y.Fns.RemoveAll(f => f.X!.Synth == Synth.MoveAssign && f.X.Deleted && !f.X.InClass && f.X.Cls == cls);
        if (!x.Ctors.Exists(f => f.X!.Synth == Synth.MoveCtor || x.UserMove)) x.TrivialMove = x.TrivialCopy;
        if (!y.Fns.Exists(f => f.X!.Synth == Synth.MoveAssign || x.UserMoveAssign)) x.TrivialMoveAssign = x.TrivialAssign;
        DefaultedEquality(cls, x);
        BuildSlots(cls, x);
    }

    /// <summary>A defaulted &lt;=&gt; declares a defaulted ==.</summary>
    private void DefaultedEquality(CType cls, ClassInfo x)
    {
        if (!x.DefaultDone) return;
        int eq = N("operator==");
        if (x.Scope.Find(eq) is { Kind: SK.Func, Fns.Count: > 0 }) return;
        if (x.Friends?.Any(q => q is Func { X: { } qx } && qx.Name == eq || q is Template qt && qt.Name == eq) == true) return;
        var f = new Func
        {
            Name = "operator==", Ty = FnType(CType.Bool, [RefTo(x.Ty.With(Quals.Const), false)], false, Quals.Const), Pos = x.Pos, Inline = true, Static = true,
            X = new FuncInfo { Name = eq, Scope = x.Scope, Cls = cls, Synth = Synth.Compare, Constexpr = true, Make = SynthBody, Defaulted = true, NoThrowKnown = true },
        };
        f.X.This = new Var { Name = "this", Ty = x.Ty.With(Quals.Const).Ptr, Pos = f.Pos, X = new VarInfo { Owner = f } };
        f.Params = [f.X.This, new Var { Name = "", Ty = f.Ty.Params[0], Pos = f.Pos, X = new VarInfo { Owner = f } }];
        _prog.Funcs.Add(f);
        x.Scope.Put(eq, new Sym { Kind = SK.Func, Fns = [f], User = true });
    }

    private bool SourceConst(ClassInfo x, CType cls, Synth k)
    {
        foreach (BaseInfo b in x.Bases) if (!Ability(b.Ty, k).Const) return false;
        foreach (Field f in cls.Struct!.Fields) if (!Ability(f.Ty, k).Const) return false;
        return true;
    }

    /// <summary>Finds out whether a defaulted special member is deleted, and whether it is trivial.</summary>
    private void SettleSpecial(CType cls, ClassInfo x, Func f)
    {
        FuncInfo y = f.X!;
        Synth k = y.Synth;
        if (k == Synth.None) { if (y.Dtor) x.TrivialDtor = false; return; }
        bool ok = !y.Deleted, trivial = !y.UserProvided;
        bool copy = k is Synth.CopyCtor or Synth.CopyAssign, assign = k is Synth.CopyAssign or Synth.MoveAssign, ctor = k is Synth.DefaultCtor or Synth.CopyCtor or Synth.MoveCtor;
        if (y.Virtual) trivial = false;
        if (k != Synth.Dtor && x.Polymorphic) trivial = false;
        if (x.VBases.Count > 0) trivial = false;
        void Sub(CType t, bool isBase, Field? m)
        {
            Can a = Ability(t, k);
            CType e = t;
            while (e.Kind == TypeKind.Array) e = e.Base!;
            bool good = a.Ok;
            if (!good && IsClass(e))
            {
                // A protected or private one may still do for a derived class or friend.
                Func? g = null;
                _sfinae++;
                try { g = SpecialFn(e, k); } catch (CompileError er) when (!er.Fatal) { } finally { _sfinae--; }
                good = g != null && !g.X!.Deleted && (g.X.Access == 0 || (g.X.Access == 1 && isBase) || Befriended(Info(e), cls));
            }
            if (k == Synth.DefaultCtor && m != null)
            {
                if (m.X!.Init.Has) { trivial = false; return; }
                if (IsRef(t)) { ok = false; return; }
                if ((CvOf(t) & Quals.Const) != 0 && !(IsClass(e) && (Info(e).UserCtor || NoScalars(e)))) ok = false;
            }
            if (assign && m != null && (IsRef(t) || ((CvOf(t) & Quals.Const) != 0))) { ok = false; return; }
            if (k == Synth.CopyCtor && t.Kind == TypeKind.RRef) { ok = false; return; }
            if (x.Union && IsClass(e) && !a.Trivial) { ok = false; return; }
            if (!good) ok = false;
            if (!a.Trivial) trivial = false;
            if (ctor && IsClass(e) && Info(e).Dtor is { X.Deleted: true }) ok = false;
        }
        foreach (BaseInfo b in x.Bases) if (!(b.Virtual && x.Abstract && ctor)) Sub(b.Ty, true, null);     // an abstract class makes no virtual bases
        bool anyInit = x.Union && cls.Struct!.Fields.Exists(HasInit);
        foreach (Field m in cls.Struct!.Fields) if (!(anyInit && k == Synth.DefaultCtor)) Sub(m.Ty, false, m);
        if (anyInit && k == Synth.DefaultCtor) trivial = false;
        _ = copy;
        if (!ok) y.Deleted = true;
        y.TrivialBody = trivial;
        switch (k)
        {
            case Synth.DefaultCtor: x.TrivialDefault = trivial; break;
            case Synth.CopyCtor: x.TrivialCopy = trivial; break;
            case Synth.MoveCtor: x.TrivialMove = trivial; break;
            case Synth.CopyAssign: x.TrivialAssign = trivial; break;
            case Synth.MoveAssign: x.TrivialMoveAssign = trivial; break;
            case Synth.Dtor: x.TrivialDtor = trivial; break;
        }
    }

    private static bool HasInit(Field m) => m.X?.Init.Has == true || (m.Name == 0 && m.Ty is { Kind: TypeKind.Struct, Struct: { } s } && s.Fields.Exists(HasInit));

    private static bool NoScalars(CType t) => t.Struct!.Fields.TrueForAll(f => f.X?.Init.Has == true || (IsClass(f.Ty) && NoScalars(f.Ty)));

    /// <summary>Whether a compiler-made member throws nothing: when none of those it calls does.</summary>
    private bool SynthNoThrow(Func f)
    {
        FuncInfo y = f.X!;
        ClassInfo x = Info(y.Cls ?? NoRef(f.Ty.Params[0]));
        if (y.Synth == Synth.Compare) return false;
        Synth kind = y.Dtor ? Synth.Dtor : y.Synth == Synth.InheritCtor ? Synth.DefaultCtor : y.Synth;
        bool One(CType t, Field? m)
        {
            while (t.Kind == TypeKind.Array) t = t.Base!;
            if (y.Synth is Synth.DefaultCtor or Synth.InheritCtor && m is { X.Init.Has: true })
            {
                return At(m.X!.Init, x.Scope, () =>
                {
                    _fn = null; _state = null; _pat = false;
                    return Unevaluated(() => WithThisValue(x.Ty, () => !MayThrow(K == Tok.LBrace ? InitFrom(m.Ty, BracedList(), P, true) : InitFrom(m.Ty, AfterAssign(), P, false))));
                });
            }
            if (!IsClass(t)) return true;
            if (y.Synth == Synth.InheritCtor && m == null && t.Struct == y.Of!.X!.Cls!.Struct) return IsNoThrow(y.Of);
            Func? g = kind == Synth.Dtor ? Info(t).Dtor : SpecialFn(t, kind);
            return g == null || IsNoThrow(g);
        }
        foreach (BaseInfo b in x.Bases) if (!One(b.Ty, null)) return false;
        foreach (BaseInfo b in x.VBases) if (!One(b.Ty, null)) return false;
        foreach (Field m in x.Ty.Struct!.Fields) if (!One(m.Ty, m)) return false;
        return true;
    }

    private Expr AfterAssign() { Expect(Tok.Assign); return K == Tok.LBrace ? BracedList() : XAssignment(); }

    private T WithThisValue<T>(CType cls, Func<T> read)
    {
        Expr? old = _this;
        var v = new Var { Name = "this", Ty = cls.Ptr };
        _this = new Expr(ExprKind.Var, v.Ty, P) { V = v };
        try { return read(); }
        finally { _this = old; }
    }

    // ---- objects' parts ----

    private Expr FieldOf(Expr obj, Field f, int pos)
    {
        CType t = f.Ty;
        if (IsRef(t)) return new Expr(ExprKind.Deref, t.Base!, pos) { A = new Expr(ExprKind.Member, t.Base!.Ptr, pos) { A = obj, Fld = f }, X = new ExprInfo { RefTy = t } };
        Quals q = obj.Ty.Q & (Quals.Const | Quals.Volatile);
        if (f.X is { Mutable: true }) q &= ~Quals.Const;
        return new Expr(ExprKind.Member, AddQ(t, q), pos) { A = obj, Fld = f, XVal = !IsLv(obj) };
    }

    /// <summary>The pointer in a reference member, to set it.</summary>
    private static Expr RefField(Expr obj, Field f, int pos) => new(ExprKind.Member, f.Ty.Base!.Ptr, pos) { A = obj, Fld = f };

    private static Expr BaseAt(Expr thisPtr, CType b, long off, int pos) => DerefOf(PtrAdd(CopyLvalue(thisPtr, pos), off, b.Unq.Ptr, pos), pos);

    // ---- destruction ----

    /// <summary>The destructor's call on an lvalue without side effects; null when there is nothing to do.</summary>
    private Expr? Destroy(Expr o, int pos, bool complete = true)
    {
        CType t = o.Ty;
        if (t.Kind == TypeKind.Array)
        {
            CType e = t;
            while (e.Kind == TypeKind.Array) e = e.Base!;
            if (!IsClass(e)) return null;
            Complete(e);
            if (Info(e).TrivialDtor && !Info(e).Dtor!.X!.Deleted) return null;
            long n = e.Size == 0 ? 0 : t.Size / e.Size;
            return DestroyMany(new Expr(ExprKind.Cast, e.Unq.Ptr, pos) { A = MakeAddr(CopyLvalue(o, pos), pos) }, IntLit(n, pos, CType.Long), pos);
        }
        if (!IsClass(t)) return null;
        ClassInfo x = Info(t);
        if (x.Dtor == null) return null;
        if (x.Dtor.X!.Deleted) throw Err(pos, $"use of deleted function '{Pretty(x.Dtor)}'");
        if (x.Dtor.X.Access != 0) CheckAccess(t, x.Dtor.X.Access, pos, x.Dtor);
        if (x.TrivialDtor) return null;
        return DtorCall(MakeAddr(CopyLvalue(o, pos), pos), t, pos, complete);
    }

    private Expr DtorCall(Expr p, CType t, int pos, bool complete)
    {
        Func d = Info(t).Dtor!;
        if (_unevaluated == 0) Refer(d);
        var a = new List<Expr> { new(ExprKind.Cast, d.X!.This!.Ty.Unq, pos) { A = p } };
        if (NeedsComplete(d)) a.Add(new Expr(ExprKind.Int, CType.Void.Ptr, pos) { I = complete ? 1 : 0 });
        return new Expr(ExprKind.Call, CType.Void, pos) { A = new Expr(ExprKind.FuncRef, CallTyOf(d).Ptr, pos) { Fn = d }, Args = [.. a], Throws = !IsNoThrow(d) };
    }

    /// <summary>Destroys n objects at p, the last first.</summary>
    private Expr DestroyMany(Expr p, Expr n, int pos, bool again = false)
    {
        CType e = p.Ty.Base!;
        var (s0, b) = Once(p);
        var (s1, k) = Once(XCast(n, CType.Long, pos));
        Expr at = new(ExprKind.Deref, e, pos) { A = Binary(ExprKind.Add, VarRef(b, pos), VarRef(k, pos), pos) };
        var body = new Stmt(StmtKind.Block, pos) { Items = [new Stmt(StmtKind.Expr, pos) { E = IncDec(VarRef(k, pos), -1, false, pos) }, new Stmt(StmtKind.Expr, pos) { E = DtorCall(MakeAddr(at, pos), e, pos, true) }] };
        var loop = new Stmt(StmtKind.While, pos) { E = new Expr(ExprKind.Gt, CType.Int, pos) { A = VarRef(k, pos), B = IntLit(0, pos, CType.Long) }, Body = body };
        var items = new List<Stmt> { new(StmtKind.Expr, pos) { E = s0 }, new(StmtKind.Expr, pos) { E = s1 }, loop };
        // One that throws does not spare the others.
        if (!again && MayThrow(body)) items.Insert(2, new Stmt(StmtKind.Cleanup, pos) { E = DestroyMany(VarRef(b, pos), VarRef(k, pos), pos, true), Lo = 1 });
        return new Expr(ExprKind.StmtExpr, CType.Void, pos) { Body = new Stmt(StmtKind.Block, pos) { Items = items } };
    }

    /// <summary>Makes elements from..n of an array of class type, one after the other; when one throws, those that are there go.</summary>
    private Expr ConstructMany(Expr p, Expr n, long from, int pos, Func<Expr, Expr> one)
    {
        CType e = p.Ty.Base!;
        var (s0, b) = Once(p);
        var (s1, c) = Once(XCast(n, CType.Long, pos));
        var (s2, k) = Once(IntLit(from, pos, CType.Long));
        Expr At() => new(ExprKind.Deref, e, pos) { A = Binary(ExprKind.Add, VarRef(b, pos), VarRef(k, pos), pos) };
        // The element's address in a variable: its construction may mention it often.
        var (s3, el) = Once(MakeAddr(At(), pos));
        // It counts from when its constructor returns: a temporary's destructor may throw after that.
        Expr make = MakeFullOf(() => new Expr(ExprKind.Comma, CType.Void, pos) { A = ToVoid(one(DerefOf(VarRef(el, pos), pos)), pos), B = ToVoid(IncDec(VarRef(k, pos), 1, false, pos), pos) });
        var body = new Stmt(StmtKind.Block, pos) { Items = [new Stmt(StmtKind.Expr, pos) { E = s3 }, new Stmt(StmtKind.Expr, pos) { E = make }] };
        var loop = new Stmt(StmtKind.While, pos) { E = new Expr(ExprKind.Lt, CType.Int, pos) { A = VarRef(k, pos), B = VarRef(c, pos) }, Body = body };
        var items = new List<Stmt> { new(StmtKind.Expr, pos) { E = s0 }, new(StmtKind.Expr, pos) { E = s1 }, new(StmtKind.Expr, pos) { E = s2 } };
        if (IsClass(e) && !Info(e).TrivialDtor && MayThrow(make)) items.Add(new Stmt(StmtKind.Cleanup, pos) { E = DestroyMany(VarRef(b, pos), VarRef(k, pos), pos), Lo = 1 });
        items.Add(loop);
        return new Expr(ExprKind.StmtExpr, CType.Void, pos) { Body = new Stmt(StmtKind.Block, pos) { Items = items } };
    }

    // ---- virtual functions ----

    private static Expr VptrOf(Expr p, CType cls, int pos) => new(ExprKind.Deref, CType.Void.Ptr, pos) { A = new Expr(ExprKind.Cast, CType.Void.Ptr.Ptr, pos) { A = p } };

    /// <summary>The virtual functions a class declares, in order.</summary>
    private static IEnumerable<Func> OwnVirtuals(CType cls, ClassInfo x)
    {
        var l = new List<Func>();
        foreach (Sym s in x.Scope.Map?.Values ?? Enumerable.Empty<Sym>())
            if (s is { Kind: SK.Func, Fns: { } fns }) foreach (Func f in fns) if (f.X is { Virtual: true, Dtor: false } i && i.Cls == cls) l.Add(f);
        foreach (Func f in x.Convs) if (f.X!.Virtual && f.X.Cls == cls) l.Add(f);
        if (x.Dtor is { X.Virtual: true } d) l.Add(d);
        l.Sort((a, b) => a.Pos.CompareTo(b.Pos));
        return l;
    }

    private static bool Overrides(Func f, Func g) => f.X!.Dtor ? g.X!.Dtor : !g.X!.Dtor && (f.X.Conv ? g.X.Conv && SameType(f.Ty.Base!, g.Ty.Base!) : f.X.Name == g.X.Name && !g.X.Conv) && SameSig(f.Ty, g.Ty, false);

    private void BuildSlots(CType cls, ClassInfo x)
    {
        if (!x.Polymorphic) return;
        x.VTable.Clear();        // the second time, implicit members are there too: a destructor may make the class a concrete one
        x.Abstract = false;
        if (x.Primary != null) x.VTable.AddRange(Info(x.Primary.Ty).VTable);
        foreach (Func f in OwnVirtuals(cls, x))
        {
            int slot = -1;
            // Where the result must be adjusted, callers through the base keep its slot, and those through this class get their own.
            for (int k = 0; k < x.VTable.Count; k++) if (Overrides(f, x.VTable[k]) && RetFix(x.VTable[k], f) == null) { x.VTable[k] = f; if (slot < 0) slot = k; }
            if (slot < 0) { slot = x.VTable.Count; x.VTable.Add(f); }
            f.X!.VSlot = slot;
        }
        foreach (var (s, off) in Subobjects(cls))
        {
            foreach (Func g in Info(s).VTable) if (Overrider(cls, s, off, g).F.X!.Pure) { x.Abstract = true; return; }
        }
    }

    /// <summary>Every base subobject of a complete object with its offset, the class itself first.</summary>
    private static List<(CType T, long Off)> Subobjects(CType cls)
    {
        var l = new List<(CType, long)>();
        ClassInfo x = Info(cls);
        void Walk(CType t, long off)
        {
            l.Add((t, off));
            foreach (BaseInfo b in Info(t).Bases) if (!b.Virtual) Walk(b.Ty, off + b.Offset);
        }
        Walk(cls, 0);
        foreach (BaseInfo v in x.VBases) Walk(v.Ty, v.Offset);
        return l;
    }

    private static long VOffset(ClassInfo x, CType v) { foreach (BaseInfo b in x.VBases) if (b.Ty.Struct == v.Struct) return b.Offset; return 0; }

    /// <summary>The final overrider of a slot of the subobject S at an offset in a complete object of class C, and where its class is.</summary>
    private static (Func F, long Off) Overrider(CType c, CType s, long at, Func slot, CType? full = null, long start = 0)
    {
        ClassInfo cx = Info(full ?? c);
        var found = new List<(Func F, long Off, CType D)>();
        // Whether the subobject is inside D at off; on the way out the overriders are noted.
        bool Walk(CType d, long off)
        {
            bool has = d.Struct == s.Struct && off == at;
            foreach (BaseInfo b in Info(d).Bases) has |= Walk(b.Ty, b.Virtual ? VOffset(cx, b.Ty) : off + b.Offset);
            if (has && !(d.Struct == s.Struct && off == at))
                foreach (Func f in OwnVirtuals(d, Info(d))) if (Overrides(f, slot) && !found.Exists(q => q.F == f && q.Off == off)) found.Add((f, off, d));
            return has;
        }
        Walk(c, start);
        if (found.Count == 0)
        {
            // The one in the subobject's own table: its class is the subobject's or a base of it.
            CType o = slot.X!.Cls!;
            long off = at;
            foreach (BaseInfo b in StaticPath(s, o)) off = b.Virtual ? VOffset(cx, b.Ty) : off + b.Offset;
            return (slot, off);
        }
        var best = found[0];
        foreach (var q in found) if (q.D.Struct != best.D.Struct && Contains(q.D, best.D)) best = q;
        return (best.F, best.Off);
    }

    private static List<BaseInfo> StaticPath(CType from, CType to)
    {
        if (from.Struct == to.Struct) return [];
        foreach (BaseInfo b in Info(from).Bases)
        {
            if (b.Ty.Struct == to.Struct) return [b];
            List<BaseInfo> p = StaticPath(b.Ty, to);
            if (p.Count > 0) return [b, .. p];
        }
        return [];
    }

    private static bool Contains(CType d, CType b) => StaticPath(d, b).Count > 0;

    /// <summary>The table for a subobject of a complete object: offset to the top, type information, functions.</summary>
    private Var TableOf(CType c, CType s, long off, int pos, CType? full = null, long start = 0)
    {
        Dictionary<ClassPath, Var> tables;
        if (full == null) tables = Info(c).Tables ??= [];
        else if (!_partTables.TryGetValue((full.Struct!, c.Struct!, start), out tables!)) _partTables[(full.Struct!, c.Struct!, start)] = tables = [];
        var key = new ClassPath(s, off);
        if (tables.TryGetValue(key, out Var? v)) return v;
        List<Func> slots = Info(s).VTable;
        var d = new byte[16 + 8 * slots.Count];
        BitConverter.TryWriteBytes(d, start - off);
        v = NewStatic("vtable", CType.ArrayOf(CType.Void.Ptr, 2 + slots.Count), pos);
        v.Runtime = false;
        v.Data = d;
        tables[key] = v;
        v.NewRelocs.Add(new Reloc(8, TypeInfoOf(c, pos), null, 0));
        for (int k = 0; k < slots.Count; k++)
        {
            var (f, at) = Overrider(c, s, off, slots[k], full, start);
            Func t;
            if (f.X!.Dtor) t = DeletingOf(f.X.Cls!);
            else if (f.X.Pure && !f.X.Body.Has && !f.HasBody) { t = LibFunc("__ftl_pure_virtual", pos); at = off; }
            else t = f;
            t = Thunk(t, at - off, f.X.Dtor || t != f ? null : RetFix(slots[k], f), pos);
            v.NewRelocs.Add(new Reloc(16 + 8 * k, null, t, 0, Slot: SlotKey(s, k)));
        }
        return v;
    }

    /// <summary>For a covariant result: the base that callers through the slot expect.</summary>
    private CType? RetFix(Func slot, Func f)
    {
        CType a = slot.Ty.Base!, b = f.Ty.Base!;
        if (slot == f || (!a.IsPtr && !IsRef(a)) || (!b.IsPtr && !IsRef(b))) return null;
        CType x = a.Base!, y = b.Base!;
        if (!IsClass(x) || !IsClass(y) || x.Struct == y.Struct) return null;
        long off = 0;
        bool virt = false;
        foreach (BaseInfo p in StaticPath(y, x)) { off += p.Offset; virt |= p.Virtual; }
        return off == 0 && !virt ? null : a;
    }

    private readonly Dictionary<(Func, long, CType?), Func> _thunks = [];

    private Func Thunk(Func f, long adjust, CType? ret, int pos)
    {
        if (adjust == 0 && ret == null) return f;
        if (_thunks.TryGetValue((f, adjust, ret), out Func? t)) return t;
        if (f.Ty.Variadic) throw Unsupported(pos, "a variadic virtual function of a second base yet (C# port)");
        CType ft = ret == null ? f.Ty : FnType(ret, f.Ty.Params, false);
        t = new Func { Name = "thunk " + f.Name, Ty = ft, Pos = f.Pos, Static = true, X = new FuncInfo { Scope = f.X!.Scope, Synth = Synth.Thunk, Of = f, Adjust = adjust, RetAdjust = ret, Cls = f.X.Cls, Make = SynthBody, NoThrowKnown = true } };
        t.X.This = new Var { Name = "this", Ty = f.Params[0].Ty, Pos = f.Pos, X = new VarInfo { Owner = t } };
        t.Params = [t.X.This, .. CallTyOf(f).Params.Skip(1).Select(p => new Var { Name = "", Ty = p, Pos = f.Pos, X = new VarInfo { Owner = t } })];
        t.X.CallTy = new CType(TypeKind.Func) { Base = ft.Base, Params = CallTyOf(f).Params };
        _prog.Funcs.Add(t);
        return _thunks[(f, adjust, ret)] = t;
    }

    private readonly Dictionary<Func, Func> _virtualThunks = [];

    /// <summary>For a pointer to a virtual member: a function that calls it through the object's table.</summary>
    private Func VirtualThunk(Func f)
    {
        if (_virtualThunks.TryGetValue(f, out Func? t)) return t;
        t = new Func { Name = f.Name, Ty = f.Ty, Pos = f.Pos, Static = true, X = new FuncInfo { Name = f.X!.Name, Scope = f.X.Scope, Synth = Synth.Invoker, Of = f, Cls = f.X.Cls, Make = SynthBody, NoThrowKnown = true } };
        t.X.This = new Var { Name = "this", Ty = f.X.This!.Ty, Pos = f.Pos, X = new VarInfo { Owner = t } };
        t.Params = [t.X.This, .. f.Ty.Params.Select(p => new Var { Name = "", Ty = p, Pos = f.Pos, X = new VarInfo { Owner = t } })];
        _prog.Funcs.Add(t);
        return _virtualThunks[f] = t;
    }

    /// <summary>A member function of a second base as a member of the derived class.</summary>
    private Func MemberThunk(Func g, CType dc, long off, CType ft) => Thunk(g, off, null, g.Pos);

    /// <summary>What stands in a virtual destructor's slot: destroys, and with 1 also frees.</summary>
    private Func DeletingOf(CType cls)
    {
        ClassInfo x = Info(cls);
        if (x.Deleting != null) return x.Deleting;
        var f = new Func { Name = "~" + cls.Struct!.Name, Ty = FnType(CType.Void, [CType.Int], false), Pos = x.Pos, Static = true, X = new FuncInfo { Scope = x.Scope, Synth = Synth.Body, Cls = cls, Make = SynthBody, NoThrowKnown = true } };
        f.X.This = new Var { Name = "this", Ty = x.Ty.Ptr, Pos = f.Pos, X = new VarInfo { Owner = f } };
        f.Params = [f.X.This, new Var { Name = "op", Ty = CType.Int, Pos = f.Pos, X = new VarInfo { Owner = f } }];
        _prog.Funcs.Add(f);
        return x.Deleting = f;
    }

    /// <summary>A virtual destructor called through the table. op: 0 destroys, 1 frees too.</summary>
    private Expr VirtualDestroy(Expr p, CType cls, int op, int pos)
    {
        Func d = Info(cls).Dtor!;
        var (set, v) = Once(p);
        CType ct = CallTyOf(DeletingOf(cls));
        Expr table = new(ExprKind.Deref, ct.Ptr.Ptr, pos) { A = new Expr(ExprKind.Cast, ct.Ptr.Ptr.Ptr, pos) { A = VarRef(v, pos) } };
        Expr callee = SlotOf(table, d, ct, pos);
        return Then(set, new Expr(ExprKind.Call, CType.Void, pos) { A = callee, Args = [new Expr(ExprKind.Cast, Info(cls).Ty.Ptr, pos) { A = VarRef(v, pos) }, IntLit(op, pos)], Throws = !IsNoThrow(d) });
    }

    // While the constructor or destructor of a base runs, the object is of the base's type, but its virtual bases are where the
    // whole object has them. So the base's constructor gets the table pointers to set as an array: those of the parts of the
    // base in the order of TableSlots, then for each direct base that has virtual bases the array for it. Its place is
    // '.complete', which is 1 for a whole object.

    private readonly Dictionary<(StructDef, StructDef, long), Dictionary<ClassPath, Var>> _partTables = [];
    private readonly Dictionary<(StructDef, StructDef, long), Var> _partLists = [];

    /// <summary>The parts of an object of a class that have a table pointer, those outside virtual bases first.</summary>
    private static List<(CType S, long Off, CType? VBase)> TableSlots(CType cls)
    {
        var l = new List<(CType, long, CType?)>();
        var done = new HashSet<long>();
        void Add(CType s, long off, CType? v)
        {
            if (!Info(s).HasVptr) return;
            if (done.Add(off)) l.Add((s, off, v));
            foreach (BaseInfo b in Info(s).Bases) if (!b.Virtual) Add(b.Ty, off + b.Offset, v);
        }
        Add(cls, 0, null);
        foreach (BaseInfo b in Info(cls).VBases) Add(b.Ty, b.Offset, b.Ty);
        return l;
    }

    private static List<BaseInfo> BasesWithLists(CType cls) => Info(cls).Bases.FindAll(b => !b.Virtual && HasList(b.Ty));

    private static bool HasList(CType c) => Info(c) is { Polymorphic: true, VBases.Count: > 0 };

    private Var PartList(CType full, CType cls, long at, int pos)
    {
        var key = (full.Struct!, cls.Struct!, at);
        if (_partLists.TryGetValue(key, out Var? v)) return v;
        List<(CType S, long Off, CType? VBase)> slots = TableSlots(cls);
        List<BaseInfo> more = BasesWithLists(cls);
        v = NewStatic("vtables", CType.ArrayOf(CType.Void.Ptr, slots.Count + more.Count), pos);
        v.Runtime = false;
        v.Data = new byte[8 * (slots.Count + more.Count)];
        _partLists[key] = v;
        ClassInfo x = Info(cls), fx = Info(full);
        for (int k = 0; k < slots.Count; k++)
        {
            var (s, off, vb) = slots[k];
            long real = vb == null ? at + off : VOffset(fx, vb) + off - VOffset(x, vb);
            v.NewRelocs.Add(new Reloc(8 * k, TableOf(cls, s, real, pos, full, at), null, 16));
        }
        for (int k = 0; k < more.Count; k++) v.NewRelocs.Add(new Reloc(8 * (slots.Count + k), PartList(full, more[k].Ty, at + more[k].Offset, pos), null, 0));
        return v;
    }

    private Expr ListEntry(Var complete, int k, int pos) =>
        new(ExprKind.Deref, CType.Void.Ptr, pos) { A = PtrAdd(VarRef(complete, pos), 8 * k, CType.Void.Ptr.Ptr, pos) };

    private Expr IsWhole(Var complete, int pos) => new(ExprKind.Eq, CType.Int, pos) { A = new Expr(ExprKind.Cast, CType.Long, pos) { A = VarRef(complete, pos) }, B = IntLit(1, pos, CType.Long) };

    /// <summary>In a constructor or destructor of <paramref name="cls"/>: calls of a base's get its tables.</summary>
    private Expr? WithTables(Expr? code, CType cls, BaseInfo b, Var? complete, int pos)
    {
        if (code == null || complete == null || !HasList(b.Ty)) return code;
        Walk(code, c =>
        {
            if (c.Kind != ExprKind.Call || c.A is not { Kind: ExprKind.FuncRef, Fn: { X.Cls: { } of } f } || of.Struct != b.Ty.Struct || !NeedsComplete(f) || c.Args[1] is not { Kind: ExprKind.Int, I: 0 }) return;
            Expr list = new(ExprKind.Cast, CType.Void.Ptr, pos) { A = AddrOfVar(PartList(cls, b.Ty, b.Offset, pos), pos) };
            c.Args[1] = b.Virtual ? list : new Expr(ExprKind.Cond, CType.Void.Ptr, pos) { A = IsWhole(complete, pos), B = list, C = AsValueOf(ListEntry(complete, TableSlots(cls).Count + BasesWithLists(cls).IndexOf(b), pos)) };
        });
        return code;
    }

    /// <summary>Statements that set the table pointers of an object of exactly this class.</summary>
    private void SetTables(CType cls, Expr self, List<Stmt> to, int pos, Var? complete)
    {
        if (!Info(cls).Polymorphic) return;
        List<Stmt> whole = complete == null ? to : [], part = [];
        List<(CType S, long Off, CType? VBase)> slots = TableSlots(cls);
        for (int k = 0; k < slots.Count; k++)
        {
            var (s, off, vb) = slots[k];
            Stmt Set(Expr at, Expr table) => new(StmtKind.Expr, pos) { E = new Expr(ExprKind.Assign, CType.Void.Ptr, pos) { A = new Expr(ExprKind.Deref, CType.Void.Ptr, pos) { A = at }, B = table } };
            whole.Add(Set(PtrAdd(CopyLvalue(self, pos), off, CType.Void.Ptr.Ptr, pos), PtrAdd(AddrOfVar(TableOf(cls, s, off, pos), pos), 16, CType.Void.Ptr, pos)));
            if (complete == null) continue;
            Expr at = vb == null ? PtrAdd(CopyLvalue(self, pos), off, CType.Void.Ptr.Ptr, pos)
                : PtrAdd(Along(CopyLvalue(self, pos), BasePath(cls, vb, out var path) > 0 ? path! : [], vb, pos, false), off - VOffset(Info(cls), vb), CType.Void.Ptr.Ptr, pos);
            part.Add(Set(at, AsValueOf(ListEntry(complete, k, pos))));
        }
        if (complete != null) to.Add(new Stmt(StmtKind.If, pos) { E = IsWhole(complete, pos), Body = new Stmt(StmtKind.Block, pos) { Items = whole }, Else = new Stmt(StmtKind.Block, pos) { Items = part } });
    }

    // ---- type information ----

    private readonly Dictionary<string, Var> _typeInfos = [];
    private readonly Dictionary<CType, Var> _typeInfoOf = [];

    /// <summary>{ name, kind, count, { type, offset, flags }... }, as overlay.hpp says.</summary>
    private Var TypeInfoOf(CType t, int pos)
    {
        t = t.Kind == TypeKind.Array || t.Kind == TypeKind.Func ? t : t.Unq;
        if (_typeInfoOf.TryGetValue(t, out Var? v)) return v;
        string name = new Mangler(this).Name(t), key = IsLocalType(t) ? name + "#" + (_typeInfos.Count + 1) : name;
        if (IsClass(t) && Info(t).TypeInfo is { } had) return had;
        if (_typeInfos.TryGetValue(key, out v)) return _typeInfoOf[t] = v;
        var e = new List<(Var T, long Off, long Flags)>();
        int kind = 0;
        v = NewStatic("typeinfo", CType.ArrayOf(CType.Long, 3), pos);
        v.Runtime = false;
        v.Align = 8;
        _typeInfos[key] = _typeInfoOf[t] = v;
        if (IsClass(t))
        {
            kind = 1;
            ClassInfo x = Info(t);
            x.TypeInfo = v;
            Complete(t, soft: true);
            if (x.Laid) foreach (BaseInfo b in x.Bases) e.Add((TypeInfoOf(b.Ty, pos), b.Virtual ? b.Ptr!.Offset : b.Offset, (b.Access == 0 ? 1 : 0) | (b.Virtual ? 2 : 0)));
        }
        else if (t.Kind == TypeKind.Ptr) { kind = 2; e.Add((TypeInfoOf(t.Base!, pos), 0, (int)CvOf(t.Base!))); }
        else if (t.Kind == TypeKind.NullPtr) kind = 3;
        var d = new byte[24 + 24 * e.Count];
        BitConverter.TryWriteBytes(d.AsSpan(8), (long)kind);
        BitConverter.TryWriteBytes(d.AsSpan(16), (long)e.Count);
        Var s = MakeString([.. System.Text.Encoding.UTF8.GetBytes(name), 0], CType.Char, pos).V!;
        s.Used = true;
        v.NewRelocs.Add(new Reloc(0, s, null, 0));
        for (int k = 0; k < e.Count; k++)
        {
            v.NewRelocs.Add(new Reloc(24 + 24 * k, e[k].T, null, 0));
            BitConverter.TryWriteBytes(d.AsSpan(24 + 24 * k + 8), e[k].Off);
            BitConverter.TryWriteBytes(d.AsSpan(24 + 24 * k + 16), e[k].Flags);
        }
        v.Data = d;
        v.Ty = CType.ArrayOf(CType.Long, d.Length / 8);
        return v;
    }

    private static bool IsLocalType(CType t)
    {
        while (t.Base != null) t = t.Base;
        if (!IsClass(t) && t.Enum == null) return false;
        if (IsClass(t) && (Info(t).Lambda || Info(t).Local || Info(t).Name == 0)) return true;
        for (Scope? s = IsClass(t) ? Info(t).Scope.Parent : t.Enum!.Outer; s != null; s = s.Parent) if (s.Kind == ScopeKind.Block || (s.Kind == ScopeKind.Namespace && !s.Root && s.Name.Length == 0)) return true;
        return IsClass(t) && Array.Exists(Info(t).Args, LocalArg);
    }

    private static bool LocalArg(TArg a) => a.Pack != null ? Array.Exists(a.Pack, LocalArg) : a.Ty != null && IsLocalType(a.Ty);

    /// <summary>A function of the library, by its name in std.</summary>
    private Func LibFunc(string name, int pos)
    {
        bool lib = _lib;
        _lib = true;
        Sym? s = InSpace(_std, N(name)) ?? InSpace(_root, N(name));
        _lib = lib;
        if (s?.Fns is not { Count: > 0 } l) throw Err(pos, $"the library has no '{name}'");
        if (_unevaluated == 0) Refer(l[0]);
        return l[0];
    }

    private Expr LibCall(string name, int pos, params Expr[] args) => BuildCall(LibFunc(name, pos), null, [.. args], pos);

    /// <summary>The names of types as the Itanium ABI mangles them, which type_info::name gives.</summary>
    private sealed class Mangler(Parser p)
    {
        private readonly Parser _p = p;
        private readonly List<string> _subs = [];

        public string Name(CType t) => Type(t);

        private string Sub(string s)
        {
            int k = _subs.IndexOf(s);
            if (k < 0) { _subs.Add(s); return s; }
            return Seq(k);
        }

        private static string Seq(int k)
        {
            if (k == 0) return "S_";
            k--;
            string d = "";
            do { d = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"[k % 36] + d; k /= 36; } while (k > 0);
            return "S" + d + "_";
        }

        // Compound names are kept in full to find them again; what is written uses the substitutions.
        private readonly Dictionary<string, string> _full = [];

        private string Keep(string full, Func<string> make)
        {
            int k = _subs.IndexOf(full);
            if (k >= 0) return Seq(k);
            string s = make();
            _subs.Add(full);
            return s;
        }

        private static string Lit(string n) => n.Length + n;

        private string OfMember(CType f)
        {
            Quals q = f.X?.FnQ ?? 0;
            return ((q & Quals.Volatile) != 0 ? "V" : "") + ((q & Quals.Const) != 0 ? "K" : "") + Type(f);
        }

        private string Type(CType t)
        {
            if ((t.Q & (Quals.Const | Quals.Volatile)) != 0 && t.Kind != TypeKind.Array)
                return Keep(TypeText(t), () => ((t.Q & Quals.Volatile) != 0 ? "V" : "") + ((t.Q & Quals.Const) != 0 ? "K" : "") + Type(t.Unq));
            if (t.Enum != null) return Nested(t.Enum.Outer, t.Enum.Name, null, TypeText(t));
            switch (t.Kind)
            {
                case TypeKind.Ptr: return Keep(TypeText(t), () => "P" + Type(t.Base!));
                case TypeKind.Ref: return Keep(TypeText(t), () => "R" + Type(t.Base!));
                case TypeKind.RRef: return Keep(TypeText(t), () => "O" + Type(t.Base!));
                case TypeKind.Array: return Keep(TypeText(t), () => "A" + (t.Count >= 0 ? t.Count : "") + "_" + Type(t.Base!));
                case TypeKind.Func: return Keep(TypeText(t), () => (t.X?.NoThrow == true ? "Do" : "") + "F" + Type(t.Base!) + (t.Params.Length == 0 && !t.Variadic ? "v" : string.Concat(t.Params.Select(Type))) + (t.Variadic ? "z" : "") + (t.X?.FnRef switch { 1 => "RE", 2 => "OE", _ => "E" }));
                case TypeKind.MemPtr: return Keep(TypeText(t), () => "M" + Type(t.X!.Class!) + (t.Base!.Kind == TypeKind.Func ? OfMember(t.Base) : Type(t.Base)));
                case TypeKind.Complex: return "C" + Type(t.Base!);
                case TypeKind.Struct:
                {
                    ClassInfo x = Info(t);
                    if (x.Lambda) return "Z" + (x.LambdaIn != null ? x.LambdaIn.Name == "main" ? "4main" : Lit(x.LambdaIn.Name) + "v" : "") + "EUlvE" + (x.Order > 0 ? x.Order - 1 : "") + "_";
                    Scope? at = x.Scope.Parent;
                    if (x.Tmpl != null) at = x.Tmpl.Scope;
                    return Nested(at, t.Struct!.Name, x.Tmpl != null ? x.Args : null, TypeText(t));
                }
            }
            return t.Kind switch
            {
                TypeKind.Void => "v", TypeKind.Bool => "b", TypeKind.Char => "c", TypeKind.SChar => "a", TypeKind.UChar => "h", TypeKind.Short => "s", TypeKind.UShort => "t",
                TypeKind.WChar => "w", TypeKind.Char8 => "Du", TypeKind.Char16 => "Ds", TypeKind.Char32 => "Di", TypeKind.Int => "i", TypeKind.UInt => "j", TypeKind.Long => "l",
                TypeKind.ULong => "m", TypeKind.LLong => "x", TypeKind.ULLong => "y", TypeKind.Int128 => "n", TypeKind.UInt128 => "o", TypeKind.Float => "f", TypeKind.Double => "d",
                TypeKind.LDouble => "e", TypeKind.NullPtr => "Dn", _ => "?",
            };
        }

        private string Nested(Scope? at, string name, TArg[]? args, string full)
        {
            var path = new List<Scope>();
            bool local = false;
            for (Scope? s = at; s != null && !s.Root; s = s.Parent)
            {
                if (s.Kind is ScopeKind.Block or ScopeKind.Params) local = true;
                if (s.Kind is ScopeKind.Namespace or ScopeKind.Class && !local) path.Insert(0, s);
            }
            if (local)
            {
                Func? f = null;
                for (Scope? s = at; s != null && f == null; s = s.Parent) f = s.Fn;
                return Keep(full, () => "Z" + (f == null ? "" : f.Name == "main" ? "4main" : Lit(f.Name) + (f.Ty.Params.Length == 0 ? "v" : string.Concat(f.Ty.Params.Select(Type)))) + "E" + Lit(name) + Args(args));
            }
            bool std = path.Count == 1 && path[0].Name == "std" && path[0].Kind == ScopeKind.Namespace;
            if (path.Count == 0) return Keep(full, () => args == null ? Lit(name) : Keep("t:" + name, () => Lit(name)) + Args(args));
            if (std && args != null && name == "allocator") return Keep(full, () => "Sa" + Args(args));
            // The classes that GCC's library has in std::__cxx11.
            if (std && args != null && name is "basic_string" or "list" or "basic_stringbuf" or "basic_stringstream" or "basic_istringstream" or "basic_ostringstream" or "basic_regex" or "match_results" or "sub_match")
                return Keep(full, () => "N" + Keep("t:std::" + name, () => Keep("p:std::__cxx11", static () => "St7__cxx11") + Lit(name)) + Args(args) + "E");
            if (std) return Keep(full, () => args == null ? "St" + Lit(name) : Keep("t:std::" + name, () => "St" + Lit(name)) + Args(args));
            return Keep(full, () =>
            {
                string prefix = "", so = "";
                foreach (Scope s in path)
                {
                    prefix += "::" + (s.Kind == ScopeKind.Class ? ClassText(s.Cls!) : s.Name);
                    if (s.Kind == ScopeKind.Namespace && s.Name == "std" && so.Length == 0) { so = "St"; continue; }
                    string old = so;
                    int k = _subs.IndexOf("p:" + prefix);
                    if (k >= 0) { so = Seq(k); continue; }
                    so = old + (s.Kind == ScopeKind.Class ? Lit(s.Cls!.Struct!.Name) + (Info(s.Cls).Tmpl != null ? Args(Info(s.Cls).Args) : "") : s.Name.Length == 0 ? "12_GLOBAL__N_1" : Lit(s.Name));
                    _subs.Add("p:" + prefix);
                }
                return "N" + so + Lit(name) + Args(args) + "E";
            });
        }

        private string Args(TArg[]? a) => a == null ? "" : "I" + string.Concat(a.Select(Arg)) + "E";

        private string Arg(TArg a)
        {
            if (a.Pack != null) return "J" + string.Concat(a.Pack.Select(Arg)) + "E";
            if (a.Ty != null) return Type(a.Ty);
            if (a.T != null) return (a.T.Scope.Space.Name == "std" ? "St" : "") + Lit(_p._names.Name(a.T.Name));
            if (a.C.Base is { } o && a.VTy!.Kind == TypeKind.Struct) return "L" + Type(a.VTy) + Contents(o) + "E";
            if (a.C.Fn != null || a.C.Base != null) return "XadL_Z" + Lit(a.C.Fn?.Name ?? a.C.Base!.Name) + "EE";
            if (a.VTy?.Unq.Kind is TypeKind.Double or TypeKind.Float)
                return "L" + Type(a.VTy) + (a.VTy.Unq.Kind == TypeKind.Float ? BitConverter.SingleToUInt32Bits((float)a.C.F).ToString("x8") : BitConverter.DoubleToUInt64Bits(a.C.F).ToString("x16")) + "E";
            return "L" + (a.VTy != null ? Type(a.VTy) : "i") + (a.C.I < 0 ? "n" + -a.C.I : a.C.I.ToString()) + "E";
        }
    }
}
