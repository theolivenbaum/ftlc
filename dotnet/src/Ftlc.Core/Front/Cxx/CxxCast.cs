using Ftlc.Support;

namespace Ftlc.Front;

// Casts as they are written, typeid, new and delete.
public sealed partial class Parser
{
    private static Expr Glvalue(Expr p, CType t, int pos) => new(ExprKind.Deref, t.Base!, pos) { A = p, XVal = t.Kind == TypeKind.RRef && t.Base!.Kind != TypeKind.Func, X = new ExprInfo { RefTy = t } };

    /// <summary>The value as <paramref name="t"/>, without a word about how.</summary>
    private static Expr CastTo(Expr e, CType t, int pos) => SameType(e.Ty, t) && !e.IsLvalue ? e : new Expr(ExprKind.Cast, t, pos) { A = e };

    private Expr NamedCast()
    {
        int pos = P;
        Kw k = XKw;
        Advance();
        Expect(Tok.Lt);
        bool g = _noGt;
        _noGt = true;
        CType t = TypeId();
        _noGt = g;
        Expect(Tok.Gt);
        Expect(Tok.LParen);
        Expr e = Nested(XExpression);
        Expect(Tok.RParen);
        switch (k)
        {
            case Kw.StaticCast: return ExplicitCast(e, t, pos, false);
            case Kw.DynamicCast: return DynamicCast(e, t, pos);
            case Kw.ConstCast:
            {
                if (IsRef(t))
                {
                    if (e.Kind == ExprKind.Obj) e = Materialize(e);
                    if (!Similar(e.Ty, t.Base!)) throw Err(pos, $"invalid 'const_cast' from type '{TypeText(e.Ty)}' to type '{TypeText(t)}'");
                    return Glvalue(CastTo(AddrOf(Lvalued(e), pos), t.Base!.Ptr, pos), t, pos);
                }
                Expr v = XRvalue(Settled(e));
                if (!t.IsPtr && t.Kind != TypeKind.MemPtr || !Similar(v.Ty, t)) throw Err(pos, $"invalid 'const_cast' from type '{TypeText(e.Ty)}' to type '{TypeText(t)}'");
                return CastTo(v, t.Unq, pos);
            }
        }
        if (IsRef(t))
        {
            if (e.Kind == ExprKind.Ovl) e = Single(e);
            if (!IsGl(e)) throw Err(pos, $"invalid cast of an rvalue expression of type '{TypeText(e.Ty)}' to type '{TypeText(t)}'");
            return Glvalue(CastTo(AddrOf(Lvalued(e), pos), t.Base!.Ptr, pos), t, pos);
        }
        return Reinterpret(e, t.Unq, pos);
    }

    private Expr Reinterpret(Expr e, CType t, int pos)
    {
        if (e.Kind == ExprKind.Ovl)
        {
            if (Pick(e, t) is { } f) return FuncValue(f, t, pos);
            e = Single(e);
        }
        Expr v = XRvalue(e);
        CType s = v.Ty.Unq;
        if (_warn && (s.IsPtr || t.IsPtr)) AsBytes(v, t);
        CompileError Bad() => Err(pos, $"invalid cast from type '{TypeText(e.Ty)}' to type '{TypeText(t)}'");
        if (SameType(s, t)) return AsValueOf(v);
        if (t.IsPtr && (s.IsPtr || s.IsInteger) || (s.IsPtr && t.IsInteger)) { if (t.IsInteger && t.Size < 8) throw Err(pos, $"cast from '{TypeText(s)}' to '{TypeText(t)}' loses precision"); return CastTo(v, t, pos); }
        if (s.Kind == TypeKind.NullPtr && (t.IsInteger || t.IsPtr)) return CastTo(v, t, pos);
        if (s.Kind == TypeKind.MemPtr && t.Kind == TypeKind.MemPtr) return CastTo(v, t, pos);
        // GCC's extension: the function that &C::f stands for.
        if (t is { Kind: TypeKind.Ptr, Base.Kind: TypeKind.Func } && s is { Kind: TypeKind.MemPtr, Base.Kind: TypeKind.Func } && v is { Kind: ExprKind.Cast, A: { } fp }) return CastTo(fp, t, pos);
        throw Bad();
    }

