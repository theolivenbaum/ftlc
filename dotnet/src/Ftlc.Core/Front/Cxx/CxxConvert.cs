using Ftlc.Support;

namespace Ftlc.Front;

// Implicit conversions: what they are (Ics: pure analysis, for overload resolution), and the code they mean (Coerce).
public sealed partial class Parser
{
    /// <summary>An implicit conversion sequence. No object: there is none.</summary>
    private sealed class Ics
    {
        public int Rank;                // 0: exact, 1: promotion, 2: conversion, 3: user-defined, 4: ellipsis
        public CType From = CType.Void, To = CType.Void;    // the standard conversion's ends; of a reference what it refers to
        public bool Ref, RRef, FromRvalue, IsFunc, PtrBool, ToInitList, Ambiguous, ObjNoRef, ArrayList, Drops;      // Drops: a string literal's const
        public Func? User;
        public bool ByCtor;
        public Ics? Second;
        public long Elems;
        public bool Object;                 // of the implicit object parameter
    }

    private static readonly Ics Ellipsis = new() { Rank = 4 };

    private static bool IsLv(Expr e) => (e.IsLvalue && !e.XVal) || e.Ty.Kind == TypeKind.Func || e.X is { Lv: true };
    private static bool IsGl(Expr e) => e.IsLvalue || e.Ty.Kind == TypeKind.Func || e.X is { Lv: true };
    private static bool IsBits(Expr e) => e is { Kind: ExprKind.Member, Fld.BitWidth: > 0 };
    private static bool IsNullLit(Expr e) => e.Kind == ExprKind.Int && (e.X?.NullLit ?? false) || e.Ty.Kind == TypeKind.NullPtr;

    /// <summary>The value of a scalar; arrays and functions as pointers. Class objects stay what they are.</summary>
    private Expr XRvalue(Expr e)
    {
        if (e.X is { Lv: true }) return Plained(e);
        if (e.Kind == ExprKind.Ovl) return XRvalue(Single(e));
        if (e.Kind == ExprKind.List) throw Err(e.Pos, "a braced list where a value is needed");
        if (e.Kind == ExprKind.Pseudo) throw Err(e.Pos, "invalid use of a pseudo-destructor");
        if (e.Ty.Kind == TypeKind.Func && e.Fn != null && e.Kind == ExprKind.Deref) return e.A!;
        if (e.X?.Value is { Kind: ExprKind.Int } cv && !e.Ty.Volatile && SameType(cv.Ty, e.Ty.Unq)) return CopyLvalue(cv, e.Pos);
        if (e is { Kind: ExprKind.Var, V.X: { Const: { } k, RefConst: false } } && k.Kind is ExprKind.Int && !e.Ty.Volatile && SameType(k.Ty, e.Ty.Unq)) return CopyLvalue(k, e.Pos);
        return Rvalue(e);
    }

    /// <summary>What decays gives: the type an expression has as a value.</summary>
    private static CType Decayed(CType t) => t.Kind == TypeKind.Array ? t.Base!.Ptr : t.Kind == TypeKind.Func ? t.Ptr : t.Unq;

    private static bool CvAtLeast(Quals to, Quals from) => ((from & (Quals.Const | Quals.Volatile)) & ~to) == 0;

    private static Quals CvOf(CType t) { while (t.Kind == TypeKind.Array) t = t.Base!; return t.Q & (Quals.Const | Quals.Volatile); }

    /// <summary>The same type but for qualifiers at the top (of arrays: of the elements).</summary>
    private static bool SameUnq(CType a, CType b)
    {
        if (a.Kind == TypeKind.Array && b.Kind == TypeKind.Array) return (a.Count == b.Count || a.Count < 0 || b.Count < 0) && SameUnq(a.Base!, b.Base!);
        return SameType(a.Unq, b.Unq);
    }

    /// <summary>Whether a pointer to <paramref name="f"/> converts to one to <paramref name="t"/> by adding qualifiers.</summary>
    private static bool QualConv(CType f, CType t, bool top = true)
    {
        // At the first level any qualifiers may be added; below that only when all levels above are const.
        bool needConst = false;
        while (true)
        {
            Quals fq = CvOf(f), tq = CvOf(t);
            if (!CvAtLeast(tq, fq)) return false;
            if (needConst && fq != tq) return false;
            if ((tq & Quals.Const) == 0) needConst = true;
            while (f.Kind == TypeKind.Array && t.Kind == TypeKind.Array)
            {
                if (f.Count != t.Count && t.Count >= 0) return false;
                f = f.Base!; t = t.Base!;
            }
            if (f.Kind != t.Kind) return false;
            if (f.Kind == TypeKind.Ptr) { f = f.Base!; t = t.Base!; continue; }
            if (f.Kind == TypeKind.MemPtr) { if (!SameType(f.X!.Class!, t.X!.Class!)) return false; f = f.Base!; t = t.Base!; continue; }
            if (f.Kind == TypeKind.Func) return SameSig(f, t) && ((f.X?.NoThrow ?? false) || !(t.X?.NoThrow ?? false));
            return SameType(f.Unq, t.Unq);
        }
    }

    private CType PromotedTy(Expr e)
    {
        if (e.Ty.Enum is { } en) return en.Scoped ? e.Ty.Unq : en.Promo ?? CType.Int;
        return Promoted(e);
    }

    private Ics? StdConv(Expr e, CType to)
    {
        CType f = Decayed(e.Ty), t = to.Unq;
        var r = new Ics { From = f, To = t };
        if (f.Kind == t.Kind && SameType(f, t)) return r;
        if (t.Kind == TypeKind.Bool)
        {
            if (f.IsPtr || f.Kind == TypeKind.MemPtr) { r.Rank = 2; r.PtrBool = true; return r; }
            if (f.IsArith && f.Enum is not { Scoped: true }) { r.Rank = 2; return r; }
            return null;
        }
        if (t.Enum != null) return null;
        if (t.IsArith)
        {
            if (!f.IsArith || f.Enum is { Scoped: true }) return null;
            if (f.IsInteger && t.IsInteger)
            {
                CType p = PromotedTy(e);
                if (p.Kind == t.Kind && (f.Kind != t.Kind || f.Enum != null)) { r.Rank = 1; return r; }
                if (f.Enum is { Fixed: true } en && en.Under.Kind == t.Kind) { r.Rank = 1; r.Elems = 1; return r; }
            }
            // (Between a type and its other name, _Float64 and double: better than all others.)
            r.Rank = f.Kind == TypeKind.Float && t.Kind == TypeKind.Double && f.Variant == 0 && t.Variant == 0 || f.Kind == t.Kind && f.IsFloat && f.Variant != t.Variant ? 1 : 2;
            return r;
        }
        if (t.IsPtr)
        {
            if (IsNullLit(e)) { r.Rank = 2; return r; }
            if (!f.IsPtr) return null;
            CType a = f.Base!, b = t.Base!;
            if (QualConv(a, b)) return r;
            if (e.Kind == ExprKind.Str && (CvOf(b) & Quals.Const) == 0 && SameType(a.Unq, b.Unq)) { r.Drops = true; return r; }
            if (!CvAtLeast(CvOf(b), CvOf(a))) return null;
            if (b.Kind == TypeKind.Void && a.Kind != TypeKind.Func) { r.Rank = 2; return r; }
            if (IsClass(a) && IsClass(b) && DerivedFrom(a, b)) { r.Rank = 2; return r; }
            return null;
        }
        if (t.Kind == TypeKind.MemPtr)
        {
            if (IsNullLit(e)) { r.Rank = 2; return r; }
            if (f.Kind != TypeKind.MemPtr) return null;
            if (SameType(f.X!.Class!, t.X!.Class!)) return QualConv(f.Base!, t.Base!) ? r : null;
            if (IsClass(f.X.Class!) && IsClass(t.X.Class!) && DerivedFrom(t.X.Class!, f.X.Class!) && QualConv(f.Base!, t.Base!)) { r.Rank = 2; return r; }
            return null;
        }
        if (t.Kind == TypeKind.NullPtr) { if (!IsNullLit(e)) return null; r.Rank = 2; return r; }
        if (t.Kind == TypeKind.Complex) { if (f.IsArith) { r.Rank = 3; return r; } if (f.Kind == TypeKind.Complex) { r.Rank = f.Base!.Kind < t.Base!.Kind ? 1 : 2; return r; } }
        return null;
    }

