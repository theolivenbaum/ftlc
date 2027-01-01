using Ftlc.Support;

namespace Ftlc.Front;

// Names as they are written: A::B<args>::c, operator+, ~T, and what they mean.
public sealed partial class Parser
{
    private sealed class NameRef
    {
        public int Name, Pos, End;
        public Sym? S;                      // what it names; null: nothing found
        public Scope? In;                   // the scope a qualified name was looked up in
        public CType? Ty;                   // it names this type
        public TArg[]? Args;                // of a function template or a specialization being declared
        public Template? T;                 // it names this template (without arguments)
        public Template? CtadOf;            // a class template's name where a type is wanted
        public Template? InT;               // in a pattern: the class template before the last '::'
        public TArg[]? InArgs;
        public Expr? Val;                   // a variable template's or concept's value
        public CType? ConvTy;               // operator T
        public bool Qualified, IsConcept, Dep, Dtor, Operator;
        public bool IsType => Ty != null || CtadOf != null || IsConcept && Val == null && !Dep;
    }

    private NameRef PeekName(bool typename = false)
    {
        if (Peeked(typename)) { if (!_peeked.Same) _dummies++; return _peeked.R!; }
        int save = _i, dummies = _dummies;
        bool peeking = _peeking;
        _peeking = true;
        try
        {
            NameRef r = ReadName(true, typename);
            // A variable or function hides the class of the same name.
            bool hides = !typename && r.S is { Tag: not null, Kind: not (SK.Type or SK.Tag or SK.Template) };
            if (hides) r.Ty = null;
            _peeked = (_t, save, typename, _pat, _noGt, _scope, Sym.Changes, !hides && _dummies == dummies, r);
            return r;
        }
        finally { _i = save; _peeking = peeking; }
    }

    /// <summary>The name that was looked at last. Without it, each level of nested template arguments would be read several times: to tell
    /// what it is, and then for good.</summary>
    private (Token[]? T, int I, bool Typename, bool Pat, bool NoGt, Scope? In, int Changes, bool Same, NameRef? R) _peeked;
    private int _dummies;

    private bool Peeked(bool typename) => _peeked.I == _i && _peeked.T == _t && _peeked.Typename == typename && _peeked.Pat == _pat && _peeked.NoGt == _noGt && _peeked.In == _scope && _peeked.Changes == Sym.Changes;

    /// <summary>ReadName(true), right after a look at the name.</summary>
    private NameRef ReadTypeName(bool typename = false)
    {
        if (!Peeked(typename) || !(_peeked.Same || _peeking)) return ReadName(true, typename);
        if (!_peeked.Same) _dummies++;
        NameRef r = _peeked.R!;
        _peeked = default;
        _i = r.End;
        return r;
    }

    // Looking ahead: a pack that is not expanded is no error yet.
    private bool _peeking;
    private Var? _peekVar;

    private NameRef? TypeName2() { NameRef r = PeekName(); return r.IsType ? r : null; }

    private Sym Element(Sym s)
    {
        if (s.Kind != SK.Pack) return s;
        if (s.Cur < 0) { if (_pat) return s; if (_peeking) { _dummies++; return new Sym { Kind = s.Types || s.Elems is [{ Ty: not null }, ..] ? SK.Type : SK.Var, Ty = CType.Void, V = _peekVar ??= new Var { Name = "pack", Ty = CType.Int }, Name = s.Name, Owner = s.Owner, User = true }; } throw Err($"parameter pack '{_names.Name(s.Name)}' is not expanded with '...'"); }
        if (s.SElems != null) return s.SElems[s.Cur];
        if (s.VElems != null) return new Sym { Kind = SK.Var, V = s.VElems[s.Cur], Name = s.Name, Owner = s.Owner, User = true };
        return ArgSym(s.Elems![s.Cur], s);
    }

    private static Sym ArgSym(TArg a, Sym? like = null)
    {
        var y = new Sym { User = true };
        if (like != null) (y.Name, y.Owner) = (like.Name, like.Owner);
        if (a.Pack != null) { y.Kind = SK.Pack; y.Elems = a.Pack; }
        else if (a.Ty != null) { y.Kind = SK.Type; y.Ty = a.Ty; }
        else if (a.T != null) { y.Kind = SK.Template; y.T = a.T; }
        else if (a.Pat != null) { y.Kind = SK.Value; y.Ty = a.Pat; }
        else { y.Kind = SK.Value; y.Ty = a.VTy; y.Val = ArgValue(a, 0); }
        return y;
    }