    /// <summary>static_cast, and what a cast in C's or a function's notation does.</summary>
    private Expr ExplicitCast(Expr e, CType t, int pos, bool cStyle)
    {
        if (e.Kind == ExprKind.List) return BraceTemp(t, e, pos);
        if (t.Kind == TypeKind.Void) return ToVoid(Discarded(e), pos);
        if (AutoIn(t) is { } a) t = a.X!.Tmpl is { } ct ? DeduceClass(ct, [e], false, pos) : DeduceAuto(t, e, pos);
        if (IsRef(t)) return CastRef(e, t, pos, cStyle);
        t = t.Unq;
        if (IsClass(t))
        {
            Complete(t);
            if (e.Kind == ExprKind.Obj && e.Ty.Struct == t.Struct) return e;
            ClassInfo x = Info(t);
            if (x.Aggregate && !x.UserCtor && !(IsClass(e.Ty) && e.Kind != ExprKind.Ovl && (e.Ty.Struct == t.Struct || DerivedFrom(e.Ty, t))) && Implicit(e, t) == null) return ConstructObj(t, [e], pos, true);
            return Coerce(e, t, pos, true);
        }
        if (t.Kind == TypeKind.Array && !cStyle) return ArrayTemp(t.Count < 0 ? CType.ArrayOf(t.Base!, 1) : t, new Expr(ExprKind.List, ListTy, pos) { Args = [e], X = new ExprInfo { Paren = true } }, pos);
        if (t.Kind is TypeKind.Array or TypeKind.Func) throw Err(pos, $"invalid cast to type '{TypeText(t)}'");
        if (e.Kind == ExprKind.Ovl)
        {
            if (Pick(e, t) is { } f) return FuncValue(f, t, pos);
            if (!cStyle) return Coerce(e, t, pos, true);
            e = Single(e);
        }
        if (IsClass(e.Ty)) return AsValueOf(XRvalue(Coerce(e, t, pos, true)));
        bool null0 = IsNullLit(e);
        Expr v = XRvalue(e);
        CType s = v.Ty.Unq;
        if (s.Kind == TypeKind.Void) throw Err(pos, $"invalid cast from type 'void' to type '{TypeText(t)}'");
        if (SameType(s, t)) return AsValueOf(v);
        if ((s.IsArith || s.Enum != null) && (t.IsArith || t.Enum != null)) return t.Kind == TypeKind.Bool ? AsValueOf(Truthy(v, pos)) : XCast(v, t, pos);
        if (IsMany(s) || IsMany(t)) return AsValueOf(XCast(v, t, pos));
        if (t.Kind == TypeKind.Bool) return AsValueOf(Truthy(v, pos));
        if (!null0 && s.IsPtr && t.IsPtr && s.Base!.Kind == TypeKind.Struct && t.Base!.Kind == TypeKind.Struct && s.Base.Struct != t.Base.Struct)
        {
            CType from = s.Base, to = t.Base;
            Complete(from, soft: true);
            Complete(to, soft: true);
            if (!CvAtLeast(CvOf(to), CvOf(from)) && !cStyle) throw Err(pos, $"invalid 'static_cast' from type '{TypeText(s)}' to type '{TypeText(t)}'");
            if (DerivedFrom(from, to)) return CastTo(UpPtr(v, to, pos, true, !cStyle), t, pos);
            if (DerivedFrom(to, from)) return DownPtr(v, to, pos, !IsThis(v));
            if (!cStyle) throw Err(pos, $"invalid 'static_cast' from type '{TypeText(s)}' to type '{TypeText(t)}'");
            return CastTo(v, t, pos);
        }
        if (e.Kind == ExprKind.Str && t.IsPtr && !t.Base!.Const && t.Base.IsArith) return CastTo(v, t, pos);
        if (StdConv(e, t) != null) return AsValueOf(ImplicitTo(e, t, pos, true));
        if (s.IsPtr && t.IsPtr && s.Base!.Kind == TypeKind.Void && t.Base!.Kind != TypeKind.Func && CvAtLeast(CvOf(t.Base), CvOf(s.Base))) return CastTo(v, t, pos);
        if (s.Kind == TypeKind.MemPtr && t.Kind == TypeKind.MemPtr)
        {
            CType c = s.X!.Class!, d = t.X!.Class!;
            if (c.Struct == d.Struct || DerivedFrom(c, d) || DerivedFrom(d, c)) { if (cStyle || SameUnq(s.Base!, t.Base!) && CvAtLeast(CvOf(t.Base!), CvOf(s.Base!)) || Similar(s.Base!, t.Base!)) return MemPtrCast(v, t, pos); }
        }
        if (cStyle) return Reinterpret(e, t, pos);
        throw Err(pos, $"invalid 'static_cast' from type '{TypeText(e.Ty)}' to type '{TypeText(t)}'");
    }

    private Expr CastRef(Expr e, CType t, int pos, bool cStyle)
    {
        CType r = t.Base!;
        if (e.Kind != ExprKind.Ovl && IsGl(e))
        {
            Expr l = Lvalued(e);
            bool cv = CvAtLeast(CvOf(r), CvOf(l.Ty));
            if (IsClass(r)) Complete(r, soft: true);
            if (Related(r, l.Ty, out bool derived) && (cv || cStyle) && (t.Kind == TypeKind.RRef || !l.XVal || (CvOf(r) & Quals.Const) != 0 || cStyle) && !IsBits(l))
            {
                if (derived) { Expr b = AsBase(l, r, pos, !cStyle); return Glvalue(CastTo(b.A!, r.Ptr, pos), t, pos); }
                return Glvalue(CastTo(AddrOf(l, pos), r.Ptr, pos), t, pos);
            }
            if (IsClass(r) && IsClass(l.Ty) && DerivedFrom(r, l.Ty))
            {
                if (!cv && !cStyle) throw Err(pos, $"invalid 'static_cast' from type '{TypeText(l.Ty)}' to type '{TypeText(t)}'");
                return Glvalue(DownPtr(AddrOf(l, pos), r, pos, false), t, pos);
            }
        }
        if (Implicit(e, t) is { } c || UserIcs(e, NoRef(t).Unq, t) != null || e.Kind != ExprKind.Ovl && IsClass(e.Ty) && ConvertBy(e, t, true) is { Ambiguous: false }) return Glvalue(PtrValue(Coerce(e, t, pos, true), pos), t, pos);
        if (!cStyle) throw Err(pos, $"invalid 'static_cast' from type '{TypeText(e.Ty)}' to type '{TypeText(t)}'");
        if (e.Kind == ExprKind.Ovl) e = Single(e);
        if (!IsGl(e)) throw Err(pos, $"invalid cast of an rvalue expression of type '{TypeText(e.Ty)}' to type '{TypeText(t)}'");
        return Glvalue(CastTo(AddrOf(Lvalued(e), pos), r.Ptr, pos), t, pos);
    }