    private int _convDepth;

    /// <summary>How <paramref name="e"/> would initialize a parameter of type <paramref name="to"/>; null: it cannot.</summary>
    private Ics? Implicit(Expr e, CType to, bool user = true)
    {
        if (e.Kind == ExprKind.List) return ListConv(e, to, user);
        if (e.Kind == ExprKind.Ovl)
        {
            CType tt = NoRef(to);
            if (IsClass(tt)) return user ? UserIcs(e, tt, to) : null;
            if (e.X!.Obj != null && e.X.Fns != null && e.X.Named != null && !e.X.Implicit && !e.X.Fns.Exists(f => f.X!.Static)) return null;
            Func? g = Pick(e, tt);
            if (g == null) return null;
            CType gt = IsRef(to) ? g.Ty : tt;
            return new Ics { From = gt, To = gt, Ref = IsRef(to), IsFunc = true, RRef = to.Kind == TypeKind.RRef };
        }
        if (IsRef(to)) return RefConv(e, to, user);
        CType t = to.Unq, f = e.Ty;
        if (t.Kind == TypeKind.Void) return null;
        if (IsClass(t))
        {
            if (IsClass(f))
            {
                if (f.Struct == t.Struct) return new Ics { From = t, To = t };
                if (DerivedFrom(f, t)) return new Ics { Rank = 2, From = f.Unq, To = t };
            }
            return user ? UserIcs(e, t, t) : null;
        }
        if (IsClass(f)) return user ? UserIcs(e, t, t) : null;
        if (t.Kind == TypeKind.Array || t.Kind == TypeKind.Func) return null;
        return StdConv(e, t);
    }

    /// <summary>Reference-related: the same class, or a base of it.</summary>
    private bool Related(CType to, CType from, out bool derived)
    {
        derived = false;
        if (SameUnq(to, from)) return true;
        if (to.Kind == TypeKind.Func && from.Kind == TypeKind.Func) return SameSig(to, from) && ((from.X?.NoThrow ?? false) || !(to.X?.NoThrow ?? false));
        if (to.Kind == TypeKind.Ptr && from.Kind == TypeKind.Ptr && !SameType(to.Unq, from.Unq)) return QualConv(from.Base!, to.Base!) && (CvOf(to) & Quals.Const) != 0;
        return derived = IsClass(to) && IsClass(from) && DerivedFrom(from, to);
    }

    private Ics? RefConv(Expr e, CType to, bool user)
    {
        CType t = to.Base!, f = e.Ty;
        bool rr = to.Kind == TypeKind.RRef;
        var r = new Ics { Ref = true, RRef = rr, From = f, To = t };
        bool lv = IsLv(e), constRef = (CvOf(t) & (Quals.Const | Quals.Volatile)) == Quals.Const;
        bool rel = Related(t, f, out bool derived);
        if (rel)
        {
            if (derived) r.Rank = 2;
            if (!CvAtLeast(CvOf(t), CvOf(f))) return null;
            if (f.Kind == TypeKind.Func) { r.IsFunc = true; return r; }
            if (lv) { if (rr) return null; if (IsBits(e) && !constRef) return null; return r; }
            if (!rr && !constRef) return null;
            r.FromRvalue = true;
            return r;
        }
        if (IsClass(f) && user && !IsClass(t) | true)
        {
            // A conversion function that gives a reference (or an object) to bind to directly.
            if (IsClass(f) && user && ConvertBy(e, to, false) is { } u)
            {
                r.Rank = 3; r.User = u.F; r.Second = u.Second; r.Ambiguous = u.Ambiguous; r.FromRvalue = u.F.Ty.Base!.Kind != TypeKind.Ref;
                return r;
            }
        }
        if (!rr && !constRef) return null;
        if (t.Kind is TypeKind.Func) return null;
        Ics? c = t.Kind == TypeKind.Array ? null : Implicit(e, t.Unq, user);
        if (c == null || (rr && c is { User: { X.Conv: true } uf } && uf.Ty.Base!.Kind == TypeKind.Ref && Related(t, uf.Ty.Base.Base!, out _))) return null;      // an lvalue does not bind
        return new Ics { Ref = true, RRef = rr, FromRvalue = true, Rank = c.Rank, From = c.From, To = c.Rank < 3 ? t.Unq : c.To, User = c.User, ByCtor = c.ByCtor, Second = c.Second, Ambiguous = c.Ambiguous, PtrBool = c.PtrBool, ToInitList = c.ToInitList };
    }

    private sealed class UConv { public Func F = null!; public bool ByCtor, Ambiguous; public Ics? Second; }

    private Ics? UserIcs(Expr e, CType t, CType to)
    {
        if (_convDepth > 12) return null;
        UConv? u = FindUser(e, t, false);
        if (u == null) return null;
        return new Ics { Rank = 3, User = u.F, ByCtor = u.ByCtor, Second = u.Second, Ambiguous = u.Ambiguous, From = e.Ty, To = t, Ref = IsRef(to), RRef = to.Kind == TypeKind.RRef, FromRvalue = true };
    }