    /// <summary>The value of a template argument as an expression.</summary>
    private static Expr ArgValue(TArg a, int pos)
    {
        CType t = a.VTy!;
        Expr e;
        if (a.C.Fn != null)
        {
            e = new Expr(ExprKind.FuncRef, a.C.Fn.Ty.Ptr, pos) { Fn = a.C.Fn };
            if (IsRef(t)) return new Expr(ExprKind.Deref, a.C.Fn.Ty, pos) { A = e, Fn = a.C.Fn };
            if (t.Kind == TypeKind.MemPtr) { e = new Expr(ExprKind.Cast, t, pos) { A = e }; }
            return e;
        }
        if (a.C.Base is { } v)
        {
            e = new Expr(ExprKind.Var, v.Ty, pos) { V = v };
            if (t.Kind == TypeKind.Struct) return e;    // an object of class type
            if (a.C.I != 0 && !IsRef(t)) return new Expr(ExprKind.Add, t.Unq, pos) { A = new Expr(ExprKind.Cast, t.Unq, pos) { A = new Expr(ExprKind.AddrOf, v.Ty.Ptr, pos) { A = e } }, B = IntLit(a.C.I, pos, CType.Long) };
            if (IsRef(t)) return e;
            return new Expr(ExprKind.Cast, t.Unq, pos) { A = new Expr(ExprKind.AddrOf, v.Ty.Ptr, pos) { A = e } };
        }
        CType u = t.Unq;
        if (u.Kind == TypeKind.LDouble || u.Is128) return Literal(a.C, u, pos);
        if (u.IsFloat) return FloatLit(a.C.F, u, pos);
        return IntLit(a.C.I, pos, u);
    }