    private Expr TypeInfoPtr(CType t, int pos) => new(ExprKind.Cast, CType.Void.Ptr, pos) { A = AddrOfVar(TypeInfoOf(t, pos), pos) };

    private Expr DynamicCast(Expr e, CType t, int pos)
    {
        bool re = IsRef(t);
        if (!re && !t.IsPtr) throw Err(pos, $"cannot 'dynamic_cast' to type '{TypeText(t)}': target is not pointer or reference");
        CType to = t.Base!;
        Expr p;
        if (re)
        {
            if (e.Kind == ExprKind.Obj) e = Materialize(e);
            p = AddrOf(Lvalued(e), pos);
        }
        else p = XRvalue(Settled(e));
        CompileError Bad(string why) => Err(pos, $"cannot 'dynamic_cast' '{TypeText(e.Ty)}' to type '{TypeText(t)}' ({why})");
        if (!p.Ty.IsPtr || !IsClass(p.Ty.Base!)) throw Bad("source is not a pointer to class");
        CType from = p.Ty.Base!;
        Complete(from);
        if (!CvAtLeast(CvOf(to), CvOf(from))) throw Bad("conversion casts away constness");
        if (to.Kind != TypeKind.Void)
        {
            if (!IsClass(to)) throw Bad("target is not pointer or reference to class");
            Complete(to);
            if (to.Struct == from.Struct) return re ? Glvalue(CastTo(p, to.Ptr, pos), t, pos) : CastTo(p, t.Unq, pos);
            if (DerivedFrom(from, to)) { Expr u = UpPtr(p, to, pos, !re); return re ? Glvalue(CastTo(u, to.Ptr, pos), t, pos) : CastTo(u, t.Unq, pos); }
        }
        if (!Info(from).Polymorphic) throw Bad("source type is not polymorphic");
        if (to.Kind == TypeKind.Void)
        {
            var (set, v) = Once(p);
            Expr table = new(ExprKind.Cast, CType.Long.Ptr, pos) { A = VptrOf(VarRef(v, pos), from, pos) };
            Expr off = new(ExprKind.Deref, CType.Long, pos) { A = PtrAdd(table, -16, CType.Long.Ptr, pos) };
            Expr whole = new(ExprKind.Add, t.Unq, pos) { A = new Expr(ExprKind.Cast, t.Unq, pos) { A = VarRef(v, pos) }, B = off };
            return Then(set, new Expr(ExprKind.Cond, t.Unq, pos) { A = new Expr(ExprKind.Ne, CType.Int, pos) { A = VarRef(v, pos), B = new Expr(ExprKind.Int, v.Ty, pos) }, B = whole, C = new Expr(ExprKind.Int, t.Unq, pos) });
        }
        Expr got = new(ExprKind.Cast, to.Ptr, pos) { A = LibCall(re ? "__ftl_dyncast_ref" : "__ftl_dyncast", pos, new Expr(ExprKind.Cast, CType.Void.Ptr, pos) { A = p }, TypeInfoPtr(from.Unq, pos), TypeInfoPtr(to.Unq, pos)) };
        return re ? Glvalue(got, t, pos) : new Expr(ExprKind.Cast, t.Unq, pos) { A = got.A };
    }

    private Expr TypeidExpr()
    {
        int pos = P;
        Advance();
        Expect(Tok.LParen);
        CType ti = InSpace(_std, N("type_info"))?.Ty ?? throw Err(pos, "must '#include <typeinfo>' before using 'typeid'");
        Complete(ti);
        CType c = ti.With(Quals.Const);
        Expr Of(CType t)
        {
            t = NoRef(t).Unq;
            if (IsClass(t)) Complete(t);
            return DerefOf(new Expr(ExprKind.Cast, c.Ptr, pos) { A = AddrOfVar(TypeInfoOf(t, pos), pos) }, pos);
        }
        if (IsTypeIdHere(_i))
        {
            CType t = Nested(TypeId);
            Expect(Tok.RParen);
            return Of(t);
        }
        // Only an object with a dynamic type is evaluated.
        int at = _i;
        _unevaluated++;
        int lives = _lives;
        Expr e;
        try { e = Nested(XExpression); if (e.Kind == ExprKind.Ovl) e = Single(e); }
        finally { _unevaluated--; _lives = lives; }
        if (IsClass(e.Ty) && IsGl(e) && Info(e.Ty).Polymorphic && _unevaluated == 0)
        {
            _i = at;
            e = Lvalued(Nested(XExpression));
            Expect(Tok.RParen);
            bool check = e.Kind == ExprKind.Deref && e.X?.RefTy == null && !IsThis(e.A!);
            Expr p = AddrOf(e, pos);
            if (check)
            {
                var (set, v) = Once(p);
                p = Then(set, new Expr(ExprKind.Cond, v.Ty, pos) { A = new Expr(ExprKind.Ne, CType.Int, pos) { A = VarRef(v, pos), B = new Expr(ExprKind.Int, v.Ty, pos) }, B = VarRef(v, pos), C = new Expr(ExprKind.Comma, v.Ty, pos) { A = LibCall("__ftl_throw_bad_typeid", pos), B = new Expr(ExprKind.Int, v.Ty, pos) } });
            }
            Expr table = new(ExprKind.Cast, c.Ptr.Ptr, pos) { A = VptrOf(p, e.Ty, pos) };
            return DerefOf(new Expr(ExprKind.Deref, c.Ptr, pos) { A = PtrAdd(table, -8, c.Ptr.Ptr, pos) }, pos);
        }
        Expect(Tok.RParen);
        return Of(e.Ty);
    }