    /// <summary>The user-defined conversion of e to the type: a constructor or a conversion function.</summary>
    private UConv? FindUser(Expr e, CType t, bool direct)
    {
        _convDepth++;
        try
        {
            UConv? c = IsClass(e.Ty) ? ConvertBy(e, t, direct) : null;
            if (!IsClass(t)) return c;
            Complete(t, soft: true);
            ClassInfo x = Info(t);
            if (!x.Laid) return c;
            var args = new List<Expr> { e };
            Cand? best = Resolve(x.Ctors, x.CtorTmpls, args, null, null, e.Pos, new ResolveOptions { Quiet = true, NoUser = true, NoExplicit = !direct, Class = t }, out bool amb);
            if (best == null && !amb) return c;
            if (amb) return new UConv { F = best?.F ?? x.Ctors[0], ByCtor = true, Ambiguous = true };
            var k = new UConv { F = best!.F, ByCtor = true, Second = best.Convs.Length > 0 ? best.Convs[0] : null };
            if (c != null)
            {
                // Both ways: the better conversion of the source decides.
                Ics a = best.Convs[0]!, b = ObjectConv(e, c.F)!;
                int cmp = CompareIcs(a, b);
                if (cmp > 0) return c;
                if (cmp == 0) k.Ambiguous = true;
            }
            return k;
        }
        finally { _convDepth--; }
    }

    /// <summary>All conversion functions of a class, those of its bases that are not hidden included.</summary>
    private void Conversions(CType cls, List<Func> fns, List<Template> tmpls)
    {
        Complete(cls, soft: true);
        ClassInfo x = Info(cls);
        if (x is { Lambda: true, ConvDone: false, Laid: true }) LambdaConversion(cls, x);
        foreach (Func f in x.Convs) if (!fns.Contains(f) && !fns.Exists(g => SameType(g.Ty.Base!, f.Ty.Base!) && SameFnX(g.Ty, f.Ty) && g.X!.Cls != f.X!.Cls)) fns.Add(f);
        foreach (Template m in x.ConvTmpls) if (!tmpls.Contains(m)) tmpls.Add(m);
        foreach (BaseInfo b in x.Bases) Conversions(b.Ty, fns, tmpls);
    }

    /// <summary>What 'operator T' names.</summary>
    private Func? ConversionTo(CType cls, CType t, int pos)
    {
        var fns = new List<Func>();
        var tmpls = new List<Template>();
        Conversions(cls, fns, tmpls);
        if (fns.Find(g => SameType(g.Ty.Base!, t)) is { } f) return f;
        foreach (Template m in tmpls)
        {
            var d = new Deduction(this, m);
            if (d.Unify(m.RetPat!, t) && d.Finish(pos) is { } a && Constrained(m, a)) return InstFunc(m, a, pos);
        }
        return null;
    }

    private UConv? ConvertBy(Expr e, CType to, bool direct)
    {
        var fns = new List<Func>();
        var tmpls = new List<Template>();
        Conversions(e.Ty, fns, tmpls);
        if (Info(e.Ty).Lambda && GenericConversion(e.Ty, NoRef(to).Unq, e.Pos) is { } gc && !fns.Contains(gc)) fns.Add(gc);
        if (fns.Count == 0 && tmpls.Count == 0) return null;
        CType t = NoRef(to);
        foreach (Template m in tmpls)
        {
            // operator T(): T is deduced from what is wanted.
            var d = new Deduction(this, m);
            CType want = to, p = m.RetPat!;
            bool ok;
            if (IsRef(p)) ok = d.Unify(p.Base!, NoRef(want)) || new Func<bool>(() => { d = new Deduction(this, m); return d.Unify(p.Base!, NoRef(want).Unq); })();
            else ok = d.Unify(p, IsRef(want) ? want.Base!.Unq : Decayed(want));
            if (!ok) continue;
            try
            {
                _sfinae++;
                if (d.Finish(e.Pos) is { } a && Constrained(m, a)) fns.Add(InstFunc(m, a, e.Pos));
            }
            catch (CompileError) { }
            finally { _sfinae--; }
        }
        Func? best = null;
        Ics? second = null, self = null;
        bool amb = false;
        foreach (Func f in fns)
        {
            if (!direct && IsExplicit(f)) continue;
            if (f.X!.ReqAt.Has && !ReqOk(f)) continue;
            Ics? o = ObjectConv(e, f);
            if (o == null) continue;
            CType rt = f.Ty.Base!;
            if (f.X.AutoRet) { NeedType(f); rt = f.Ty.Base!; }
            var probe = new Expr(ExprKind.Deref, NoRef(rt), e.Pos) { XVal = rt.Kind != TypeKind.Ref };
            if (!IsRef(rt)) probe = new Expr(ExprKind.Call, rt, e.Pos);
            Ics? s;
            if (IsRef(to))
            {
                s = RefConv(probe, to, false);
                if (s != null && !IsRef(rt) && !IsClass(rt) && to.Kind == TypeKind.Ref && (CvOf(t) & Quals.Const) == 0) s = null;
            }
            else s = IsClass(t) ? (IsClass(NoRef(rt)) && (NoRef(rt).Struct == t.Struct || DerivedFrom(NoRef(rt), t)) ? new Ics { From = t, To = t, Rank = NoRef(rt).Struct == t.Struct ? 0 : 2 } : null) : StdConv(probe, t);
            if (s == null) continue;
            // An explicit one gives its own type, not what that converts to.
            if (direct && !IsRef(to) && !IsClass(t) && !SameUnq(NoRef(rt), t) && IsExplicit(f) && !(t.IsPtr && s.Rank == 0)) continue;
            if (best == null) { (best, second, self) = (f, s, o); continue; }
            int c = CompareIcs(o, self!);
            if (c == 0) c = CompareIcs(s, second!);
            if (c == 0 && best.X!.Tmpl is { Conv: true } bt && f.X.Tmpl is { Conv: true } ft && bt != ft) c = MoreSpecialized(ft, bt, 0) ? -1 : MoreSpecialized(bt, ft, 0) ? 1 : 0;
            else if (c == 0 && best.X!.Tmpl == null != (f.X.Tmpl == null)) c = f.X.Tmpl == null ? -1 : 1;
            if (c < 0) { (best, second, self) = (f, s, o); amb = false; }
            else if (c == 0) amb = true;
        }
        return best == null || !amb && !OpenBase(e.Ty, best.X!.Cls!) ? null : new UConv { F = best, Second = second, Ambiguous = amb };
    }

    /// <summary>Whether the code being read may use a class as its base.</summary>
    private bool OpenBase(CType cls, CType bas)
    {
        if (cls.Struct == bas.Struct || BasePath(cls, bas, out List<BaseInfo>? path) <= 0) return true;
        CType at = cls;
        foreach (BaseInfo b in path!) { if (b.Access != 0 && !MayAccess(at, b.Access)) return false; at = b.Ty; }
        return true;
    }

    private bool IsExplicit(Func f)
    {
        FuncInfo x = f.X!;
        if (!x.Explicit) return false;
        if (!x.ExplicitAt.Has) return true;
        bool r = At(x.ExplicitAt, x.ParamScope ?? x.Scope, () => { _pat = false; _fn = null; Advance(); return ConstTrue(XConditional()); });
        x.Explicit = r;
        x.ExplicitAt = default;
        return r;
    }