    /// <summary>Reads a name with its qualifiers and template arguments. <paramref name="types"/>: where a type is expected, so that a
    /// class template alone means one whose arguments are deduced.</summary>
    private NameRef ReadName(bool types, bool typename = false, bool declarator = false, int upTo = -1, bool usingDecl = false)
    {
        var r = new NameRef { Pos = P };
        Scope? at = null;           // the scope named so far
        CType? cls = null;          // when it is a class
        if (K == Tok.ColonColon) { Advance(); at = _global; r.Qualified = true; if (XKw is Kw.New or Kw.Delete) throw Err("unexpected '::'"); }
        while (true)
        {
            int start = _i;
            bool tmplKw = AcceptX(Kw.Template);
            r.Args = null; r.T = null; r.Ty = null; r.Val = null; r.S = null; r.IsConcept = false; r.CtadOf = null;
            if (XKw == Kw.Decltype)
            {
                Advance();
                Expect(Tok.LParen);
                if (_pat && Dependent(_i, CloseOf(Tok.RParen))) r.Ty = OpaqueTo(Tok.RParen);
                else
                {
                    r.Ty = DecltypeRead();
                    Expect(Tok.RParen);
                }
            }
            else if (K == Tok.Tilde)
            {
                Advance();
                r.Dtor = true;
                r.Name = K == Tok.Ident ? _t[_i].Sym : 0;
                if (XKw == Kw.Decltype || cls == null || !IsClass(cls)) { NameRef q = ReadTypeName(); r.ConvTy = q.Ty; }
                else { Advance(); if (K == Tok.Lt) { _i = SkipAngles(_i) - 1; Advance(); } }
                r.In = at;
                r.Name = N("~");
                r.End = _i;
                return r;
            }
            else if (XKw == Kw.Operator)
            {
                r.Operator = true;
                Advance();
                r.Name = OperatorId(r, at);
                r.In = at;
                if (r.ConvTy == null)
                {
                    r.S = at != null ? InScope(at, r.Name) : declarator ? null : Find(r.Name);
                    // Of a lambda, not its own but the function's around it.
                    if (at == null && r.S is { Owner: { Kind: ScopeKind.Class } lo } && Info(lo.Cls!).Lambda) { Scope here = _scope; _scope = lo.Parent!; r.S = Find(r.Name); _scope = here; }
                    if (K == Tok.Lt && (r.S ?? (declarator && at == null ? Find(r.Name) : null))?.Tmpls != null) r.Args = ReadArgs();
                }
                r.End = _i;
                return r;
            }
            else
            {
                if (!IsName)
                {
                    if (K == Tok.Ident && at != null) throw Err($"expected a name before {Shown()}");
                    if (at == null && !r.Qualified && start == _i) throw Err($"expected a name before {Shown()}");
                    throw Err($"expected a name after '::' before {Shown()}");
                }
                int name = _t[_i].Sym, pos = P;
                r.Name = name;
                Advance();
                bool scopeNext = K == Tok.ColonColon || (K == Tok.Lt && false);
                if (cls != null && !IsClass(cls) && cls.Enum == null)
                {
                    // Inside a dependent type everything is opaque.
                    if (!_pat && !IsDependent(cls)) throw Err(pos, $"'{TypeText(cls)}' is not a class, namespace, or enumeration");
                    Opaque(r, start, types || typename);
                    r.End = _i;
                    return r;
                }
                Sym? s = at == null && !r.Qualified ? Find(name, scopeNext && Find(name) is not { Kind: SK.Template or SK.Pack }) : InScope(at!, name);
                if (s == null && cls != null && IsClass(cls) && Info(cls).Name == name) s = new Sym { Kind = SK.Type, Ty = Info(cls).Ty, T = Info(cls).Tmpl, Name = name, Owner = Info(cls).Scope, User = true };
                // using B::B; whatever class B stands for: its constructors.
                if (s == null && usingDecl && cls != null && IsClass(cls) && start >= 2 && _t[start - 1].Kind == Tok.ColonColon && _t[start - 2].Kind == Tok.Ident && _t[start - 2].Sym == name)
                {
                    r.Name = Info(cls).Name;
                    s = new Sym { Kind = SK.Type, Ty = Info(cls).Ty, T = Info(cls).Tmpl, Name = r.Name, Owner = Info(cls).Scope, User = true };
                }
                if (s != null && s.Kind == SK.Pack) s = Element(s);
                r.S = s;
                r.In = at;
                r.End = _i;
                if (s == null) { if (at != null && _pat && cls != null && !Info(cls).Laid) { Opaque(r, start, types); } if (K == Tok.ColonColon && !declarator) throw Err(pos, $"'{_names.Name(name)}' has not been declared"); return r; }
                if (cls != null && s.Access != 0 && !declarator) CheckAccess(s.Owner.Kind == ScopeKind.Class ? s.Owner.Cls! : cls, s.Access, pos, _names.Name(name), cls);
                if (s.Kind is SK.Type or SK.Tag || (types && s.Tag != null && s.Kind != SK.Template))
                {
                    CType t = s.Kind is SK.Type or SK.Tag ? s.Ty! : s.Tag!;
                    if (K == Tok.Lt && s.T != null && !(declarator && false)) { TArg[] a = ReadArgs(); r.Ty = InstClass(s.T, a, pos); r.Args = a; r.T = s.T; }
                    else if (_pat && s.T != null && types && s.Owner.Kind != ScopeKind.Class && false) r.CtadOf = s.T;
                    else r.Ty = t;
                    if (s.T != null && r.Args == null) r.T = s.T;
                }
                else if (s.Kind == SK.Template)
                {
                    Template t = s.T!;
                    r.T = t;
                    if (t.Kind == TK.Concept)
                    {
                        r.IsConcept = true;
                        int save = _i;
                        if (types && K != Tok.Lt) { r.End = _i; return r; }
                        TArg[] a = K == Tok.Lt ? ReadArgs() : [];
                        r.Args = a;
                        r.End = _i;
                        if (types && (XKw is Kw.Auto or Kw.Decltype)) return r;
                        if (types && _pat) { r.Dep = true; return r; }
                        if (_pat && Array.Exists(a, IsDependent)) { r.Dep = true; return r; }
                        r.Val = IntLit(Satisfied(t, a, pos) ? 1 : 0, pos, CType.Bool);
                        return r;
                    }
                    if (K == Tok.Lt)
                    {
                        TArg[] a = ReadArgs();
                        // template <class, class = void> class P: the default is the parameter's, whatever the template has.
                        if (s.Head is { } head && a.Length < head.Length && a.Length < t.Params.Length && head[a.Length].Default.Has) a = FixArgs(new Template { Kind = TK.Param, Name = t.Name, Scope = s.Owner, Params = head }, a, pos, _pat);
                        r.Args = a;
                        if (t.Kind == TK.Class) { if (declarator && K == Tok.ColonColon && _pat) { r.InT = t; r.InArgs = a; } r.Ty = InstClass(t, a, pos); }
                        else if (t.Kind == TK.Alias) r.Ty = InstAlias(t, a, pos);
                        else if (t.Kind == TK.Param) r.Ty = InstOf(t, a);
                        else if (t.Kind == TK.Var && !declarator)
                        {
                            if (_pat && Array.Exists(a, IsDependent)) { r.Dep = true; r.End = _i; return r; }
                            Var v = InstVar(t, a, pos);
                            r.Val = NameVar(v, pos);
                        }
                    }
                    else if (K == Tok.ColonColon && t.Kind == TK.Class) throw Err(pos, $"'{_names.Name(name)}' is used without its template arguments");
                    else if (types && t.Kind is TK.Class or TK.Alias) r.CtadOf = t;
                }
                else if (s.Kind == SK.Func && K == Tok.Lt && (s.Tmpls != null || tmplKw || !_lib && !declarator && at == null && OpensAngle(_i)) && !(declarator && s.Tmpls == null)) r.Args = ReadArgs();
                else if (s.Kind == SK.Value && s.Val == null) r.Dep = true;
            }
            r.End = _i;
            if (upTo >= 0 && _i >= upTo) return r;
            if (K != Tok.ColonColon) return Done(r);
            // '::' goes on, unless '*' follows (a pointer to member).
            if (Peek() == Tok.Star) return Done(r);
            CType? nt = r.Ty;
            if (nt == null)
            {
                if (r.S is { Kind: SK.Namespace } n) { at = n.Ns; cls = null; }
                else return Done(r);
            }
            else
            {
                if (nt.Enum is { Members: { } em }) { at = em; cls = null; }
                else if (IsClass(nt) || nt.Kind == TypeKind.Struct)
                {
                    at = Info(nt).Scope;
                    cls = nt;
                    if (r.InT == null && Info(nt).Completing is false) Complete(nt, soft: declarator || usingDecl);
                    at = Info(nt).Scope;
                }
                else if (IsDependent(nt)) { if (r.InT == null && nt.Kind == TypeKind.TInst) { r.InT = nt.X!.Tmpl; r.InArgs = nt.X.Args; } cls = nt; at = null; }
                else throw Err(r.Pos, $"'{TypeText(nt)}' is not a class, namespace, or enumeration");
            }
            r.Qualified = true;
            Advance();
            if (cls != null && !IsClass(cls)) { Opaque(r, start, types || typename); r.End = _i; return r; }
        }
        NameRef Done(NameRef x) { x.End = _i; return x; }
    }


