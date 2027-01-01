using System.Text;
using Ftlc.Support;

namespace Ftlc.Front;

// Names with two underscores that the compiler answers itself: type traits and builtins that only C++ has.
public sealed partial class Parser
{
    private bool Attempt(Action a)
    {
        int lives = _lives, i = _i;
        _sfinae++;
        _unevaluated++;
        try { a(); return true; }
        catch (CompileError e) when (!e.Fatal) { _i = i; return false; }
        finally { _sfinae--; _unevaluated--; _lives = lives; }
    }

    private Expr BoolLit(bool v, int pos) => IntLit(v ? 1 : 0, pos, CType.Bool);

    private Expr CString(string s, int pos)
    {
        Expr e = MakeString([.. Encoding.UTF8.GetBytes(s), 0], CType.Char, pos);
        e.Ty = CType.ArrayOf(CType.Char.With(Quals.Const), e.Ty.Count);
        return e;
    }

    /// <summary>At a name that starts with two underscores and that no declaration gave.</summary>
    private Expr? SpecialName(string n, int pos)
    {
        switch (n)
        {
            case "__func__" or "__FUNCTION__" when _fn != null: Advance(); return CString(_fn.X?.Cls is { } lc && Info(lc).Lambda ? "operator()" : OwnName(_fn), pos);
            case "__PRETTY_FUNCTION__": Advance(); return CString(_fn == null || _fn == _initFn ? "top level" : Signature(_fn), pos);
            case "__null" when !_lib: Advance(); return new Expr(ExprKind.Int, CType.Long, pos) { X = new ExprInfo { NullLit = true } };
            case "__integer_pack": return null;
        }
        if (Peek() != Tok.LParen && Peek() != Tok.Lt) return null;
        if (Peek() == Tok.LParen && (n.StartsWith("__is_", StringComparison.Ordinal) || n.StartsWith("__has_", StringComparison.Ordinal) || n is "__reference_binds_to_temporary" or "__reference_constructs_from_temporary" or "__reference_converts_from_temporary" or "__array_rank" or "__array_extent"))
            return Trait(n, pos);
        if (!n.StartsWith("__builtin_", StringComparison.Ordinal)) return TryBuiltin(n, pos);
        string b = n[10..];
        if (b.StartsWith("ftl_", StringComparison.Ordinal) && FtlSpecial(b[4..], pos) is { } f) return f;
        switch (b)
        {
            case "is_constant_evaluated": Advance(); Advance(); Expect(Tok.RParen); return new Expr(ExprKind.Builtin, CType.Bool, pos) { Name = "is_consteval" };
            case "addressof":
            {
                Expr e = One(pos);
                return AddrOf(Lvalued(e.Kind == ExprKind.Ovl ? Single(e) : e), pos);
            }
            case "launder": return XRvalue(Settled(One(pos)));
            case "bit_cast":
            {
                Advance(); Expect(Tok.LParen);
                CType t = TypeId().Unq;
                Expect(Tok.Comma);
                Expr e = Nested(XAssignment);
                Expect(Tok.RParen);
                return BitCast(e, t, pos);
            }
            case "source_location" or "FUNCTION" or "PRETTY_FUNCTION" or "FILE" or "LINE" or "COLUMN" or "FILE_NAME":
            {
                Advance(); Advance(); Expect(Tok.RParen);
                int here = _defaultPos != 0 ? _defaultPos : pos;
                SourceFile? file = _map.Find(here);
                (int Line, int Column) l = file?.LineOf(here) ?? (0, 0);
                Func? caller = _fn;
                if (b == "LINE") return IntLit(l.Line, pos);
                if (b == "COLUMN") return IntLit(l.Column, pos);
                if (b == "FILE") return new Expr(ExprKind.Decay, CType.Char.With(Quals.Const).Ptr, pos) { A = CString(file?.Path ?? "", pos) };
                string s = caller == null || caller == _initFn ? "" : b == "FUNCTION" ? caller.X is { } cx ? cx.Dtor || cx.Conv ? OwnName(caller) : _names.Name(cx.Name) : caller.Name : Signature(caller);
                return new Expr(ExprKind.Decay, CType.Char.With(Quals.Const).Ptr, pos) { A = CString(s, pos) };
            }
            case "constant_p":
            {
                Expr e = Unevaluated(() => One(pos));
                return IntLit(e.Kind != ExprKind.Ovl && e.Ty.IsScalar && !HasEffects(e) && ConstEval(XRvalue(e), out Const c) && !c.IsAddress ? 1 : 0, pos);
            }
            case "popcountg" or "clzg" or "ctzg": return Generic(b, pos);
            case "operator_new" or "operator_delete":
            {
                Advance();
                List<Expr> a = ArgsOf();
                Sym s = Allocation(CType.Int, b == "operator_new" ? "operator new" : "operator delete", true, pos);
                Cand c = Resolve(s.Fns, s.Tmpls, a, null, null, pos, default, out _) ?? throw Err(pos, "no such allocation function");
                return BuildCall(c.F, null, a, pos);
            }
            case "is_corresponding_member" or "is_pointer_interconvertible_with_class":
            {
                return MemberPointerTrait(b == "is_corresponding_member");
            }
            case "offsetof": return OffsetofX(pos);
            case "types_compatible_p":
            {
                Advance(); Expect(Tok.LParen);
                CType x = TypeId();
                Expect(Tok.Comma);
                CType y = TypeId();
                Expect(Tok.RParen);
                return IntLit(SameType(x.Unq, y.Unq) ? 1 : 0, pos);
            }
            case "va_arg":
            {
                Advance(); Expect(Tok.LParen);
                Expr ap = Nested(XAssignment);
                Expect(Tok.Comma);
                CType t = TypeId();
                Expect(Tok.RParen);
                if (IsClass(t))
                {
                    if (!TrivialToPass(t)) return DerefOf(new Expr(ExprKind.VaArg, PtrTo(t.Unq, pos), pos) { A = ap }, pos);
                    return MakeObj(t.Unq, pos, to => new Expr(ExprKind.Assign, t.Unq, pos) { A = to, B = new Expr(ExprKind.VaArg, t.Unq, pos) { A = ap } });
                }
                return new Expr(ExprKind.VaArg, t.Unq, pos) { A = ap };
            }
        }
        return TryBuiltin(n, pos) is { } r ? Bridge(r) : RuntimeBuiltin(b, pos);
    }