    /// <summary>Negative: a is the better conversion. Positive: b is.</summary>
    private int CompareIcs(Ics a, Ics b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a.ToInitList != b.ToInitList) return a.ToInitList ? -1 : 1;
        if (a.ArrayList && b.ArrayList && a.Rank == b.Rank && a.Elems != b.Elems) return a.Elems < b.Elems ? -1 : 1;
        if (a.Rank != b.Rank) return a.Rank < b.Rank ? -1 : 1;
        if (a.Rank == 4 || (a.Rank == 3 && (a.User == null || b.User == null))) return a.User == b.User ? 0 : a.User == null ? -1 : 1;
        if (a.Rank == 3)
        {
            if (a.Ambiguous || b.Ambiguous || a.User != b.User || a.ByCtor != b.ByCtor) return 0;
            if (a.ByCtor) return RefTie(a, b);
            int c2 = a.Second != null && b.Second != null ? CompareIcs(a.Second, b.Second) : 0;
            return c2 != 0 ? c2 : RefTie(a, b);
        }
        if (a.Rank == 1 && a.Elems != b.Elems) return a.Elems > b.Elems ? -1 : 1;   // to the fixed underlying type
        if (a.PtrBool != b.PtrBool) return a.PtrBool ? 1 : -1;
        if (a.Drops != b.Drops) return a.Drops ? 1 : -1;
        if (a.Rank == 2)
        {
            int c = CompareHier(a, b);
            if (c != 0) return c;
        }
        int t = RefTie(a, b);
        if (t != 0) return t;
        // Fewer added qualifiers.
        CType x = a.To, y = b.To;
        if (a.Ref != b.Ref && !((x.IsPtr || x.Kind == TypeKind.Array) && (y.IsPtr || y.Kind == TypeKind.Array) && !a.IsFunc && !b.IsFunc)) return 0;
        if (!SameType(x, y))
        {
            if (a.Ref == b.Ref && BoundTie(x, y) is not 0 and var bound) return bound;
            if (a.Ref && b.Ref && !a.IsFunc && SameUnq(x, y))
            {
                Quals qx = CvOf(x), qy = CvOf(y);
                if (qx != qy && CvAtLeast(qy, qx)) return -1;
                if (qx != qy && CvAtLeast(qx, qy)) return 1;
            }
            // An array bound to a reference, against a pointer to it with more qualifiers.
            if (a.Ref != b.Ref && a.Rank == 0 && b.Rank == 0)
            {
                if (a.Ref && x.Kind == TypeKind.Array && y.IsPtr && !SameType(y.Base!, b.From.Base ?? y)) return -1;
                if (b.Ref && y.Kind == TypeKind.Array && x.IsPtr && !SameType(x.Base!, a.From.Base ?? x)) return 1;
            }
            if (x.IsPtr && y.IsPtr && a.Rank == b.Rank && Similar(x, y) && !SameType(x.Unq, y.Unq))
            {
                if (QualConv(x.Base!, y.Base!)) return -1;
                if (QualConv(y.Base!, x.Base!)) return 1;
            }
        }
        return 0;
    }

    /// <summary>Of two arrays the one that gives its bound.</summary>
    private static int BoundTie(CType a, CType b)
    {
        while (a.Kind == TypeKind.Ptr && b.Kind == TypeKind.Ptr) { a = a.Base!; b = b.Base!; }
        return a.Kind != TypeKind.Array || b.Kind != TypeKind.Array || a.Count < 0 == b.Count < 0 || !SameUnq(a.Base!, b.Base!) ? 0 : a.Count < 0 ? 1 : -1;
    }

    private static bool Similar(CType a, CType b)
    {
        while (a.Kind == TypeKind.Ptr && b.Kind == TypeKind.Ptr) { a = a.Base!; b = b.Base!; }
        return SameUnq(a, b);
    }

    private static int RefTie(Ics a, Ics b)
    {
        if (!a.Ref || !b.Ref || a.ObjNoRef || b.ObjNoRef) return 0;
        if (a.IsFunc && b.IsFunc) return a.RRef == b.RRef ? 0 : a.RRef ? 1 : -1;
        if (a.FromRvalue && b.FromRvalue && a.RRef != b.RRef) return a.RRef ? -1 : 1;
        return 0;
    }

    /// <summary>Conversions between classes: the shorter way is better; any pointer is better than void*.</summary>
    private int CompareHier(Ics a, Ics b)
    {
        CType x = a.To, y = b.To, f = a.From, g = b.From;
        bool pa = x.IsPtr && f.IsPtr, pb = y.IsPtr && g.IsPtr;
        if (pa && pb)
        {
            x = x.Base!; y = y.Base!; f = f.Base!; g = g.Base!;
            if (x.Kind == TypeKind.Void != (y.Kind == TypeKind.Void) && SameUnq(f, g)) return x.Kind == TypeKind.Void ? 1 : -1;
        }
        else if (x.Kind == TypeKind.MemPtr && y.Kind == TypeKind.MemPtr && f.Kind == TypeKind.MemPtr && g.Kind == TypeKind.MemPtr)
        {
            CType cx = x.X!.Class!, cy = y.X!.Class!;
            if (SameType(cx, cy)) return 0;
            return DerivedFrom(cy, cx) ? -1 : DerivedFrom(cx, cy) ? 1 : 0;
        }
        else if (pa || pb) return 0;
        if (!IsClass(x) || !IsClass(y) || !IsClass(f) || !IsClass(g)) return 0;
        if (SameUnq(f, g))
        {
            if (SameUnq(x, y)) return 0;
            return DerivedFrom(x, y) ? -1 : DerivedFrom(y, x) ? 1 : 0;
        }
        if (SameUnq(x, y)) return DerivedFrom(g, f) ? -1 : DerivedFrom(f, g) ? 1 : 0;
        return 0;
    }

    // ---- code for conversions ----

    private CompileError NoConv(Expr e, CType to, int pos)
    {
        if (e.Kind == ExprKind.List) return Err(pos, $"could not convert a braced list to '{TypeText(to)}'");
        if (IsRef(to) && Related(to.Base!, e.Ty, out _))
        {
            if (!CvAtLeast(CvOf(to.Base!), CvOf(e.Ty))) return Err(pos, $"binding reference of type '{TypeText(to)}' to '{TypeText(e.Ty)}' discards qualifiers");
            return to.Kind == TypeKind.RRef ? Err(pos, $"cannot bind rvalue reference of type '{TypeText(to)}' to lvalue of type '{TypeText(e.Ty)}'")
                : Err(pos, $"cannot bind non-const lvalue reference of type '{TypeText(to)}' to an rvalue of type '{TypeText(e.Ty)}'");
        }
        return Err(pos, $"cannot convert '{(e.Kind == ExprKind.Ovl ? "<overloaded function>" : TypeText(e.Ty))}' to '{TypeText(to)}'");
    }

    /// <summary>Implicit conversion (or, when <paramref name="direct"/>, direct-initialization): a value of type <paramref name="to"/>,
    /// or for a reference the address it holds.</summary>
    private Expr Coerce(Expr e, CType to, int pos, bool direct = false)
    {
        if (IsRef(to)) return BindRef(e, to, pos, direct);
        CType t = to.Unq;
        if (e.Kind == ExprKind.List) return ListInit(t, e, pos, direct);
        if (IsClass(t)) return ToClass(e, t, pos, direct);
        return ImplicitTo(e, t, pos, direct);
    }

    private Expr ImplicitTo(Expr e, CType to, int pos, bool direct = false)
    {
        if (e.Kind == ExprKind.List) return ListInit(to, e, pos, direct);
        CType t = to.Unq;
        if (IsClass(t)) return ToClass(e, t, pos, direct);
        if (e.Kind == ExprKind.Ovl)
        {
            Func g = Pick(e, t) ?? throw NoConv(e, to, pos);
            return e.X?.Drop is { } o ? Then2(Discarded(o), FuncValue(g, t, pos)) : FuncValue(g, t, pos);
        }
        if (IsClass(e.Ty))
        {
            UConv u = ConvertBy(e, t, direct) ?? throw NoConv(e, to, pos);
            if (u.Ambiguous) throw Err(pos, $"conversion from '{TypeText(e.Ty)}' to '{TypeText(to)}' is ambiguous");
            return ImplicitTo(CallMethod(u.F, e, [], pos), t, pos);
        }
        if (StdConv(e, t) is not { } c)
        {
            if (direct && t.Kind == TypeKind.Bool && e.Ty.Kind == TypeKind.NullPtr) return Then2(e, IntLit(0, pos, CType.Bool));
            throw NoConv(e, to, pos);
        }
        if (c.Drops && Warns(Warn.WriteStrings)) Report(Warn.WriteStrings, new Diagnostic(e.Pos, $"ISO C++ forbids converting a string constant to '{TypeText(t)}'"));
        return StdCast(XRvalue(e), t, pos);
    }

    private static Expr Then2(Expr first, Expr second) => first.Kind == ExprKind.Int ? second : new(ExprKind.Comma, second.Ty.Unq, second.Pos) { A = first, B = second };

    /// <summary>A standard conversion that is known to exist.</summary>
    private Expr StdCast(Expr v, CType t, int pos)
    {
        CType f = v.Ty.Unq;
        if (_warn && t.IsPtr && f.IsPtr) AsBytes(v, t);
        if (t.Kind == TypeKind.MemPtr)
        {
            if (f.Kind == TypeKind.MemPtr) return MemPtrCast(v, t, pos);
            return Then2(v, new Expr(ExprKind.Int, t, pos));
        }
        if (t.Kind == TypeKind.NullPtr) return v.Ty.Kind == TypeKind.NullPtr ? v : Then2(v, new Expr(ExprKind.Int, t, pos));
        if (t.IsPtr && f.IsPtr && IsClass(t.Base!) && IsClass(f.Base!) && t.Base!.Struct != f.Base!.Struct)
        {
            // Derived to base; a null pointer stays null.
            return UpPtr(v, t.Base!, pos, nullOk: true);
        }
        if (f.Kind == TypeKind.NullPtr) return v.Kind == ExprKind.Int ? new Expr(ExprKind.Int, t, pos) : new Expr(ExprKind.Comma, t, pos) { A = v, B = new Expr(ExprKind.Int, t, pos) };
        if (f.Kind == TypeKind.MemPtr) return Truthy(v, pos);
        if (_divisions.Count > 0 && _warn && t.IsFloat && f.IsInteger) IntDivision(v, t);
        return XCast(v, t, pos);
    }

    /// <summary>A cast between scalars, with enumerations and character types of C++ kept apart.</summary>
    private Expr XCast(Expr e, CType t, int pos)
    {
        t = t.Unq;
        if (SameType(e.Ty.Unq, t) && !IsBits(e)) return e;
        if (e.Ty.Kind == t.Kind && !IsBits(e) && !t.IsPtr && !IsMany(t) && e.Ty.Bits == t.Bits && e.Ty.Variant == t.Variant)
        {
            if (e.Kind == ExprKind.Int) return new Expr(ExprKind.Int, t, pos) { I = e.I, Hi = e.Hi, Post = e.Post };
            return new Expr(ExprKind.Cast, t, pos) { A = e };
        }
        Expr r = Cast(e, t, true);
        if (r.Pos == 0) r.Pos = pos;
        return r;
    }

    /// <summary>A bool from any value a condition may have.</summary>
    private Expr Truthy(Expr e, int pos)
    {
        if (e.Kind == ExprKind.Ovl) e = Single(e);
        if (IsClass(e.Ty)) return ImplicitTo(e, CType.Bool, pos, true);
        e = XRvalue(e);
        if (e.Ty.Kind == TypeKind.NullPtr) return Then2(e, IntLit(0, pos, CType.Bool));
        if (e.Ty.Kind == TypeKind.MemPtr) return e.Kind == ExprKind.Int ? IntLit(e.I != 0 ? 1 : 0, pos, CType.Bool) : new Expr(ExprKind.Ne, CType.Bool, pos) { A = e, B = new Expr(ExprKind.Int, e.Ty.Unq, pos) };
        if (e.Ty.Enum is { Scoped: true }) throw Err(pos, $"could not convert '{TypeText(e.Ty)}' to 'bool'");
        if (e.Ty.Kind == TypeKind.Bool && !IsBits(e)) return e;
        if (!e.Ty.IsScalar && !e.Ty.IsComplex) throw Err(pos, $"could not convert '{TypeText(e.Ty)}' to 'bool'");
        Expr r = Truth(e);
        return r.Kind == ExprKind.Int ? IntLit(r.I, pos, CType.Bool) : r.Ty.Kind == TypeKind.Bool ? r : new Expr(ExprKind.Cast, CType.Bool, pos) { A = r };
    }

    // ---- objects ----

    /// <summary>A class prvalue that <paramref name="build"/> makes in the place it is given. The variable is a temporary unless a
    /// consumer gives it another place.</summary>
    private Expr MakeObj(CType t, int pos, Func<Expr, Expr> build)
    {
        Var v = NewTemp(t.Unq, pos);
        v.Ty = t.Unq;
        var o = new Expr(ExprKind.Obj, t, pos) { V = v, B = new Expr(ExprKind.Var, t.Unq, pos) { V = v } };
        o.A = build(new Expr(ExprKind.Var, t.Unq, pos) { V = v });
        return o;
    }

    /// <summary>The code that builds a prvalue at <paramref name="to"/>, an lvalue without side effects. Of anything else: a copy.</summary>
    private Expr BuildInto(Expr e, Expr to, int pos)
    {
        if (e.Kind == ExprKind.Obj) { e.V!.Place = to; return e.A!; }
        if (IsClass(e.Ty) || e.Ty.Kind == TypeKind.Array) return new Expr(ExprKind.Assign, e.Ty.Unq, pos) { A = to, B = e };
        return new Expr(ExprKind.Assign, to.Ty.Unq, pos) { A = to, B = e };
    }

    /// <summary>A prvalue that stays a temporary until the end of the full-expression.</summary>
    private Expr AsTemp(Expr o)
    {
        if (o.X is { Dtor: true }) return o;
        (o.X ??= new ExprInfo()).Dtor = true;
        if (Destroy(o.B!, o.Pos) is { } d) { o.A = MakeLive(o.A!, d); o.A.V = o.V; }
        return o;
    }

    private int _lives;

    private Expr MakeLive(Expr a, Expr cleanup, bool ehOnly = false)
    {
        _lives++;
        return new Expr(ExprKind.Live, CType.Void, a.Pos) { A = a, B = cleanup, Post = ehOnly };
    }

    /// <summary>A prvalue as an object with an address: an xvalue.</summary>
    private Expr Materialize(Expr e)
    {
        if (IsGl(e)) return Lvalued(e);
        int pos = e.Pos;
        if (e.Kind == ExprKind.Obj)
        {
            AsTemp(e);
            return new Expr(ExprKind.Deref, e.Ty, pos) { A = new Expr(ExprKind.Comma, e.Ty.Ptr, pos) { A = e.A, B = AddrOfVar(e.V!, pos) }, XVal = true, X = new ExprInfo { Temp = e.V } };
        }
        if (e.Ty.Kind == TypeKind.Void) throw Err(pos, "invalid use of a void expression");
        Var v = NewTemp(e.Ty, pos);
        v.Ty = e.Ty;
        return new Expr(ExprKind.Deref, e.Ty, pos)
        {
            A = new Expr(ExprKind.Comma, e.Ty.Ptr, pos) { A = new Expr(ExprKind.Assign, e.Ty.Unq, pos) { A = VarRef(v, pos), B = e }, B = AddrOfVar(v, pos) },
            XVal = true, X = new ExprInfo { Temp = v },
        };
    }

    private Expr AddrOfVar(Var v, int pos) { v.AddrTaken = true; return new Expr(ExprKind.AddrOf, v.Ty.Ptr, pos) { A = VarRef(v, pos) }; }

    /// <summary>The address of a glvalue, or of a temporary with the value.</summary>
    private Expr AddrOf(Expr e, int pos)
    {
        if (e.Ty.Kind == TypeKind.Func) return XRvalue(e);
        e = Materialize(e);
        if (e.Kind == ExprKind.Deref) return e.A!.Ty.IsPtr && SameType(e.A.Ty.Base!, e.Ty) && !e.A.IsLvalue ? e.A : new Expr(ExprKind.Cast, e.Ty.Ptr, pos) { A = e.A };
        return MakeAddr(e, pos);
    }

    private static Expr DerefOf(Expr p, int pos, bool xval = false) => new(ExprKind.Deref, p.Ty.Base!, pos) { A = p, XVal = xval };

    private Expr BindRef(Expr e, CType to, int pos, bool direct = false)
    {
        CType t = to.Base!;
        if (e.Kind == ExprKind.List)
        {
            if (e.Args.Length == 1 && e.X?.Desig == null && e.Args[0].Kind != ExprKind.List && Related(t, e.Args[0].Ty, out _) && RefConv(e.Args[0], to, false) != null) return BindRef(e.Args[0], to, pos, direct);
            if (to.Kind == TypeKind.Ref && (CvOf(t) & Quals.Const) == 0) throw NoConv(e, to, pos);
            Expr l = ListInit(t.Kind == TypeKind.Array ? t : t.Unq, e, pos, direct);
            return PtrAs(AddrOf(l, pos), t, pos);
        }
        if (e.Kind == ExprKind.Ovl)
        {
            if (IsClass(t)) return PtrAs(AddrOf(ToClass(e, t.Unq, pos, direct), pos), t, pos);
            Func g = Pick(e, t) ?? throw NoConv(e, to, pos);
            if (t.IsPtr || t.Kind == TypeKind.MemPtr) return AddrOf(FuncValue(g, t, pos), pos);
            return FuncPtr(g, pos);
        }
        bool rr = to.Kind == TypeKind.RRef;
        if (Related(t, e.Ty, out bool derived) && !(t.Kind == TypeKind.Ptr && !SameUnq(t, e.Ty) && !IsLv(e)))
        {
            if (RefConv(e, to, false) == null) throw NoConv(e, to, pos);
            if (t.Kind == TypeKind.Func) return XRvalue(e);
            if (IsBits(e)) return AddrOf(XCast(XRvalue(e), t.Unq, pos), pos);
            Expr p = AddrOf(e, pos);
            return derived ? UpPtr(p, t, pos, nullOk: false) : PtrAs(p, t, pos);
        }
        if (IsClass(e.Ty) && ConvertBy(e, to, direct) is { } u)
        {
            if (u.Ambiguous) throw Err(pos, $"conversion from '{TypeText(e.Ty)}' to '{TypeText(to)}' is ambiguous");
            return BindRef(CallMethod(u.F, e, [], pos), to, pos);
        }
        if (!rr && (CvOf(t) & (Quals.Const | Quals.Volatile)) != Quals.Const) throw NoConv(e, to, pos);
        if (t.Kind is TypeKind.Array or TypeKind.Func) throw NoConv(e, to, pos);
        Expr v = Coerce(e, t.Unq, pos, direct);
        return PtrAs(AddrOf(v, pos), t, pos);
    }

    private static Expr PtrAs(Expr p, CType t, int pos) => SameType(p.Ty.Base!, t) ? p : new Expr(ExprKind.Cast, t.Ptr, pos) { A = p };

    /// <summary>Copy- (or direct-) initialization of a class object from one expression.</summary>
    private Expr ToClass(Expr e, CType t, int pos, bool direct)
    {
        if (e.Kind == ExprKind.Obj && e.Ty.Struct == t.Struct) return e;
        if (IsClass(e.Ty) && (e.Ty.Struct == t.Struct || DerivedFrom(e.Ty, t))) return ConstructObj(t, [e], pos, true);
        if (direct) return ConstructObj(t, [e], pos, true);
        if (FindUser(e, t, false) is not { } u)
        {
            Explained(Info(t).Ctors, Info(t).CtorTmpls, [e], null, null, pos, new ResolveOptions { NoExplicit = true, NoUser = true, Class = t });
            throw NoConv(e, t, pos);
        }
        if (u.Ambiguous) throw Err(pos, $"conversion from '{TypeText(e.Ty)}' to '{TypeText(t)}' is ambiguous");
        if (u.ByCtor) return CallCtor(u.F, t, [e], pos);
        Expr r = CallMethod(u.F, e, [], pos);
        return ToClass(r, t, pos, true);
    }

    // ---- up and down the hierarchy ----

    /// <summary>A pointer to a base from one to a derived class.</summary>
    private Expr UpPtr(Expr p, CType to, int pos, bool nullOk, bool check = true)
    {
        CType from = p.Ty.Base!;
        int n = BasePath(from, to, out var path);
        if (n == 0) throw Err(pos, $"'{TypeText(to.Unq)}' is not a base of '{TypeText(from.Unq)}'");
        if (n > 1) throw Err(pos, $"'{TypeText(to.Unq)}' is an ambiguous base of '{TypeText(from.Unq)}'");
        if (check && !_lib && _noAccess == 0)
        {
            CType at = from;
            foreach (BaseInfo b in path!) { if (b.Access != 0 && !MayAccess(at, b.Access)) throw Err(pos, $"'{TypeText(b.Ty)}' is an inaccessible base of '{TypeText(from.Unq)}'"); at = b.Ty; }
        }
        return Along(p, path!, to, pos, nullOk);
    }

    private Expr Along(Expr p, List<BaseInfo> path, CType to, int pos, bool nullOk)
    {
        CType target = to.Unq.With(p.Ty.Base!.Q | to.Q).Ptr;
        long off = 0;
        bool virt = false;
        foreach (BaseInfo b in path) { if (b.Virtual) virt = true; else off += b.Offset; }
        if (!virt)
        {
            if (off == 0) return p.Kind == ExprKind.AddrOf || !p.IsLvalue || true ? new Expr(ExprKind.Cast, target, pos) { A = p } : p;
            if (!nullOk || p.Kind == ExprKind.AddrOf) return PtrAdd(p, off, target, pos);
        }
        if (nullOk && !IsThis(p))
        {
            var (set, v) = Once(p);
            Expr moved = Along(VarRef(v, pos), path, to, pos, false);
            return Then(set, new Expr(ExprKind.Cond, target, pos) { A = new Expr(ExprKind.Ne, CType.Int, pos) { A = VarRef(v, pos), B = new Expr(ExprKind.Int, v.Ty, pos) }, B = moved, C = new Expr(ExprKind.Int, target, pos) });
        }
        long at = 0;
        CType cur = p.Ty.Base!;
        foreach (BaseInfo b in path)
        {
            if (!b.Virtual) { at += b.Offset; continue; }
            // Through the hidden pointer of the class that has the virtual base.
            Expr h = PtrAdd(p, at + b.Ptr!.Offset, CType.Void.Ptr.Ptr, pos);
            p = new Expr(ExprKind.Cast, b.Ty.With(cur.Q).Ptr, pos) { A = new Expr(ExprKind.Deref, CType.Void.Ptr, pos) { A = h } };
            at = 0;
        }
        return PtrAdd(p, at, target, pos);
    }

    private bool IsThis(Expr p) => _this != null && p.Kind == ExprKind.Var && p.V == _this.V && p.V != null;

    private static Expr PtrAdd(Expr p, long off, CType t, int pos)
    {
        if (off == 0) return SameType(p.Ty.Unq, t.Unq) && !p.IsLvalue ? p : new Expr(ExprKind.Cast, t.Unq, pos) { A = p };
        if (p.Kind == ExprKind.Int) return new Expr(ExprKind.Int, t.Unq, pos) { I = p.I + off };
        return new Expr(ExprKind.Add, t.Unq, pos) { A = new Expr(ExprKind.Cast, t.Unq, pos) { A = p }, B = IntLit(off, pos, CType.Long) };
    }

    /// <summary>static_cast from a base to a derived class.</summary>
    private Expr DownPtr(Expr p, CType to, int pos, bool nullOk)
    {
        CType from = p.Ty.Base!;
        int n = BasePath(to, from, out var path);
        if (n != 1) throw Err(pos, $"invalid static_cast from '{TypeText(from)}*' to '{TypeText(to)}*'");
        long off = 0;
        foreach (BaseInfo b in path!) { if (b.Virtual) throw Err(pos, $"cannot convert from '{TypeText(from)}' to '{TypeText(to)}' via a virtual base"); off += b.Offset; }
        if (off == 0 || !nullOk) return PtrAdd(p, -off, to.Ptr, pos);
        var (set, v) = Once(p);
        return Then(set, new Expr(ExprKind.Cond, to.Ptr, pos) { A = new Expr(ExprKind.Ne, CType.Int, pos) { A = VarRef(v, pos), B = new Expr(ExprKind.Int, v.Ty, pos) }, B = PtrAdd(VarRef(v, pos), -off, to.Ptr, pos), C = new Expr(ExprKind.Int, to.Ptr, pos) });
    }

    /// <summary>An object as one of its base class.</summary>
    private Expr AsBase(Expr obj, CType to, int pos, bool check = true)
    {
        if (obj.Ty.Struct == to.Struct) return obj;
        Expr p = UpPtr(AddrOf(obj, pos), to, pos, false, check);
        return new Expr(ExprKind.Deref, to.Unq.With(obj.Ty.Q), pos) { A = p, XVal = !IsLv(obj) };
    }

    // ---- pointers to members: of data the offset + 1, of functions the function ----

    private Expr MemPtrCast(Expr v, CType t, int pos)
    {
        CType f = v.Ty.Unq;
        if (SameType(f.X!.Class!, t.X!.Class!)) return SameType(f, t) ? v : v.Kind == ExprKind.Int ? new Expr(ExprKind.Int, t, pos) { I = v.I } : new Expr(ExprKind.Cast, t, pos) { A = v };
        CType bc = f.X.Class!, dc = t.X.Class!;
        bool up = DerivedFrom(dc, bc);
        BasePath(up ? dc : bc, up ? bc : dc, out var path);
        long off = 0;
        foreach (BaseInfo b in path!) { if (b.Virtual) throw Err(pos, "a pointer to a member of a virtual base"); off += b.Offset; }
        if (!up) off = -off;
        if (off == 0) return v.Kind == ExprKind.Int ? new Expr(ExprKind.Int, t, pos) { I = v.I } : new Expr(ExprKind.Cast, t, pos) { A = v };
        if (f.Base!.Kind == TypeKind.Func)
        {
            if (v is { Kind: ExprKind.Cast, A: { Kind: ExprKind.FuncRef, Fn: { } g } }) return new Expr(ExprKind.Cast, t, pos) { A = FuncPtr(MemberThunk(g, dc, off, t.Base!), pos) };
            if (v.Kind == ExprKind.Int) return new Expr(ExprKind.Int, t, pos);
            throw Unsupported(pos, "converting a pointer to a member function of a second base that is not a constant yet (C# port)");
        }
        if (v.Kind == ExprKind.Int) return new Expr(ExprKind.Int, t, pos) { I = v.I == 0 ? 0 : v.I + off };
        var (set, w) = Once(v);
        Expr l = new(ExprKind.Cast, CType.Long, pos) { A = VarRef(w, pos) };
        return Then(set, new Expr(ExprKind.Cast, t, pos)
        {
            A = new Expr(ExprKind.Cond, CType.Long, pos) { A = new Expr(ExprKind.Ne, CType.Int, pos) { A = l, B = IntLit(0, pos, CType.Long) }, B = new Expr(ExprKind.Add, CType.Long, pos) { A = new Expr(ExprKind.Cast, CType.Long, pos) { A = VarRef(w, pos) }, B = IntLit(off, pos, CType.Long) }, C = IntLit(0, pos, CType.Long) },
        });
    }

    /// <summary>obj.*pm</summary>
    private Expr MemPtrAccess(Expr obj, Expr pm, int pos)
    {
        if (IsClass(pm.Ty)) throw Err(pos, "invalid operands to '.*'");
        pm = XRvalue(pm);
        CType mt = pm.Ty.Unq;
        if (mt.Kind != TypeKind.MemPtr) throw Err(pos, $"'{TypeText(pm.Ty)}' is not a pointer to member");
        if (!IsClass(obj.Ty)) throw Err(pos, "the left operand of '.*' must be an object");
        CType cls = mt.X!.Class!;
        obj = Materialize(obj);
        if (HasEffects(obj) && HasEffects(pm)) { var (set, v) = Once(AddrOf(obj, pos)); bool rv = !IsLv(obj); if (mt.Base!.Kind == TypeKind.Func) (obj, pm) = (DerefOf(VarRef(v, pos), pos), Then2(set, pm)); else obj = DerefOf(Then2(set, VarRef(v, pos)), pos); obj.XVal = rv; }
        if (obj.Ty.Struct != cls.Struct)
        {
            if (!DerivedFrom(obj.Ty, cls)) throw Err(pos, $"'{TypeText(obj.Ty)}' has no member that '{TypeText(mt)}' can point to");
            obj = AsBase(obj, cls, pos);
        }
        if (mt.Base!.Kind == TypeKind.Func)
        {
            Quals fq = mt.Base.X?.FnQ ?? 0;
            if (!CvAtLeast(fq, CvOf(obj.Ty))) throw Err(pos, "pointer to member function discards qualifiers");
            return new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Obj = obj }, B = pm };
        }
        Expr off = pm.Kind == ExprKind.Int ? IntLit(pm.I - 1, pos, CType.Long) : new Expr(ExprKind.Sub, CType.Long, pos) { A = new Expr(ExprKind.Cast, CType.Long, pos) { A = pm }, B = IntLit(1, pos, CType.Long) };
        CType ft = AddQ(mt.Base, obj.Ty.Q);
        bool xv = !IsLv(obj);
        return new Expr(ExprKind.Deref, ft, pos) { A = new Expr(ExprKind.Add, ft.Ptr, pos) { A = new Expr(ExprKind.Cast, ft.Ptr, pos) { A = AddrOf(obj, pos) }, B = off }, XVal = xv };
    }

    private static readonly CType OvlTy = new(TypeKind.Overload), ListTy = new(TypeKind.Void1);

    /// <summary>A function's address as a pointer or as a pointer to member.</summary>
    private Expr FuncValue(Func f, CType t, int pos)
    {
        if (t.Kind == TypeKind.MemPtr) return MemPtrCast(MethodPtr(f, pos), t, pos);
        Expr p = FuncPtr(f, pos);
        return SameType(p.Ty, t) ? p : new Expr(ExprKind.Cast, t, pos) { A = p };
    }

    private Expr MethodPtr(Func f, int pos)
    {
        CType t = MemPtrTo(f.X!.Cls!, f.Ty);
        if (f.X.Virtual) f = VirtualThunk(f);
        return new Expr(ExprKind.Cast, t, pos) { A = FuncPtr(f, pos) };
    }

    /// <summary>The function of an overload set that has the type wanted.</summary>
    private Func? Pick(Expr e, CType want)
    {
        CType t = NoRef(want);
        CType? cls = null;
        if (t.Kind == TypeKind.Ptr) t = t.Base!;
        else if (t.Kind == TypeKind.MemPtr) { cls = t.X!.Class; t = t.Base!; }
        ExprInfo x = e.X!;
        if (t.Kind != TypeKind.Func) return null;
        Func? r = null;
        if (x.Fns != null)
            foreach (Func f in x.Fns)
            {
                if (f.X!.Cls != null && !f.X.Static && cls == null && !f.X.Xobj) continue;
                if (f.X.ReqAt.Has && !ReqOk(f)) continue;
                if (f.X.AutoRet) NeedType(f);
                IsNoThrow(f);
                if (SameSig(f.Ty, t) && ((f.Ty.X?.NoThrow ?? false) || !(t.X?.NoThrow ?? false)) && x.Targs == null) { if (r == null || (r.X!.ReqAt.Has ? false : f.X.ReqAt.Has)) r = f; }
            }
        if (r != null) return r;
        if (x.Tmpls == null) return null;
        Template? bt = null;
        foreach (Template m in x.Tmpls)
        {
            var d = new Deduction(this, m);
            if (x.Targs != null && !d.Explicit(x.Targs)) continue;
            if (!d.Types(m.ParamPats, t.Params)) continue;
            if (m.RetPat is { Kind: not (TypeKind.Auto or TypeKind.Dep) } rp && !HasAuto(rp) && !d.Unify(rp, t.Base!)) continue;
            try
            {
                _sfinae++;
                if (d.Finish(e.Pos) is not { } a || !Constrained(m, a)) continue;
                Func f = InstFunc(m, a, e.Pos);
                if (f.X!.AutoRet) NeedType(f);
                if (!SameSig(f.Ty, t)) continue;
                if (r != null && bt != null && !MoreSpecialized(m, bt, 99)) continue;
                (r, bt) = (f, m);
            }
            catch (CompileError) { }
            finally { _sfinae--; }
        }
        return r;
    }

    /// <summary>An overload set where nothing says which: the only function there is.</summary>
    private Expr Single(Expr e)
    {
        ExprInfo x = e.X!;
        if (e.B != null) throw Err(e.Pos, "invalid use of a member function; it must be called");
        Func? f = null;
        if (x.Fns is { Count: 1 } && x.Targs == null && x.Tmpls is null or []) f = x.Fns[0];
        else if (x.Targs != null && x.Tmpls != null)
        {
            int n = 0;
            foreach (Template m in x.Tmpls)
            {
                var d = new Deduction(this, m);
                if (!d.Explicit(x.Targs)) continue;
                try { _sfinae++; if (d.Finish(e.Pos) is { } a && Constrained(m, a)) { Func g = InstFunc(m, a, e.Pos); if (g != f) { f = g; n++; } } }
                catch (CompileError) { }
                finally { _sfinae--; }
            }
            if (n != 1) f = null;
        }
        if (f == null) throw Err(e.Pos, x.Fns == null && x.Tmpls == null ? "invalid use of a member function" : $"overloaded function '{_names.Name(x.Name)}' with no contextual type information");
        if (f.X!.Cls != null && !f.X.Static && !f.X.Xobj) throw Err(e.Pos, "invalid use of a non-static member function");
        if (f.X.AutoRet) NeedType(f);
        return new Expr(ExprKind.FuncRef, f.Ty, e.Pos) { Fn = f };
    }

    /// <summary>Whether all that an overload set can mean is a non-static member function, for &amp;C::f.</summary>
    private Expr? SingleMember(Expr e)
    {
        ExprInfo x = e.X!;
        if (x.Fns is { Count: 1 } && x.Tmpls is null or [] && x.Targs == null && x.Fns[0].X is { Cls: not null, Static: false, Xobj: false })
        {
            Func f = x.Fns[0];
            if (f.X!.AutoRet) NeedType(f);
            IsNoThrow(f);
            return MethodPtr(f, e.Pos);
        }
        return null;
    }
}