    private bool IsTypeIdHere(int i)
    {
        int s = _i;
        _i = i;
        try { if (!XStartsType()) return false; SkipTypeId(); return K is Tok.RParen or Tok.Comma; }
        catch (CompileError e) when (!e.Fatal) { return false; }
        finally { _i = s; }
    }

    // ---- new and delete ----

    private bool HasCookie(CType el, Func? delete)
    {
        CType e = ElementOf(el);
        return IsClass(e) && (!Info(e).TrivialDtor && (Info(e).Dtor?.X!.Deleted != true || MembersNeedDtor(e)) || delete is { X.Cls: not null } && delete.Ty.Params.Length == 2 && delete.Ty.Params[1].IsInteger);
    }

    /// <summary>A deleted destructor still counts when a member or base has one that does something.</summary>
    private static bool MembersNeedDtor(CType c) => c.Struct!.Fields.Exists(f => ElementOf(f.Ty) is { } t && IsClass(t) && !Info(t).TrivialDtor);

    /// <summary>A class's operator delete[] that wants the size, when there is none that does not.</summary>
    private Func? SizedDelete(CType el) => MemberOf(el, N("operator delete[]")) is { Fns: { } l } && !l.Exists(q => q.Ty.Params.Length == 1) ? l.Find(q => q.Ty.Params.Length == 2 && q.Ty.Params[1].IsInteger) : null;

    private static int Cookie(CType el) => Math.Max(8, el.Align > 8 ? el.Align : 8);

    /// <summary>The functions called operator new or delete that a class has, or those everybody has.</summary>
    private Sym Allocation(CType t, string name, bool global, int pos)
    {
        CType e = ElementOf(t);
        if (!global && IsClass(e) && MemberOf(e, N(name)) is { Kind: SK.Func } m) return m;
        bool lib = _lib;
        _lib = true;
        Sym? s = InSpace(_global, N(name));
        // The program's own replace the library's of the same type.
        if (s is { User: true } && InSpace(_root, N(name)) is { Fns: { } lf })
            s = new Sym { Kind = SK.Func, Name = s.Name, Owner = s.Owner, User = true, Tmpls = s.Tmpls, Fns = [.. s.Fns ?? [], .. lf.Where(f => s.Fns?.Exists(g => SameSig(f.Ty, g.Ty, false)) != true)] };
        _lib = lib;
        return s ?? throw Err(pos, $"the library has no '{name}'");
    }

    private CType AlignVal(int pos) => InSpace(_std, N("align_val_t"))?.Ty ?? throw Err(pos, "no std::align_val_t");

    private Expr DeleteCall(CType t, Expr p, bool array, Expr? size, int pos, bool global = false, bool undo = false)
    {
        string name = array ? "operator delete[]" : "operator delete";
        Sym s = Allocation(t, name, global, pos);
        CType e = ElementOf(t);
        p = CastTo(p, CType.Void.Ptr, pos);
        bool sized = size != null;
        size ??= IntLit(e.Size, pos, CType.ULong);
        if (s.Owner.Kind == ScopeKind.Class)
        {
            // Without a size when there is a choice.
            Func? one = null, two = null;
            foreach (Func f in s.Fns!)
            {
                int n = f.Ty.Params.Length;
                if (n == 1) one = f;
                else if (n == 2 && f.Ty.Params[1].IsInteger && f.Ty.Params[1].Enum == null) two = f;
                else if (!undo && n >= 2 && IsClass(f.Ty.Params[1]) && f.Ty.Params[1].Struct!.Name == "destroying_delete_t")
                    return BuildCall(f, null, [CastTo(p, f.Ty.Params[0].Unq, pos), ConstructObj(f.Ty.Params[1].Unq, [], pos, true)], pos);
            }
            Func g = one ?? two ?? throw Err(pos, $"no suitable '{name}' for '{TypeText(e)}'");
            if (g.X!.Deleted) throw Err(pos, $"use of deleted function '{Pretty(g)}'");
            CheckAccess(e, g.X.Access, pos, g);
            return BuildCall(g, null, g == one ? [p] : [p, size], pos);
        }
        List<Expr> a = [p];
        if (!array || sized) a.Add(size);
        if (e.Align > 16) a.Add(new Expr(ExprKind.Int, AlignVal(pos), pos) { I = e.Align });
        Cand c = Resolve(s.Fns, s.Tmpls, a, null, null, pos, default, out _) ?? Resolve(s.Fns, s.Tmpls, a = e.Align > 16 ? [p, a[^1]] : [p], null, null, pos, default, out _) ?? throw Err(pos, $"no suitable '{name}'");
        return BuildCall(c.F, null, a, pos);
    }