    private static Expr Bridge(Expr e) => e;

    /// <summary>__builtin_strlen: the runtime's function of the name after the prefix.</summary>
    private Expr? RuntimeBuiltin(string b, int pos)
    {
        if (!_prog.Runtime.TryGetValue(b, out Func? f)) return null;
        Advance();
        return new Expr(ExprKind.FuncRef, f.Ty, pos) { Fn = f };
    }

    /// <summary>As __PRETTY_FUNCTION__ gives it.</summary>
    private string OwnName(Func f) => f.X is not { } x ? f.Name : x.Dtor ? "~" + _names.Name(Info(x.Cls!).Name) : x.Conv ? "operator " + TypeText(f.Ty.Base!) : _names.Name(x.Name);

    private string AssertIn() => _fn == _initFn ? "" : Signature(_fn!);

    private string Signature(Func f)
    {
        if (f.X == null || f.Name == "main" && f.X.Cls == null) return f.X == null ? f.Name : TypeText(f.Ty.Base!) + " " + f.Name + ParamText(f);
        FuncInfo x = f.X;
        var s = new StringBuilder();
        if (x.Constexpr && !(x.Cls != null && Info(x.Cls).Lambda)) s.Append(x.Consteval ? "consteval " : "constexpr ");
        if (x.Static && x.Cls != null) s.Append("static ");
        if (!x.Ctor && !x.Dtor && !x.Conv) s.Append(x.Tmpl != null && x.Tmpl.RetPat is { } rp && IsDependent(rp) ? PatternText(x.Tmpl, rp) : TypeText(x.RetWant != null && x.Tmpl != null ? x.RetWant : f.Ty.Base!)).Append(' ');
        bool generic = x.Cls != null && Info(x.Cls) is { Tmpl: not null, Lambda: false };
        if (generic) { ClassInfo ci = Info(x.Cls!); s.Append(ScopeText(ci.Scope.Space)).Append(_names.Name(ci.Name)).Append('<').Append(string.Join(", ", ci.Tmpl!.Params.Select(p => _names.Name(p.Name) + (p.Pack ? " ..." : "")))).Append(">::"); }
        else s.Append(ScopeText(x.Scope is { Kind: ScopeKind.Class } or { Kind: ScopeKind.Namespace } ? x.Scope : x.Cls != null ? Info(x.Cls).Scope : x.Scope));
        s.Append(OwnName(f)).Append(ParamText(f));
        bool open = false;
        if (x.Tmpl != null && x.Args != null) With(x.Tmpl, x.Args);
        if (generic) With(Info(x.Cls!).Tmpl!, Info(x.Cls!).Args);
        return open ? s.Append(']').ToString() : s.ToString();
        void With(Template t, TArg[] args)
        {
            for (int k = 0; k < t.Params.Length && k < args.Length; k++)
            {
                s.Append(open ? "; " : " [with ");
                open = true;
                string a = ArgsText([args[k]]);
                a = a[1..^1].TrimEnd();
                s.Append(ParamName(t, k)).Append(" = ").Append(args[k].Pack != null ? "{" + a + "}" : a);
            }
        }
    }

    private string ParamName(Template t, int k) => t.Params[k].Name > 0 ? _names.Name(t.Params[k].Name) : t.Params[k].Name < 0 ? $"auto:{k + 1}" : $"<template-parameter-1-{k + 1}>";

    private string PatternText(Template t, CType p) => p.Kind switch
    {
        TypeKind.TParam when p.X!.Index < t.Params.Length => QText(p.Q) + ParamName(t, p.X.Index),
        TypeKind.Ptr => PatternText(t, p.Base!) + "*", TypeKind.Ref => PatternText(t, p.Base!) + "&", TypeKind.RRef => PatternText(t, p.Base!) + "&&",
        _ => TypeText(p),
    };

    private string ParamText(Func f)
    {
        FuncInfo? x = f.X;
        CType[]? pats = x?.Tmpl?.ParamPats;
        var l = new List<string>();
        for (int k = 0; k < f.Ty.Params.Length; k++) l.Add(pats != null && pats.Length == f.Ty.Params.Length && IsDependent(pats[k]) ? PatternText(x!.Tmpl!, pats[k]) : TypeText(f.Ty.Params[k]));
        if (f.Ty.Variadic) l.Add("...");
        return "(" + string.Join(", ", l) + ")" + ((f.Ty.X?.FnQ ?? 0) != 0 ? " const" : "");
    }

    private List<Expr> ArgsOf() { Expect(Tok.LParen); return Nested(() => ListOf(Tok.RParen, InitClause)); }

    private Expr One(int pos)
    {
        Advance();
        List<Expr> a = ArgsOf();
        return a.Count == 1 ? a[0] : throw Err(pos, "wrong number of arguments to a builtin");
    }