    /// <summary>In a pattern: past what follows a dependent type's '::'.</summary>
    private void Opaque(NameRef r, int start, bool type)
    {
        int from = start;
        // Back to the start of the name, for its spelling.
        while (true)
        {
            if (K == Tok.Tilde || XKw == Kw.Operator || XKw == Kw.Template || K == Tok.Ident && !IsAfterName()) { r.Name = K == Tok.Ident ? _t[_i].Sym : 0; if (XKw == Kw.Operator) { r.Name = OperatorId(r, null, true); break; } bool t = K == Tok.Tilde || XKw == Kw.Template; Advance(); if (t) continue; }
            if (K == Tok.Lt && (type || OpensAngle(_i))) { _i = SkipAngles(_i) - 1; Advance(); }
            if (K == Tok.ColonColon && Peek() != Tok.Star) { Advance(); continue; }
            break;
        }
        r.Dep = true;
        r.S = null;
        r.Val = null;
        r.Ty = type ? new CType(TypeKind.Dep, 1, 1) { X = new CxxType { Key = Key(from, _i) } } : null;
    }

    private bool IsAfterName() => _t[_i - 1].Kind == Tok.Ident && _t[_i - 1].Sym >= (int)Kw.CxxCount;

    /// <summary>What follows 'operator': the interned name; for a conversion its type.</summary>
    /// <summary>A class's scope with the parameters of the template being declared: template &lt;class T&gt; A::operator T().</summary>
    private Scope Inside(Scope cls)
    {
        if (_scope.Kind != ScopeKind.Template) return cls;
        var s = new Scope(ScopeKind.Template, cls);
        for (Scope? t = _scope; t is { Kind: ScopeKind.Template }; t = t.Parent)
            foreach (var (n, y) in t.Map?.AsEnumerable() ?? []) if (s.Find(n) == null) (s.Map ??= new())[n] = y;
        return s;
    }