    private Expr NewExpr(bool global)
    {
        int pos = P;
        Advance();
        List<Expr>? place = null;
        bool g0 = _noGt;
        if (K == Tok.LParen && !(IsTypeIdHere(_i + 1) && !TypeFollows(Matching(_i) + 1))) { Advance(); place = ListOf(Tok.RParen, InitClause); }
        CType t;
        Expr? count = null;
        bool array = false;
        Template? ctad = null;
        if (K == Tok.LParen)
        {
            Advance();
            // (T[n]) may have a size that is known only when it runs.
            XSpec s = XSpecifiers(typeOnly: true);
            ctad = s.Ctad;
            t = NewPointers(s.Ty, pos);
            if (K == Tok.LBracket) t = NewArray(t, ref count, ref array, pos);
            else if (K != Tok.RParen) t = XDeclarator(t, new XDecl { Abstract = true });
            Expect(Tok.RParen);
        }
        else
        {
            XSpec s = XSpecifiers(typeOnly: true);
            ctad = s.Ctad;
            t = NewPointers(s.Ty, pos);
            if (K == Tok.LBracket) t = NewArray(t, ref count, ref array, pos);
        }
        _noGt = g0;
        var g = new Given();
        if (K == Tok.LParen) { Advance(); g.Form = Tok.LParen; g.Args = ListOf(Tok.RParen, InitClause); }
        else if (K == Tok.LBrace) { g.Form = Tok.LBrace; g.E = BracedList(); }
        if (!array && t.Kind != TypeKind.Array && AutoIn(t) != null) t = Settle(t, g, ctad, pos);
        if (!array && t.Kind == TypeKind.Array) { array = true; count = t.Count >= 0 ? IntLit(t.Count, pos, CType.Long) : null; t = t.Base!; }
        if (array && count == null) count = IntLit(SizedBy(CType.ArrayOf(t, -1), g.E ?? new Expr(ExprKind.List, ListTy, pos) { Args = [.. g.Args ?? throw Err(pos, "expected an array size in 'new'")], X = new ExprInfo { Paren = true } }, pos).Count, pos, CType.Long);
        CType el = ElementOf(t);
        if (IsClass(el)) { Complete(el); if (Info(el).Abstract) throw Err(pos, $"invalid new-expression of abstract class type '{TypeText(el)}'"); }
        if (!t.IsComplete || IsRef(t) || t.Kind is TypeKind.Void or TypeKind.Func) throw Err(pos, $"invalid use of incomplete type '{TypeText(t)}' in 'new'");
        CType u = t.Unq;
        // How many, and how much.
        Expr? sets = null;
        void Do(Expr x) => sets = sets == null ? ToVoid(x, pos) : new Expr(ExprKind.Comma, CType.Void, pos) { A = sets, B = ToVoid(x, pos) };
        Expr N1() => CopyLvalue(count!, pos);
        Expr bytes = IntLit(t.Size, pos, CType.ULong);
        int cookie = 0;
        bool isStd = false;
        if (array)
        {
            count = XCast(XRvalue(IsClass(count!.Ty) ? ScalarOperand(count, "new[]", pos, CType.Long) : count), CType.Long, pos);
            Func? del = IsClass(el) ? SizedDelete(el) : null;
            if (HasCookie(t, del)) cookie = Cookie(el);
            if (cookie > 0 && place is [{ } at0] && Allocation(t, "operator new[]", global, pos) is var af && Resolve(af.Fns, af.Tmpls, [bytes, at0], null, null, pos, default, out _) is { F: { X.Cls: null } pf } && pf.Ty.Params is [_, { Kind: TypeKind.Ptr, Base.Kind: TypeKind.Void }]) cookie = 0;
            bool known = TryConstInt(count, out long nk) && nk >= 0;
            if (!known) { var (s, v) = Once(count); Do(s); count = VarRef(v, pos); }
            else count = IntLit(nk, pos, CType.Long);
            if (known) bytes = IntLit(nk * t.Size + cookie, pos, CType.ULong);
            else
            {
                Do(LibCall("__ftl_new_array_length", pos, N1(), IntLit(Math.Max(t.Size, 1), pos, CType.ULong), IntLit(cookie, pos, CType.ULong)));
                if (g.E != null && g.E.Args.Length > 0) Do(LibCall("__ftl_new_array_init_length", pos, N1(), IntLit(g.E.Args is [{ } s1] && IsStrFor(s1, CType.ArrayOf(t, -1)) ? s1.Ty.Count : g.E.Args.Length, pos, CType.Long)));
                bytes = new Expr(ExprKind.Mul, CType.ULong, pos) { A = new Expr(ExprKind.Cast, CType.ULong, pos) { A = N1() }, B = IntLit(t.Size, pos, CType.ULong) };
                if (cookie > 0) bytes = new Expr(ExprKind.Add, CType.ULong, pos) { A = bytes, B = IntLit(cookie, pos, CType.ULong) };
            }
        }
        // The allocation function.
        string name = array ? "operator new[]" : "operator new";
        Sym fns = Allocation(t, name, global, pos);
        List<Expr> args = [bytes];
        Expr al = new(ExprKind.Int, CType.Int, pos);
        bool over = el.Align > 16;
        if (over) al = new Expr(ExprKind.Int, AlignVal(pos), pos) { I = el.Align };
        if (_lib && place is [{ } lp] && lp.Ty.IsPtr) place = [CastTo(lp, CType.Void.Ptr, pos)];     // of a const member too
        if (place != null) args.AddRange(place);
        Cand? c = null;
        bool amb = false;
        if (over)
        {
            List<Expr> wide = [bytes, al, .. place ?? []];
            c = Resolve(fns.Fns, fns.Tmpls, wide, null, null, pos, default, out amb);
            if (c != null) args = wide;
        }
        c ??= Resolve(fns.Fns, fns.Tmpls, args, null, null, pos, default, out amb) ?? throw Err(pos, $"no matching function for call to '{name}({ArgTexts(args)})'");
        Func alloc = c.F;
        if (alloc.X!.Access != 0) CheckAccess(el, alloc.X.Access, pos, alloc);
        isStd = place is [{ } pl] && alloc.X.Cls == null && alloc.Ty.Params is [_, { Kind: TypeKind.Ptr, Base.Kind: TypeKind.Void }];
        Expr got;
        if (isStd) got = CastTo(XRvalue(Coerce(place![0], CType.Void.Ptr, pos)), CType.Void.Ptr, pos);
        else got = BuildCall(alloc, null, args, pos);
        var (sp, p) = Once(got);
        Do(sp);
        Expr Raw() => VarRef(p, pos);
        Expr first = cookie == 0 ? new Expr(ExprKind.Cast, u.Ptr, pos) { A = Raw() } : PtrAdd(Raw(), cookie, u.Ptr, pos);
        Var q = p;
        Expr? make = null;
        if (cookie > 0)
        {
            var (s2, v2) = Once(first);
            q = v2;
            make = new Expr(ExprKind.Comma, CType.Void, pos) { A = ToVoid(s2, pos), B = ToVoid(new Expr(ExprKind.Assign, CType.Long, pos) { A = new Expr(ExprKind.Deref, CType.Long, pos) { A = PtrAdd(VarRef(q, pos), -8, CType.Long.Ptr, pos) }, B = N1() }, pos) };
        }
        Expr Obj() => DerefOf(new Expr(ExprKind.Cast, u.Ptr, pos) { A = VarRef(q, pos) }, pos);
        Expr? init = array ? NewElements(t, u, Obj, count!, g, pos) : InitCode(t.Kind == TypeKind.Array ? t : u, Obj(), g, pos, "new");
        if (init != null)
        {
            init = ToVoid(init, pos);
            if (MayThrow(init) && !isStd && Freeing(t, array, global, alloc, place, over, pos) is { } fd)
                init = new Expr(ExprKind.Guard, CType.Void, pos) { A = init, B = ToVoid(fd(Raw()), pos) };
            make = make == null ? init : new Expr(ExprKind.Comma, CType.Void, pos) { A = make, B = init };
        }
        CType rt = t.Ptr;
        Expr res = new(ExprKind.Cast, rt, pos) { A = VarRef(q, pos) };
        if (IsNoThrow(alloc) && !isStd && (make != null))
        {
            // It may give nothing.
            Expr some = new(ExprKind.Ne, CType.Int, pos) { A = Raw(), B = new Expr(ExprKind.Int, CType.Void.Ptr, pos) };
            return new Expr(ExprKind.Comma, rt, pos) { A = sets!, B = new Expr(ExprKind.Cond, rt, pos) { A = some, B = new Expr(ExprKind.Comma, rt, pos) { A = make, B = res }, C = new Expr(ExprKind.Int, rt, pos) } };
        }
        if (make != null) Do(make);
        return new Expr(ExprKind.Comma, rt, pos) { A = sets!, B = res };
    }