    private Expr BitCast(Expr e, CType t, int pos)
    {
        if (e.Kind == ExprKind.Ovl) e = Single(e);
        if (IsClass(t)) Complete(t);
        if (t.Size != e.Ty.Size) throw Err(pos, $"'__builtin_bit_cast' source size '{e.Ty.Size}' not equal to destination type size '{t.Size}'");
        Expr src = IsGl(e) || IsClass(e.Ty) ? AddrOf(Lvalued(e.Kind == ExprKind.Obj ? Materialize(e) : e), pos) : AddrOf(Materialize(e), pos);
        src = new Expr(ExprKind.Cast, CType.Void.Ptr, pos) { A = src };
        if (Aggregates(t)) return MakeObj(t, pos, to => new Expr(ExprKind.Init, CType.Void, pos) { B = new Expr(ExprKind.Cast, CType.Void.Ptr, pos) { A = MakeAddr(CopyLvalue(to, pos), pos) }, C = src, I = t.Size });
        Var v = NewTemp(t, pos);
        Expr copy = new(ExprKind.Init, CType.Void, pos) { B = new Expr(ExprKind.Cast, CType.Void.Ptr, pos) { A = AddrOfVar(v, pos) }, C = src, I = t.Size };
        return new Expr(ExprKind.Comma, t, pos) { A = copy, B = VarRef(v, pos) };
    }

    private Expr Generic(string b, int pos)
    {
        Advance();
        List<Expr> a = ArgsOf();
        Expr x = XRvalue(a[0]);
        CType t = x.Ty.Unq;
        if (!t.IsInteger || t.Is128) throw Unsupported(pos, $"__builtin_{b} of '{TypeText(t)}' yet (C# port)");
        bool w = t.Size == 8;
        int extra = 32 - (int)t.Size * 8;
        var (set, v) = Once(XCast(x, w ? CType.ULong : t.Size == 4 ? CType.UInt : t, pos));
        Expr V() => Cast(VarRef(v, pos), w ? CType.ULong : CType.UInt);
        Expr r = b == "popcountg" ? Special("popcnt", CType.Int, pos, V()) : Special(b[..3], CType.Int, pos, V());
        if (b == "clzg" && !w && extra > 0) r = Binary(ExprKind.Sub, r, IntLit(extra, pos), pos);
        if (a.Count > 1) r = MakeCond(Binary(ExprKind.Ne, V(), IntLit(0, pos), pos), r, XRvalue(a[1]), pos);
        return Then(set, r);
    }

    private Expr OffsetofX(int pos)
    {
        Advance(); Expect(Tok.LParen);
        CType t = TypeId();
        Complete(t);
        Expect(Tok.Comma);
        _i--;                                               // XMember reads the '.' that a ',' stands for here
        Expr e = new(ExprKind.Deref, t, pos) { A = new Expr(ExprKind.Int, t.Ptr, pos) };
        Token[] was = _t;
        Token dot = _t[_i];
        dot.Kind = Tok.Dot;
        _t = [.. _t[_i..(_i + 1 + RestOfCall())]];
        int back = _i;
        _t[0] = dot;
        _i = 0;
        _noAccess++;
        try { while (K is Tok.Dot or Tok.LBracket) { if (K == Tok.Dot) { Advance(); e = XMember(e, pos); } else { Advance(); Expr ix = XExpression(); Expect(Tok.RBracket); e = XDeref(Arith(ExprKind.Add, XRvalue(e), XRvalue(ix), pos), pos); } } }
        finally { _noAccess--; back += _i; _t = was; _i = back; }
        Expect(Tok.RParen);
        return OffsetOf(e, pos);
    }

    private int RestOfCall()
    {
        int i = _i + 1;
        while (_t[i].Kind != Tok.RParen) i = _t[i].Kind is Tok.LParen or Tok.LBrace or Tok.LBracket ? Matching(i) + 1 : i + 1;
        return i - _i;
    }

    // ---- what the library asks of the compiler ----