    private int OperatorId(NameRef r, Scope? at, bool skip = false)
    {
        string s;
        Token t = _t[_i];
        if (t.Kind == Tok.LParen) { Advance(); Expect(Tok.RParen); s = "()"; }
        else if (t.Kind == Tok.LBracket) { Advance(); Expect(Tok.RBracket); s = "[]"; }
        else if (t.Kind == Tok.Str)
        {
            string lit = _names.Name(t.Sym);
            Advance();
            s = "\"\"";
            if (lit.Length > 2) s += lit[(lit.LastIndexOf('"') + 1)..];
            if (K == Tok.Ident && s.Length == 2) { s += _names.Name(_t[_i].Sym); Advance(); }
        }
        else if (t.Kind == Tok.Gt)
        {
            Advance();
            s = ">";
            if (K is Tok.Gt or Tok.Ge && (_t[_i].Flags & TokFlags.Glued) != 0) { s += K == Tok.Gt ? ">" : ">="; Advance(); }
        }
        else if (XKw is Kw.New or Kw.Delete)
        {
            s = " " + _names.Name(t.Sym);
            Advance();
            if (K == Tok.LBracket) { Advance(); Expect(Tok.RBracket); s += "[]"; }
        }
        else if (IsX(Kw.CoAwait)) { Advance(); s = "co_await"; }
        else if (t.Kind is Tok.Ident or Tok.ColonColon)
        {
            if (skip) { _i = CloseOf(Tok.LParen); r.ConvTy = CType.Void; return N("operator conversion"); }
            Scope old = _scope;
            if (at is { Kind: ScopeKind.Class }) _scope = Inside(at);
            XSpec q = XSpecifiers(typeOnly: true);
            CType c = q.Ty;
            while (true)
            {
                var none = new Attrs();
                if (K == Tok.Star) { Advance(); c = AddQ(c.Ptr, CvSeq(ref none)); }
                else if (K is Tok.Amp or Tok.AndAnd) { c = RefTo(c, K == Tok.AndAnd); Advance(); }
                else break;
            }
            _scope = old;
            r.ConvTy = c;
            return N("operator conversion");
        }
        else if (t.Kind == Tok.Arrow && Peek() == Tok.Star) { Advance(); Advance(); s = "->*"; }
        else { s = System.Text.Encoding.UTF8.GetString(Lexer.Spelling(t.Kind)); Advance(); }
        return N("operator" + s);
    }

    /// <summary>The variable a name means, as an lvalue: references are looked through.</summary>
    private Expr NameVar(Var v, int pos)
    {
        VarInfo? x = v.X;
        if (x?.Owner is { } own && own != _fn && !v.Global && !(x.Alias is { Kind: ExprKind.Var, V.Global: true })) return Captured(v, pos);
        if (x?.Alias is { } a) return CopyLvalue(a, pos);
        if (v.Global && x != null && !_pat) NeedInit(v);
        if (v is { Tls: true, Defined: false, Runtime: false } && !_lib && x is { TlsInit: null } && _unevaluated == 0) TlsInitFn(v, pos);
        if (IsRef(v.Ty))
        {
            if (x?.Const is { } c && x.RefConst) return CopyLvalue(c, pos);
            var p = new Expr(ExprKind.Var, v.Ty.Base!.Ptr, pos) { V = v };
            if (v.Global) UseVar(v);
            if (x?.TlsInit is { } first) p = new Expr(ExprKind.Comma, p.Ty, pos) { A = CallInit(first, pos), B = p };
            return new Expr(ExprKind.Deref, v.Ty.Base!, pos) { A = p, X = new ExprInfo { RefTy = x?.Declared ?? v.Ty, IdExpr = true } };
        }
        return x?.TlsInit is { } ti ? OfThread(ti, VarRef(v, pos), pos) : VarRef(v, pos);
    }

    private Expr CallInit(Func f, int pos)
    {
        Refer(f);
        return new Expr(ExprKind.Call, CType.Void, pos) { A = new Expr(ExprKind.FuncRef, f.Ty.Ptr, pos) { Fn = f }, Args = [] };
    }

    /// <summary>A thread_local that this thread may use for the first time.</summary>
    private Expr OfThread(Func init, Expr v, int pos) => _unevaluated > 0 ? v : new Expr(ExprKind.Deref, v.Ty, pos) { A = new Expr(ExprKind.Comma, v.Ty.Ptr, pos) { A = CallInit(init, pos), B = AddrOf(v, pos) }, X = new ExprInfo { IdExpr = true } };

    /// <summary>An lvalue without side effects, again: trees are changed in place, so none is used twice.</summary>
    private static Expr CopyLvalue(Expr e, int pos)
    {
        var c = new Expr(e.Kind, e.Ty, pos)
        {
            V = e.V, Fn = e.Fn, Fld = e.Fld, I = e.I, Hi = e.Hi, F = e.F, L = e.L, XVal = e.XVal, Op = e.Op, Name = e.Name, X = e.X, Calc = e.Calc, Label = e.Label, Args = e.Args, Body = e.Body, Items = e.Items, Post = e.Post, Throws = e.Throws,
        };
        if (e.A != null) c.A = CopyLvalue(e.A, pos);
        if (e.B != null) c.B = CopyLvalue(e.B, pos);
        if (e.C != null) c.C = CopyLvalue(e.C, pos);
        return c;
    }
}