    /// <summary>What gives the memory back when the constructor throws: null when nothing fits a placement form.</summary>
    private Func<Expr, Expr>? Freeing(CType t, bool array, bool global, Func alloc, List<Expr>? place, bool over, int pos)
    {
        if (place == null) return p => DeleteCall(t, p, array, IntLit(t.Size, pos, CType.ULong), pos, global, true);
        Sym s = Allocation(t, array ? "operator delete[]" : "operator delete", global, pos);
        foreach (Func f in s.Fns ?? [])
        {
            if (f.Ty.Params.Length != alloc.Ty.Params.Length) continue;
            bool same = true;
            for (int k = 1; k < f.Ty.Params.Length; k++) same &= SameType(f.Ty.Params[k].Unq, alloc.Ty.Params[k].Unq);
            if (same && place.TrueForAll(IsSimple)) return p => BuildCall(f, null, f.Ty.Params.Length == place.Count + 2 ? [p, new Expr(ExprKind.Int, AlignVal(pos), pos) { I = ElementOf(t).Align }, .. place.Select(x => CopyLvalue(x, pos))] : [p, .. place.Select(x => CopyLvalue(x, pos))], pos);
        }
        return null;
    }

    private bool TypeFollows(int i)
    {
        // After (T): another type, or the parenthesized one, means that T was a placement argument.
        if (_t[i].Kind == Tok.LParen) return IsTypeIdHere(i + 1);
        int s = _i;
        _i = i;
        bool r = XStartsType();
        _i = s;
        return r;
    }