    private Expr? FtlSpecial(string n, int pos)
    {
        switch (n)
        {
            case "field" or "base" or "field_name" or "alt" or "format":
            {
                Advance();
                Expect(Tok.Lt);
                bool g = _noGt;
                _noGt = true;
                long k = XConstInt();
                _noGt = g;
                Expect(Tok.Gt);
                if (n == "format") return FormatCalls((int)k, ArgsOf(), pos);
                Expect(Tok.LParen);
                Expr o = Nested(XAssignment);
                Expect(Tok.RParen);
                if (o.Kind == ExprKind.Obj) o = Materialize(o);
                o = Lvalued(o);
                if (o.Ty.Kind == TypeKind.Array) return ElementOf(o, k, pos);
                Complete(o.Ty);
                if (n == "alt") { o = FieldOf(o, o.Ty.Struct!.Fields[0], pos); n = "field"; }
                if (n == "base") return AsBase(o, Info(o.Ty).Bases[(int)k].Ty, pos, false);
                List<Field> fs = DataMembers(o.Ty);
                if (k >= fs.Count && n == "field")
                {
                    // An array inside a class that is one.
                    if (fs.Count == 1 && fs[0].Ty.Kind == TypeKind.Array && k < fs[0].Ty.Count) return ElementOf(FieldOf(o, fs[0], pos), k, pos);
                    throw Err(pos, "no such member");
                }
                if (n == "field" && fs.Count == 1 && fs[0].Ty.Kind == TypeKind.Array) return ElementOf(FieldOf(o, fs[0], pos), k, pos);
                if (n == "field")
                {
                    // Of an object that may be moved from, as std::get does it.
                    Expr of = FieldOf(o, fs[(int)k], pos);
                    if (fs[(int)k].Ty.Kind == TypeKind.RRef && !IsLv(o) && of.Ty.Kind != TypeKind.Func) of.XVal = true;
                    return of;
                }
                return new Expr(ExprKind.Decay, CType.Char.With(Quals.Const).Ptr, pos) { A = CString(_names.Name(fs[(int)k].Name), pos) };
            }
            case "fields" or "bases" or "lvalue" or "xvalue" or "user_class" or "const_obj" or "vol_obj":
            {
                Expr o = Unevaluated(() => One(pos));
                if (o.Kind == ExprKind.Ovl) o = Single(o);
                switch (n)
                {
                    case "lvalue": return BoolLit(IsLv(o), pos);
                    case "xvalue": return BoolLit(IsGl(o) && !IsLv(o), pos);
                    case "const_obj": return BoolLit((CvOf(o.Ty) & Quals.Const) != 0, pos);
                    case "vol_obj": return BoolLit((CvOf(o.Ty) & Quals.Volatile) != 0, pos);
                    case "user_class": return BoolLit(o.Ty.Kind == TypeKind.Struct && Info(o.Ty).User || o.Ty.Enum != null, pos);
                }
                Complete(o.Ty);
                return IntLit(n == "fields" ? DataMembers(o.Ty).Count : Info(o.Ty).Bases.Count, pos, CType.ULong);
            }
            case "type_name":
            {
                Expr o = Unevaluated(() => One(pos));
                return new Expr(ExprKind.Decay, CType.Char.With(Quals.Const).Ptr, pos) { A = CString(TypeText(o.Ty.Unq), pos) };
            }
            case "enum_name":
            {
                Expr o = XRvalue(One(pos));
                EnumDef en = o.Ty.Enum ?? throw Err(pos, "an enumeration is needed");
                var (set, v) = Once(o);
                CType s = CType.Char.With(Quals.Const).Ptr;
                Expr r = new(ExprKind.Int, s, pos);
                var seen = new HashSet<long>();
                foreach (Sym m in en.Members?.Map?.Values.Reverse() ?? [])
                    if (m.Val is { } mv && seen.Add(mv.I)) r = new Expr(ExprKind.Cond, s, pos) { A = new Expr(ExprKind.Eq, CType.Int, pos) { A = Cast(VarRef(v, pos), CType.Long), B = IntLit(mv.I, pos, CType.Long) }, B = new Expr(ExprKind.Decay, s, pos) { A = CString(EnumText(en) + "::" + _names.Name(m.Name), pos) }, C = r };
                return Then(set, r);
            }
            case "unwind": Advance(); Advance(); Expect(Tok.RParen); return new Expr(ExprKind.Unwind, CType.Void, pos) { X = new ExprInfo { IsThrow = true } };
            case "co_size" or "co_actor" or "co_initial" or "co_final" or "co_body": return CoBuiltin(n, pos);
            case "contract" or "broken": return ContractBuiltin(n, pos);
            case "exceptions": Advance(); Advance(); Expect(Tok.RParen); return BoolLit(true, pos);
            case "cxx26" or "optimizing" or "gfni" or "avx2" or "isa": Advance(); Advance(); Expect(Tok.RParen); return n == "cxx26" ? BoolLit(Cxx26, pos) : IntLit(0, pos, CType.Long);
            case "x87_ld": Advance(); Advance(); Expect(Tok.RParen); return BoolLit(true, pos);
            case "vector_bytes": Advance(); Advance(); Expect(Tok.RParen); return IntLit(16, pos);
            case "exc_ref" or "exc_unref" or "exc_park": { Advance(); List<Expr> a = ArgsOf(); return LibCall("__ftl_" + n, pos, [.. a.Take(1)]); }
            case "vopk" or "vop" or "vsplat" or "vsplatf" or "zmov" or "ymov" or "vgop" or "vtoint" or "vop3" or "vmaskload" or "vmaskstore" or "vmload" or "vmstore" or "vtof" or "gvop" when _lib:
                // Only behind tests of what the processor has, which the library is told is nothing.
                if (n is "vop" or "vsplat" or "vtoint" && _isaAsked == 0) return null;
                Advance();
                ArgsOf();
                Expr trap = Special("trap", CType.Void, pos);
                CType t = n is "vtoint" or "vgop" ? CType.Long : n == "vtof" ? CType.Double : CType.Void;
                return t.Kind == TypeKind.Void ? trap : new Expr(ExprKind.Comma, t, pos) { A = trap, B = ZeroOf(t, pos) };
        }
        return null;
    }

    private readonly int _isaAsked = 1;

    private static List<Field> DataMembers(CType t) => t.Struct!.Fields.FindAll(f => f.X is not { IsVptr: true } and not { IsBase: true } && f.Name != 0);

    // ---- types that a builtin computes ----

    private static readonly string[] TypeBuiltins = ["", "__underlying_type", "__make_integer_seq", "__remove_cv", "__remove_reference", "__remove_cvref", "__remove_reference_t", "__decay",
        "__add_pointer", "__add_lvalue_reference", "__add_rvalue_reference", "__type_pack_element", "__make_signed", "__make_unsigned", "__remove_pointer", "__remove_const", "__remove_volatile", "__remove_extent", "__remove_all_extents"];
    private Dictionary<int, int>? _typeBuiltins;

    private int TypeBuiltin(int i)
    {
        if (_t[i].Kind != Tok.Ident || _t[i + 1].Kind is not (Tok.LParen or Tok.Lt)) return 0;
        if (_typeBuiltins == null)
        {
            _typeBuiltins = [];
            for (int k = 1; k < TypeBuiltins.Length; k++) _typeBuiltins[N(TypeBuiltins[k])] = k;
        }
        return _typeBuiltins.TryGetValue(_t[i].Sym, out int n) && (_t[i + 1].Kind == Tok.Lt) == (n is 2 or 11) ? n : 0;
    }

    private CType BuiltinType(int which, int pos)
    {
        int at = _i;
        Advance();
        if (which is 2 or 11)
        {
            if (_pat)
            {
                int end = SkipAngles(_i);
                var t = new CType(TypeKind.Dep, 1, 1) { X = new CxxType { Key = Key(at, end) } };
                _i = end;
                return t;
            }
            if (which == 11)
            {
                TArg[] e = ReadArgs();
                long n = e[0].C.I;
                return n >= 0 && n < e.Length - 1 ? e[n + 1].Ty! : throw Err(pos, "no such element of the pack");
            }
            Advance();
            NameRef s = ReadName(true);
            Expect(Tok.Comma);
            CType ty = TypeId();
            Expect(Tok.Comma);
            bool g = _noGt;
            _noGt = true;
            long k = XConstInt();
            _noGt = g;
            Expect(Tok.Gt);
            if ((s.T ?? s.CtadOf) is not { } seq || k < 0 || k > 1 << 20) throw Err(pos, "a bad integer sequence");
            var a = new TArg[k + 1];
            a[0] = TArg.Of(ty);
            for (long i = 0; i < k; i++) a[i + 1] = TArg.Value(ty, i);
            return InstClass(seq, a, pos);
        }
        Expect(Tok.LParen);
        if (_pat) return OpaqueTo(Tok.RParen);
        CType x = TypeId();
        if (K != Tok.RParen) Expect(Tok.RParen);
        Advance();
        switch (which)
        {
            case 1:
                if (x.Unq.Enum is not { } en) throw Err(pos, $"'{TypeText(x)}' is not an enumeration");
                return en.Under;
            case 3: return x.Unq;
            case 4 or 6: return NoRef(x);
            case 5: return NoRef(x).Unq;
            case 7: return Decayed(x);
            case 8: return NoRef(x).Ptr;
            case 9: return x.Kind == TypeKind.Void ? x : RefTo(x, false);
            case 10: return x.Kind == TypeKind.Void ? x : RefTo(x, true);
            case 12 or 13:
            {
                CType y = x.Unq.Enum != null ? x.Unq.Enum.Under : x.Unq;
                CType[] sg = [CType.SChar, CType.Short, CType.Int, CType.Long, CType.LLong, CType.Int128], us = [CType.UChar, CType.UShort, CType.UInt, CType.ULong, CType.ULLong, CType.UInt128];
                int i = Array.FindIndex(sg, z => z.Size == y.Size);
                if (ReferenceEquals(y, CType.LLong) || ReferenceEquals(y, CType.ULLong)) i = 4;
                return (which == 12 ? sg : us)[i].With(CvOf(x));
            }
            case 14: return x.Kind == TypeKind.Ptr ? x.Base! : x;
            case 15: return x.Unq.With(CvOf(x) & ~Quals.Const);
            case 16: return x.Unq.With(CvOf(x) & ~Quals.Volatile);
            case 17: return x.Kind == TypeKind.Array ? x.Base! : x;
            default: return BareName(x);
        }
    }

    // ---- traits ----

    private Expr Trait(string name, int pos)
    {
        Advance();
        Expect(Tok.LParen);
        bool g = _noGt;
        _noGt = false;
        List<TArg> a = ListOf(Tok.RParen, () => name is "__is_nothrow_convertible" or "__array_extent" && !IsTypeIdHere(_i) ? TArg.Value(CType.Int, XConstInt()) : TArg.Of(TypeId()));
        _noGt = g;
        CType[] t = [.. a.Where(x => x.Ty != null).Select(x => x.Ty!)];
        if (t.Length == 0) throw Err(pos, $"'{name}' needs a type");
        if (name == "__array_rank") { int n = 0; for (CType x = t[0]; x.Kind == TypeKind.Array; x = x.Base!) n++; return IntLit(n, pos, CType.ULong); }
        if (name == "__array_extent") { long k = a.Count > 1 ? a[1].C.I : 0; CType x = t[0]; for (; k > 0 && x.Kind == TypeKind.Array; k--) x = x.Base!; return IntLit(x.Kind == TypeKind.Array && x.Count > 0 ? x.Count : 0, pos, CType.ULong); }
        return BoolLit(Trait(name[2..], t, pos), pos);
    }

    private static CType BareName(CType t) { while (t.Kind == TypeKind.Array) t = t.Base!; return t; }

    private bool Need(CType t, int pos)
    {
        CType e = BareName(t);
        if (IsClass(e)) { Complete(e, soft: true); if (!Info(e).Laid && !e.Struct!.IsUnion) throw Err(pos, $"invalid use of incomplete type '{TypeText(e)}'"); }
        return true;
    }

    private bool Trait(string n, CType[] a, int pos)
    {
        if (!_lib && _scope == _global) return TraitOf(n, a, pos);
        // A trait looks from outside every class, the library's own included.
        (bool lib, Scope at, Func? fn) = (_lib, _scope, _fn);
        (_lib, _scope, _fn) = (false, _global, null);
        try { return TraitOf(n, a, pos); }
        finally { (_lib, _scope, _fn) = (lib, at, fn); }
    }