    private CType NewPointers(CType t, int pos)
    {
        for (; ; )
        {
            var a = new Attrs();
            if (K == Tok.Star) { Advance(); t = PtrTo(t, pos); t = AddQ(t, CvSeq(ref a)); }
            else if (IsMemberPointer(out _)) return XDeclarator(t, new XDecl { Abstract = true });
            else return t;
        }
    }

    private CType NewArray(CType t, ref Expr? count, ref bool array, int pos)
    {
        array = true;
        Expect(Tok.LBracket);
        if (K != Tok.RBracket) count = Nested(XExpression);
        Expect(Tok.RBracket);
        var dims = new List<long>();
        while (Accept(Tok.LBracket)) { dims.Add(XConstInt()); Expect(Tok.RBracket); }
        for (int k = dims.Count - 1; k >= 0; k--) t = CType.ArrayOf(t, dims[k]);
        return t;
    }

    private Expr? NewElements(CType t, CType u, Func<Expr> obj, Expr count, in Given g, int pos)
    {
        CType el = ElementOf(t);
        long per = el.Size == 0 ? 1 : t.Size / el.Size;
        Expr Base(long skip) => skip == 0 ? new Expr(ExprKind.Cast, el.Unq.Ptr, pos) { A = MakeAddr(obj(), pos) } : PtrAdd(MakeAddr(obj(), pos), skip * t.Size, el.Unq.Ptr, pos);
        Expr All() => per == 1 ? CopyLvalue(count, pos) : new Expr(ExprKind.Mul, CType.Long, pos) { A = CopyLvalue(count, pos), B = IntLit(per, pos, CType.Long) };
        if (g.None)
        {
            if (!IsClass(el)) return null;
            Func d = DefaultCtor(el.Unq) ?? throw Err(pos, $"no matching function for call to '{TypeText(el.Unq)}::{_names.Name(Info(el).Name)}()'");
            if (d.X!.Deleted) throw Err(pos, $"use of deleted function '{Pretty(d)}'");
            CheckAccess(el, d.X.Access, pos, d);
            if (d.X.Synth == Synth.DefaultCtor && Info(el).TrivialDefault) return null;
            return ConstructMany(Base(0), All(), 0, pos, o => CtorCall(d, o, [], pos, true));
        }
        Expr list = g.E ?? new Expr(ExprKind.List, ListTy, pos) { Args = [.. g.Args!], X = new ExprInfo { Paren = true } };
        long n = list.Args.Length;
        Expr? first = null;
        if (n > 0)
        {
            CType at = SizedBy(CType.ArrayOf(t, -1), list, pos);
            n = at.Count;
            first = AggregateAt(at.Unq, new Expr(ExprKind.Deref, at.Unq, pos) { A = new Expr(ExprKind.Cast, at.Unq.Ptr, pos) { A = MakeAddr(obj(), pos) } }, list, pos);
            if (count.Kind == ExprKind.Int && count.I == n) return first;
        }
        Expr rest;
        if (ZeroInit(el))
        {
            Expr left = n == 0 ? CopyLvalue(count, pos) : new Expr(ExprKind.Sub, CType.Long, pos) { A = CopyLvalue(count, pos), B = IntLit(n, pos, CType.Long) };
            rest = ToVoid(RuntimeCall("memset", pos, new Expr(ExprKind.Cast, CType.Void.Ptr, pos) { A = Base(n) }, IntLit(0, pos), new Expr(ExprKind.Mul, CType.ULong, pos) { A = new Expr(ExprKind.Cast, CType.ULong, pos) { A = left }, B = IntLit(t.Size, pos, CType.ULong) }), pos);
        }
        else rest = ConstructMany(Base(0), All(), n * per, pos, o => BuildInto(ListInit(el.Unq, new Expr(ExprKind.List, ListTy, pos), pos, false), o, pos));
        return first == null ? rest : new Expr(ExprKind.Comma, CType.Void, pos) { A = first, B = rest };
    }