    private bool TraitOf(string n, CType[] a, int pos)
    {
        CType t = a[0];
        CType u = a.Length > 1 ? a[1] : t;
        if (n.StartsWith("has_", StringComparison.Ordinal) && n != "has_virtual_destructor" && t.Kind == TypeKind.Array) t = BareName(t);
        bool cls = IsClass(t);
        bool Two(int k) => a.Length == k ? true : throw Err(pos, $"'__{n}' takes {k} types");
        switch (n)
        {
            case "is_same" or "is_same_as": Two(2); return SameType(t, u);
            case "is_void": return t.Kind == TypeKind.Void;
            case "is_null_pointer" or "is_nullptr": return t.Kind == TypeKind.NullPtr;
            case "is_integral": return t.IsInteger && t.Enum == null;
            case "is_floating_point": return t.IsFloat;
            case "is_arithmetic": return (t.IsInteger || t.IsFloat) && t.Enum == null;
            case "is_fundamental": return ((t.IsInteger || t.IsFloat) && t.Enum == null) || t.Kind is TypeKind.Void or TypeKind.NullPtr;
            case "is_compound": return !(((t.IsInteger || t.IsFloat) && t.Enum == null) || t.Kind is TypeKind.Void or TypeKind.NullPtr);
            case "is_scalar": return t.IsScalar;
            case "is_enum": return t.Enum != null;
            case "is_scoped_enum": return t.Enum is { Scoped: true };
            case "is_class": return cls && !t.Struct!.IsUnion;
            case "is_union": return cls && t.Struct!.IsUnion;
            case "is_pointer": return t.IsPtr;
            case "is_reference": return IsRef(t);
            case "is_lvalue_reference": return t.Kind == TypeKind.Ref;
            case "is_rvalue_reference": return t.Kind == TypeKind.RRef;
            case "is_array": return t.Kind == TypeKind.Array;
            case "is_bounded_array": return t.Kind == TypeKind.Array && t.Count >= 0;
            case "is_unbounded_array": return t.Kind == TypeKind.Array && t.Count < 0;
            case "is_function": return t.Kind == TypeKind.Func;
            case "is_object": return !IsRef(t) && t.Kind is not (TypeKind.Void or TypeKind.Func);
            case "is_member_pointer": return t.Kind == TypeKind.MemPtr;
            case "is_member_object_pointer": return t.Kind == TypeKind.MemPtr && t.Base!.Kind != TypeKind.Func;
            case "is_member_function_pointer": return t.Kind == TypeKind.MemPtr && t.Base!.Kind == TypeKind.Func;
            case "is_const": return (CvOf(t) & Quals.Const) != 0;
            case "is_volatile": return (CvOf(t) & Quals.Volatile) != 0;
            case "is_signed": return t.Enum == null && (t.IsFloat || (t.IsInteger && !t.IsUnsigned));
            case "is_unsigned": return t.Enum == null && t.IsInteger && t.IsUnsigned;
            case "is_base_of": Two(2); return cls && IsClass(u) && (t.Struct == u.Struct ? !t.Struct!.IsUnion : t.Struct!.IsUnion || u.Struct!.IsUnion ? false : Need(u, pos) && DerivedFrom(u, t));
            case "is_virtual_base_of": Two(2); return cls && IsClass(u) && Need(u, pos) && Info(u).VBases.Exists(b => b.Ty.Struct == t.Struct);
            case "is_convertible" or "is_convertible_to": Two(2); return Convertible(t, u);
            case "is_nothrow_convertible": Two(2); return Convertible(t, u) && (u.Kind == TypeKind.Void || NoThrowing(() => Coerce(ProbeRef(t), u, pos), u));
            case "is_empty": return cls && !t.Struct!.IsUnion && Need(t, pos) && Info(t).Empty;
            case "is_polymorphic": return cls && Need(t, pos) && Info(t).Polymorphic;
            case "is_abstract": return cls && Need(t, pos) && Info(t).Abstract;
            case "is_final": return cls && Need(t, pos) && Info(t).Final;
            case "is_aggregate": return t.Kind is TypeKind.Array or TypeKind.Vector || t.Kind is TypeKind.Complex || (cls && Need(t, pos) && Info(t) is { Aggregate: true, UserCtor: false });
            case "has_virtual_destructor": return cls && Need(t, pos) && Info(t).Dtor?.X!.Virtual == true;
            case "is_standard_layout": { CType e = BareName(t); return e.IsScalar || (IsClass(e) && Need(e, pos) && Info(e).StdLayout); }
            case "is_trivially_copyable": return TriviallyCopyable(BareName(t), pos);
            case "is_trivial" or "is_pod":
            {
                CType e = BareName(t);
                if (!IsClass(e)) return e.IsScalar;
                return TriviallyCopyable(e, pos) && Trivially(e, Synth.DefaultCtor) && (n == "is_trivial" || Info(e).StdLayout);
            }
            case "is_literal_type": return true;
            // Whether the program, not the library, specializes the template for this; the class stays incomplete.
            case "is_ftl_user_special": { if (!cls || Info(t) is not { Tmpl: { } of } x) return false; return x is { Explicit: true, User: true } || (of.Primary ?? of).Partials.Exists(p => p.User && MatchPartial(p, x.Args) != null); }
            case "is_implicit_lifetime": { if (t.Kind == TypeKind.Array) return true; if (!cls) return t.IsScalar; Need(t, pos); ClassInfo x = Info(t); return (x is { Aggregate: true, UserCtor: false } && !(x.Dtor?.X!.UserProvided ?? false)) || (x.TrivialDtor && (Trivially(t, Synth.DefaultCtor) || Trivially(t, Synth.CopyCtor) || Trivially(t, Synth.MoveCtor))); }
            case "is_trivially_relocatable": return !cls ? t.IsScalar || (t.Kind == TypeKind.Array && Trait(n, [BareName(t)], pos)) : TriviallyCopyable(t, pos) || MemberOf(t, N("__ftl_relocatable")) != null;
            case "has_unique_object_representations": return Unique(t);
            case "is_layout_compatible": Two(2); return LayoutCompatible(t.Unq, u.Unq);
            case "is_constructible": return Constructible(t, a[1..], pos, out _);
            case "is_nothrow_constructible": return Constructible(t, a[1..], pos, out Expr? e1) && Quiet(t, e1);
            case "is_trivially_constructible": return Constructible(t, a[1..], pos, out Expr? e2) && Plain(t, e2, a.Length == 1);
            case "is_default_constructible": return Constructible(t, [], pos, out _);
            case "is_nothrow_default_constructible" or "has_nothrow_constructor": return Constructible(t, [], pos, out Expr? e3) && Quiet(t, e3);
            case "is_trivially_default_constructible" or "has_trivial_constructor": return Constructible(t, [], pos, out Expr? e4) && Plain(t, e4, true);
            case "is_copy_constructible": return !Refless(t) || Constructible(t, [RefTo(AddQ(t, Quals.Const), false)], pos, out _) && Refless(t);
            case "has_nothrow_copy" when cls: Need(t, pos); return TriviallyCopyable(t, pos) || AllQuiet(t, Info(t).Ctors);
            case "has_nothrow_assign" when cls: Need(t, pos); return (t.Q & Quals.Const) == 0 && AllQuiet(t, MemberOf(t, N("operator="))?.Fns);
            case "has_nothrow_copy" or "has_trivial_copy" when IsRef(t): return true;
            case "has_nothrow_assign" or "has_trivial_assign" when IsRef(t) || (t.Q & Quals.Const) != 0: return false;
            case "is_nothrow_copy_constructible" or "has_nothrow_copy": return Refless(t) && Constructible(t, [RefTo(AddQ(t, Quals.Const), false)], pos, out Expr? e5) && Quiet(t, e5);
            case "is_trivially_copy_constructible" or "has_trivial_copy": return Refless(t) && Constructible(t, [RefTo(AddQ(t, Quals.Const), false)], pos, out Expr? e6) && Plain(t, e6, false);
            case "is_move_constructible": return Refless(t) && Constructible(t, [RefTo(t, true)], pos, out _);
            case "is_nothrow_move_constructible": return Refless(t) && Constructible(t, [RefTo(t, true)], pos, out Expr? e7) && Quiet(t, e7);
            case "is_trivially_move_constructible": return Refless(t) && Constructible(t, [RefTo(t, true)], pos, out Expr? e8) && Plain(t, e8, false);
            case "is_assignable": Two(2); return Assignable(t, u, out _);
            case "is_nothrow_assignable": Two(2); return Assignable(t, u, out Expr? f1) && !MightThrow(f1);
            case "is_trivially_assignable": Two(2); return Assignable(t, u, out Expr? f2) && !HasCall(f2);
            case "is_copy_assignable": return Refless(t) && Assignable(RefTo(t, false), RefTo(AddQ(t, Quals.Const), false), out _);
            case "is_nothrow_copy_assignable" or "has_nothrow_assign": return Refless(t) && Assignable(RefTo(t, false), RefTo(AddQ(t, Quals.Const), false), out Expr? f3) && !MightThrow(f3);
            case "is_trivially_copy_assignable" or "has_trivial_assign": return Refless(t) && Assignable(RefTo(t, false), RefTo(AddQ(t, Quals.Const), false), out Expr? f4) && !HasCall(f4);
            case "is_move_assignable": return Refless(t) && Assignable(RefTo(t, false), RefTo(t, true), out _);
            case "is_nothrow_move_assignable": return Refless(t) && Assignable(RefTo(t, false), RefTo(t, true), out Expr? f5) && !MightThrow(f5);
            case "is_trivially_move_assignable": return Refless(t) && Assignable(RefTo(t, false), RefTo(t, true), out Expr? f6) && !HasCall(f6);
            case "is_destructible": return Destructible(t, out _);
            case "is_nothrow_destructible": return Destructible(t, out Expr? d1) && (d1 == null || !MightThrow(d1));
            case "is_trivially_destructible" or "has_trivial_destructor": return Destructible(t, out Expr? d2) && d2 == null;
            case "reference_constructs_from_temporary" or "reference_converts_from_temporary" or "reference_binds_to_temporary":
                Two(2);
                return IsRef(t) && Implicit(ProbeRef(u), t) is { } c && (c.User != null ? !IsRef(c.User.Ty.Base!) : !Related(t.Base!, NoRef(u), out _));
        }
        throw Err(pos, $"'__{n}' was not declared in this scope");
    }

    /// <summary>What __has_nothrow_copy and _assign ask: whether every function that copies is noexcept.</summary>
    private bool AllQuiet(CType t, List<Func>? l)
    {
        bool any = false;
        foreach (Func f in l ?? [])
        {
            if (f.X!.Deleted || f.Ty.Params.Length == 0 || !(f.Ty.Params.Length == 1 || HasDefaultAt(f, 1)) || f.Ty.Params[0].Kind != TypeKind.Ref && !(IsClass(f.Ty.Params[0]) && !f.X.Ctor) || !SameUnq(NoRef(f.Ty.Params[0]), t)) continue;
            if (!IsNoThrow(f)) return false;
            any = true;
        }
        return any;
    }

    private static bool Refless(CType t) => !(t.Kind == TypeKind.Void || (t.Kind == TypeKind.Func && ((t.X?.FnQ ?? 0) != 0 || (t.X?.FnRef ?? 0) != 0)));

    /// <summary>declval&lt;T&gt;().</summary>
    private static Expr ProbeRef(CType t) => t.Kind == TypeKind.Ref ? Probe(t.Base!, true) : t.Kind == TypeKind.RRef ? Probe(t.Base!, t.Base!.Kind == TypeKind.Func) : Probe(t, t.Kind == TypeKind.Func);

    private bool NoThrowing(Func<Expr> read, CType? made = null)
    {
        bool ok = false;
        return Attempt(() => { Expr e = read(); ok = !MightThrow(e) && (made == null || !IsClass(made) || Destroy(Probe(made.Unq, true), 0) is not { } d || !MightThrow(d)); }) && ok;
    }

    private bool Convertible(CType f, CType t)
    {
        if (t.Kind == TypeKind.Void) return f.Kind == TypeKind.Void;
        if (f.Kind == TypeKind.Void || t.Kind is TypeKind.Array or TypeKind.Func || !Refless(f)) return false;
        if (IsClass(NoRef(t))) Complete(NoRef(t), soft: true);
        if (IsClass(NoRef(f))) Complete(NoRef(f), soft: true);
        if (IsClass(t) && Info(t).Abstract) return false;
        return Attempt(() => { Coerce(ProbeRef(f), t, 0); if (IsClass(t)) Destroy(Probe(t.Unq, true), 0); });
    }