    private Expr DeleteExpr(bool global)
    {
        int pos = P, from = _i;
        Advance();
        bool array = false;
        if (K == Tok.LBracket && Peek() == Tok.RBracket) { Advance(); Advance(); array = true; }
        Expr e = XCastExpr();
        if (IsClass(e.Ty))
        {
            // A class that converts to one pointer type.
            var fns = new List<Func>();
            Conversions(e.Ty, fns, []);
            Func f = fns.Find(q => NoRef(q.Ty.Base!).IsPtr) ?? throw Err(pos, $"type '{TypeText(e.Ty)}' argument given to 'delete', expected pointer");
            e = BuildCall(f, e, [], pos);
        }
        e = XRvalue(e);
        if (e.Ty.Kind == TypeKind.NullPtr || !e.Ty.IsPtr) throw Err(pos, $"type '{TypeText(e.Ty)}' argument given to 'delete', expected pointer");
        CType t = e.Ty.Base!;
        if (t.Kind == TypeKind.Array) t = t.Base!;
        CType el = ElementOf(t).Unq;
        var (set, v) = Once(new Expr(ExprKind.Cast, t.Unq.Ptr, pos) { A = e });
        Expr V() => VarRef(v, pos);
        Expr body;
        if (IsClass(el)) Complete(el, soft: true);
        if (IsClass(el) && Info(el) is { Laid: true, Dtor: { } d } x)
        {
            if (d.X!.Deleted) throw Err(pos, $"use of deleted function '{Pretty(d)}'");
            CheckAccess(el, d.X.Access, pos, d);
            if (!array) DeleteWarnings(el, from);
            if (array)
            {
                Func? del = SizedDelete(el);
                if (HasCookie(t, del))
                {
                    int ck = Cookie(el);
                    Expr n() => new(ExprKind.Deref, CType.Long, pos) { A = PtrAdd(V(), -8, CType.Long.Ptr, pos) };
                    long per = t.Size / Math.Max(el.Size, 1);
                    Expr size = new(ExprKind.Add, CType.ULong, pos) { A = new Expr(ExprKind.Mul, CType.ULong, pos) { A = new Expr(ExprKind.Cast, CType.ULong, pos) { A = n() }, B = IntLit(t.Size, pos, CType.ULong) }, B = IntLit(ck, pos, CType.ULong) };
                    var (sz, zv) = Once(size);
                    Expr free = DeleteCall(t, PtrAdd(V(), -ck, CType.Void.Ptr, pos), true, VarRef(zv, pos), pos, global);
                    Expr total = per == 1 ? n() : new Expr(ExprKind.Mul, CType.Long, pos) { A = n(), B = IntLit(per, pos, CType.Long) };
                    body = new Expr(ExprKind.Comma, CType.Void, pos) { A = ToVoid(sz, pos), B = After(x.TrivialDtor ? new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) } : DestroyMany(new Expr(ExprKind.Cast, el.Ptr, pos) { A = V() }, total, pos), free, pos) };
                }
                else body = ToVoid(DeleteCall(t, V(), true, null, pos, global), pos);
            }
            else if (d.X.Virtual && !global) body = ToVoid(VirtualDestroy(V(), el, 1, pos), pos);
            else if (Destroying(el, global)) body = ToVoid(DeleteCall(t, V(), false, null, pos, global), pos);
            else
            {
                Expr whole = V();
                if (d.X.Virtual)
                {
                    // ::delete of a base: the memory begins where the whole object does.
                    var (sw, w) = Once(new Expr(ExprKind.Add, CType.Void.Ptr, pos) { A = new Expr(ExprKind.Cast, CType.Void.Ptr, pos) { A = V() }, B = new Expr(ExprKind.Deref, CType.Long, pos) { A = PtrAdd(VptrOf(V(), el, pos), -16, CType.Long.Ptr, pos) } });
                    set = new Expr(ExprKind.Comma, CType.Void, pos) { A = ToVoid(set, pos), B = new Expr(ExprKind.Cond, CType.Void, pos) { A = new Expr(ExprKind.Ne, CType.Int, pos) { A = V(), B = new Expr(ExprKind.Int, v.Ty, pos) }, B = ToVoid(sw, pos), C = new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) } } };
                    whole = VarRef(w, pos);
                }
                Expr free = DeleteCall(t, whole, false, null, pos, global);
                body = d.X.Virtual ? After(VirtualDestroy(V(), el, 0, pos), free, pos) : x.TrivialDtor ? ToVoid(free, pos) : After(DtorCall(V(), el, pos, true), free, pos);
            }
        }
        else body = ToVoid(DeleteCall(IsClass(el) ? CType.Char : t.Kind == TypeKind.Void ? CType.Char : t, V(), array, null, pos, true), pos);
        Expr some = new(ExprKind.Ne, CType.Int, pos) { A = V(), B = new Expr(ExprKind.Int, v.Ty, pos) };
        return new Expr(ExprKind.Comma, CType.Void, pos) { A = ToVoid(set, pos), B = new Expr(ExprKind.Cond, CType.Void, pos) { A = some, B = body, C = new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) } } };
    }

    private bool Destroying(CType el, bool global) => !global && MemberOf(el, N("operator delete")) is { Fns: { } l } && l.Exists(f => f.Ty.Params is [_, { Kind: TypeKind.Struct, Struct.Name: "destroying_delete_t" }, ..]);

    /// <summary>One, then the other even when the first throws.</summary>
    private Expr After(Expr a, Expr b, int pos)
    {
        if (MayThrow(a)) a = new Expr(ExprKind.Guard, CType.Void, pos) { A = ToVoid(a, pos), B = ToVoid(CopyLvalue(b, pos), pos) };
        return new Expr(ExprKind.Comma, CType.Void, pos) { A = ToVoid(a, pos), B = ToVoid(b, pos) };
    }
}