    private bool Constructible(CType t, CType[] a, int pos, out Expr? made)
    {
        Expr? e = null;
        made = null;
        if (t.Kind is TypeKind.Void or TypeKind.Func || Array.Exists(a, x => x.Kind == TypeKind.Void) || (t.Kind == TypeKind.Array && t.Count < 0)) return false;
        Need(NoRef(t), pos);
        if (IsClass(BareName(t)) && Info(BareName(t)).Abstract) return false;
        List<Expr> args = [.. a.Select(ProbeRef)];
        bool ok = Attempt(() =>
        {
            if (IsRef(t)) { if (args.Count != 1) throw Err(pos, "a reference takes one initializer"); e = Coerce(args[0], t, pos, true); return; }
            if (t.Kind == TypeKind.Array)
            {
                if (args.Count > 0) { e = ArrayTemp(t, new Expr(ExprKind.List, ListTy, pos) { Args = [.. args], X = new ExprInfo { Paren = true } }, pos); return; }
                CType el = BareName(t);
                e = IsClass(el) ? ConstructObj(el.Unq, [], pos, true) : IntLit(0, pos);
                if (IsClass(el)) Destroy(Probe(el.Unq, true), pos);
                return;
            }
            if (IsClass(t)) { e = ConstructObj(t.Unq, args, pos, true); Destroy(Probe(t.Unq, true), pos); return; }
            if (args.Count > 1) throw Err(pos, "too many initializers");
            e = args.Count == 0 ? IntLit(0, pos) : Coerce(args[0], t.Unq, pos, true);
        });
        made = e;
        return ok;
    }

    private bool Quiet(CType t, Expr? e)
    {
        CType el = BareName(t);
        return (e == null || !MightThrow(e.Kind == ExprKind.Obj ? e.A : e)) && (!IsClass(el) || Destroy(Probe(el.Unq, true), 0) is not { } d || !MightThrow(d));
    }

    private bool Plain(CType t, Expr? e, bool none)
    {
        CType el = BareName(t);
        if (IsClass(el) && !Info(el).TrivialDtor) return false;
        if (none && IsClass(el)) return Info(el).TrivialDefault && !Info(el).UserCtor || Trivially(el, Synth.DefaultCtor);
        return e == null || !HasCall(e);
    }

    private static bool HasCall(Expr? e) { bool r = false; Walk(e, x => r |= x.Kind == ExprKind.Call); return r; }

    private bool Assignable(CType t, CType u, out Expr? made)
    {
        Expr? e = null;
        made = null;
        if (t.Kind == TypeKind.Void || u.Kind == TypeKind.Void || !Refless(t) || !Refless(u)) return false;
        if (IsClass(NoRef(t))) Complete(NoRef(t), soft: true);
        if (IsClass(NoRef(u))) Complete(NoRef(u), soft: true);
        bool ok = Attempt(() =>
        {
            Expr l = ProbeRef(t);
            if (!IsClass(l.Ty) && !IsLv(l)) throw Err(0, "assignment to an rvalue");
            e = XAssign(l, ProbeRef(u), 0);
        });
        made = e;
        return ok;
    }

    private bool Destructible(CType t, out Expr? made)
    {
        Expr? e = null;
        made = null;
        if (t.Kind is TypeKind.Void or TypeKind.Func || (t.Kind == TypeKind.Array && t.Count < 0)) return false;
        if (!IsClass(BareName(t))) return true;
        Need(t, 0);
        bool ok = Attempt(() => e = Destroy(Probe(BareName(t).Unq, true), 0));
        made = e;
        return ok;
    }

    private bool TriviallyCopyable(CType t, int pos)
    {
        if (!IsClass(t)) return t.IsScalar || t.Kind is TypeKind.Complex;
        Need(t, pos);
        ClassInfo x = Info(t);
        if (!x.TrivialDtor || x.Dtor is { X.Deleted: true }) return false;
        bool any = false;
        foreach (Synth k in new[] { Synth.CopyCtor, Synth.MoveCtor, Synth.CopyAssign, Synth.MoveAssign })
        {
            Can s = Ability(t, k);
            if (!s.Ok) continue;
            if (!s.Trivial) return false;
            any = true;
        }
        return any;
    }

    private bool Unique(CType t)
    {
        t = t.Unq;
        if (t.Kind == TypeKind.Array) return Unique(t.Base!);
        if (t.IsInteger || t.IsPtr || t.Kind == TypeKind.MemPtr) return true;
        if (!IsClass(t)) return false;
        Need(t, 0);
        ClassInfo x = Info(t);
        if (!TriviallyCopyable(t, 0) || x.Empty) return false;
        long bits = 0;
        foreach (BaseInfo b in x.Bases) { if (Info(b.Ty).Empty) continue; if (!Unique(b.Ty)) return false; bits += b.Ty.Size * 8; }
        foreach (Field f in t.Struct!.Fields)
        {
            if (f.X is { IsBase: true }) continue;
            if (IsRef(f.Ty) || !Unique(f.Ty)) return false;
            if (t.Struct.IsUnion) { if (f.Ty.Size != t.Size) return false; continue; }
            bits += f.BitWidth > 0 ? f.BitWidth : f.Ty.Size * 8;
        }
        return t.Struct.IsUnion || bits == t.Size * 8;
    }

    private bool LayoutCompatible(CType a, CType b)
    {
        if (SameType(a, b)) return true;
        if (a.Enum != null && b.Enum != null) return a.Size == b.Size && a.IsUnsigned == b.IsUnsigned && a.Kind == b.Kind;
        if (!IsClass(a) || !IsClass(b) || a.Struct!.IsUnion != b.Struct!.IsUnion) return false;
        Need(a, 0);
        Need(b, 0);
        if (!Info(a).StdLayout || !Info(b).StdLayout || a.Struct.Fields.Count != b.Struct.Fields.Count) return false;
        for (int k = 0; k < a.Struct.Fields.Count; k++)
        {
            Field f = a.Struct.Fields[k], g = b.Struct.Fields[k];
            if (f.Offset != g.Offset || f.BitWidth != g.BitWidth || !LayoutCompatible(f.Ty.Unq, g.Ty.Unq)) return false;
        }
        return true;
    }
}
