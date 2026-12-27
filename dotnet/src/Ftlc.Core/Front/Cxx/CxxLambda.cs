using Ftlc.Support;

namespace Ftlc.Front;

// Lambda expressions: a class with the captures as members, and the rest of the tokens as its operator().
public sealed partial class Parser
{
    private sealed class Capture
    {
        public bool Checked;            // only contracts name it
        public Var V = null!;
        public Expr Init = null!;                           // what the field is made from: an lvalue, or as written
        public CType Ty = null!;
        public bool ByRef, Direct;
        public Field? F;
    }

    private static readonly Func Nobody = new() { Name = "", Ty = CType.Void, X = new FuncInfo() };
    private readonly Dictionary<(Token[], int), Token[]> _lambdaTokens = [];
    private readonly Dictionary<Func, int> _lambdaCount = [];

    private Expr Lambda()
    {
        int pos = P, start = _i;
        Advance();
        CType cls = NewClass(0, _scope, false);
        ClassInfo x = Info(cls);
        x.Captures = K != Tok.RBracket;
        cls.Struct!.Name = "<lambda>";
        x.Lambda = x.Local = true;
        x.LambdaIn = _fn;
        x.Pos = pos;
        x.Caps = [];
        if (_fn != null) x.Order = _lambdaCount[_fn] = _lambdaCount.GetValueOrDefault(_fn) + 1;
        var caps = new List<Capture>();
        Expr? self = null;
        bool selfCopy = false;
        Tok all = 0;
        while (K != Tok.RBracket)
        {
            int at = P;
            if (K is Tok.Assign or Tok.Amp && Peek() is Tok.Comma or Tok.RBracket) { all = K; Advance(); }
            else if (K == Tok.Star && KwAt(_i + 1) == Kw.This) { Advance(); Advance(); self = ThisExpr(at); selfCopy = true; }
            else if (IsX(Kw.This)) { Advance(); self = ThisExpr(at); }
            else
            {
                bool refs = Accept(Tok.Amp), pack = Accept(Tok.Ellipsis);
                int name = Ident();
                if (K is Tok.Assign or Tok.LParen or Tok.LBrace)
                {
                    if (pack) InitPack(name, refs, x, caps, at);
                    else
                    {
                        Capture c = InitCapture(refs, at);
                        c.V.Name = _names.Name(name);
                        x.Scope.Put(name, new Sym { Kind = SK.Var, V = c.V, User = true });
                        caps.Add(c);
                    }
                }
                else
                {
                    Sym s = Find(name) ?? throw Err(at, $"'{_names.Name(name)}' was not declared in this scope");
                    bool each = Accept(Tok.Ellipsis);
                    if (s.Kind == SK.Pack) { if (!each && s.Cur < 0) throw Err(at, $"parameter packs not expanded with '...': '{_names.Name(name)}'"); if (each) foreach (Var v in PackVars(s)) Plain(v, refs, at); else Plain(PackVars(s)[s.Cur], refs, at); }
                    else if (s is { Kind: SK.Var, V: { } v }) { if (!v.Global) Plain(v, refs, at); }
                    else throw Err(at, $"capture of non-variable '{_names.Name(name)}'");
                }
            }
            if (!Accept(Tok.Comma)) break;
        }
        Expect(Tok.RBracket);
        void Plain(Var v, bool byRef, int at)
        {
            if (caps.Exists(c => c.V == v)) return;
            Expr e = NameVar(v, at);
            CType t = e.Ty;
            if (e.Kind is not (ExprKind.Var or ExprKind.Deref or ExprKind.Member)) return;       // a constant
            if (t.VlaCount != null) throw Unsupported(at, "the capture of a variable length array");
            caps.Add(new Capture { V = v, Init = e, ByRef = byRef || t.Kind == TypeKind.Func, Ty = byRef || t.Kind == TypeKind.Func ? RefTo(t, false) : IsRef(v.X?.Declared ?? v.Ty) ? t : t });
        }
        // The tokens from here to the end of the body.
        int head = _i, body = LambdaBody();
        int end = Matching(body);
        if (all != 0) Implicit(all == Tok.Amp);
        if (!_lambdaTokens.TryGetValue((_t, start), out Token[]? tokens)) _lambdaTokens[(_t, start)] = tokens = AsMember(head, body, end);
        void Implicit(bool byRef)
        {
            bool wantThis = false;
            // Names that parameters of the lambda hide.
            var own = new HashSet<int>();
            int ps = _t[head].Kind == Tok.Lt ? SkipAngles(head) : head, pe = _t[ps].Kind == Tok.LParen ? Matching(ps) + 1 : ps;
            for (int i = head; i < pe; i++) if (_t[i].Kind == Tok.Ident && _t[i].Sym >= (int)Kw.CxxCount && _t[i + 1].Kind is Tok.Comma or Tok.RParen or Tok.Assign or Tok.LBracket && _t[i - 1].Kind is not (Tok.LParen or Tok.Comma or Tok.Lt)) own.Add(_t[i].Sym);
            bool whole = false;
            List<(int From, int To)>? later = null;
            for (int i = head; i < end; i++)
            {
                if (_t[i].Kind != Tok.Ident) continue;
                if (ContractMode != 0 && !_lib && _t[i + 1].Kind == Tok.LParen && (_t[i].Sym == _nAssert || (i < body && ContractSpec(i)))) { (later ??= []).Add((i, Matching(i + 1))); i = later[^1].To; continue; }
                Use(i);
            }
            int certain = caps.Count;
            if (later != null) foreach (var (from, to) in later) for (int i = from + 1; i < to; i++) if (_t[i].Kind == Tok.Ident) Use(i);
            for (int i = certain; i < caps.Count; i++) caps[i].Checked = true;
            if (wantThis && self == null && _this != null) self = ThisExpr(pos);
            void Use(int i)
            {
                if (KwAt(i) == Kw.This) { wantThis = true; return; }
                if (_t[i].Sym < (int)Kw.CxxCount || _t[i - 1].Kind is Tok.Dot or Tok.Arrow or Tok.ColonColon || own.Contains(_t[i].Sym)) return;
                if (Find(_t[i].Sym) is not { } s) return;
                whole = Whole(i);
                if (s.Kind == SK.Pack) { if (s.Elems == null) foreach (Var v in PackVars(s)) if (Wanted(v)) Plain(v, byRef, pos); }
                else if (s is { Kind: SK.Var, V: { Global: false } v }) { if (Wanted(v)) Plain(v, byRef, pos); }
                else if (s.Kind == SK.Field || (s is { Kind: SK.Func or SK.Template, Owner.Kind: ScopeKind.Class })) wantThis = true;
            }
            // Whether a constant's address may be needed there: of '&a', and of an operand that a reference may be bound to.
            bool Whole(int i) => _t[i - 1].Kind == Tok.Amp ? !(_t[i - 2].Kind is Tok.RParen or Tok.RBracket or Tok.Num || _t[i - 2].Kind == Tok.Ident && _t[i - 2].Sym >= (int)Kw.CxxCount)
                : (_t[i - 1].Kind is Tok.LParen or Tok.Comma or Tok.LBrace or Tok.Assign or Tok.Question or Tok.Colon || KwAt(i - 1) == Kw.Return) && _t[i + 1].Kind is Tok.RParen or Tok.Comma or Tok.RBrace or Tok.Semi or Tok.Colon;
            bool Wanted(Var v)
            {
                if (v.X?.Owner == null) return false;
                if (v.X.Const != null && (v.X.RefConst || v.X.Const.Ty.IsScalar && !whole)) return false;
                if (v.X.Alias is { Kind: ExprKind.Var, V.Global: true }) return false;
                if (v.X.Owner != _fn && !(_fn?.X?.Cls is { } o && Info(o).Caps?.ContainsKey(v) == true)) return false;
                CType t = NoRef(v.Ty);
                return byRef || !IsClass(t) || Ability(t, Synth.CopyCtor).Ok;
            }
        }
        // The class.
        int k = 0;
        foreach (Capture c in caps)
        {
            c.F = new Field { Name = N("." + k++ + c.V.Name), Ty = c.Ty, X = new FieldInfo { Pos = pos, Checked = c.Checked } };
            Complete(c.F.Ty);       // a reference to it did not need that
            cls.Struct.Fields.Add(c.F);
            x.Caps[c.V] = c.F;
        }
        if (self != null)
        {
            x.ThisCap = new Field { Name = N(".this"), Ty = selfCopy ? self.Ty.Base!.Unq : self.Ty.Unq, X = new FieldInfo { Pos = pos } };
            cls.Struct.Fields.Add(x.ThisCap);
        }
        Spot p = Save();
        x.Completing = true;
        byte access = _access;
        var aligns = new List<(int Align, bool Packed)>();
        foreach (Field _ in cls.Struct.Fields) aligns.Add((0, false));
        _access = 0;
        GoTo(new Src(tokens, 0), x.Scope);
        MemberDecl(cls, x, aligns);
        LayoutClass(cls, x, aligns, new Attrs());
        x.Laid = true;
        x.Completing = false;
        cls.Struct.Complete = true;
        DeclareSpecials(cls);
        if (!_lib && !_pat && _sfinae + _trial + _unevaluated == 0 && (_fn == null || !IsInstance(_fn))) _checkLater.AddRange(x.Bodies);
        Restore(p);
        _access = access;
        _i = end;
        Advance();
        return MakeObj(cls, pos, to =>
        {
            var items = new List<InitItem>();
            int lives = _lives;
            foreach (Capture c in caps)
            {
                Field f = c.F!;
                Expr place = FieldPlace(to, f, pos);
                if (IsRef(f.Ty)) { items.Add(new InitItem(f.Offset, f.Ty.Base!.Ptr, null, PtrValue(Coerce(c.Init, f.Ty, pos), pos))); continue; }
                if (f.Ty.Kind == TypeKind.Array) { items.Add(new InitItem(f.Offset, f.Ty, null, CopyArray(place, c.Init, pos))); continue; }
                if (IsClass(f.Ty)) AddObject(Coerce(c.Init, f.Ty.Unq, pos, c.Direct), place, f.Offset, f.Ty.Unq, items, pos);
                else items.Add(new InitItem(f.Offset, f.Ty.Unq, null, ParamValue(Coerce(c.Init, f.Ty.Unq, pos, c.Direct), f.Ty.Unq)));
            }
            if (x.ThisCap is { } tf)
            {
                Expr place = FieldPlace(to, tf, pos);
                if (selfCopy) AddObject(Coerce(DerefOf(self!, pos), tf.Ty, pos), place, tf.Offset, tf.Ty, items, pos);
                else items.Add(new InitItem(tf.Offset, tf.Ty, null, CopyLvalue(self!, pos)));
            }
            Expr r = new(ExprKind.Init, CType.Void, pos) { A = to, Items = items };
            return _lives != lives ? new Expr(ExprKind.Guard, CType.Void, pos) { A = r } : r;
        });
    }

    private static Var[] PackVars(Sym s) => s.VElems ?? [.. s.SElems!.Select(e => e.V!)];

    private Capture InitCapture(bool refs, int at)
    {
        Given g = ReadInit();
        Expr e = g.E ?? (g.Args is [{ } o] ? o : throw Err(at, "an init-capture takes one initializer"));
        if (g.Form == Tok.LBrace && e.Args.Length == 1) e = e.Args[0];
        CType t = DeduceAuto(refs ? RefTo(AutoTy, false) : AutoTy, e, at);
        var v = new Var { Name = "", Ty = t, Pos = at, X = new VarInfo { Owner = Nobody } };
        return new Capture { V = v, Init = e, Ty = t, Direct = true };
    }

    private void InitPack(int name, bool refs, ClassInfo x, List<Capture> caps, int at)
    {
        int from = _i, e = K == Tok.Assign ? ElementEnd(_i + 1, true) : Matching(_i) + 1;
        List<Sym> packs = PacksIn(from, e) ?? throw Err(at, "no parameter packs to expand in an init-capture");
        var l = new List<Sym>();
        Expand(packs, () =>
        {
            _i = from;
            Capture c = InitCapture(refs, at);
            caps.Add(c);
            l.Add(new Sym { Kind = SK.Var, V = c.V, User = true });
        });
        _i = e - 1;
        Advance();
        x.Scope.Put(name, new Sym { Kind = SK.Pack, SElems = [.. l], User = true });
    }

    /// <summary>From after the captures: where the body's '{' is.</summary>
    private int LambdaBody()
    {
        int i = _i;
        if (_t[i].Kind == Tok.Lt) i = SkipAngles(i);
        while (_t[i].Kind != Tok.LBrace)
        {
            if (_t[i].Kind == Tok.Eof) throw Err("expected the body of a lambda expression");
            if (_t[i].Kind is Tok.LParen or Tok.LBracket) { i = Matching(i) + 1; continue; }
            if (_t[i].Kind == Tok.Lt && OpensAngle(i)) { i = SkipAngles(i); continue; }
            // requires { ... } is not the body.
            if (KwAt(i) == Kw.Requires) { int j = i + 1; if (_t[j].Kind == Tok.LParen && _t[Matching(j) + 1].Kind == Tok.LBrace && RequiresAt(i)) { i = Matching(Matching(j) + 1) + 1; continue; } if (_t[j].Kind == Tok.LBrace) { i = Matching(j) + 1; continue; } }
            i++;
        }
        return i;
    }

    /// <summary>requires (...) { is an expression when another requires, an operator or '(' comes before it.</summary>
    private bool RequiresAt(int i) => KwAt(i - 1) == Kw.Requires || _t[i - 1].Kind is Tok.AndAnd or Tok.OrOr or Tok.LParen;

    /// <summary>The lambda as the declaration of a member operator().</summary>
    private Token[] AsMember(int head, int body, int end)
    {
        var l = new List<Token>(end - head + 16);
        Token like = _t[head];
        void Word(string s) { Token t = like; t.Kind = Tok.Ident; t.Sym = N(s); l.Add(t); }
        void Mark(Tok k) { Token t = like; t.Kind = k; l.Add(t); }
        int i = head;
        if (_t[i].Kind == Tok.Lt)
        {
            Word("template");
            int e = SkipAngles(i);
            l.AddRange(_t.AsSpan(i, e - i));
            i = e;
            if (KwAt(i) == Kw.Requires)
            {
                int save = _i;
                _i = i;
                SkipConstraint();
                l.AddRange(_t.AsSpan(i, _i - i));
                i = _i;
                _i = save;
            }
        }
        while (_t[i].Kind == Tok.LBracket) { int e = Matching(i) + 1; l.AddRange(_t.AsSpan(i, e - i)); i = e; }
        int ps = i, pe = i;
        if (_t[i].Kind == Tok.LParen) pe = i = Matching(i) + 1;
        bool mutable = false, st = false, ce = false, explicitThis = pe > ps && KwAt(ps + 1) == Kw.This;
        var rest = new List<Token>();
        int depth = 0;
        for (; i < body; i++)
        {
            Kw k = depth == 0 ? KwAt(i) : 0;
            if (k == Kw.Mutable) { mutable = true; continue; }
            if (k == Kw.Static) { st = true; continue; }
            if (k == Kw.Constexpr) continue;
            if (k == Kw.Consteval) { ce = true; continue; }
            if (_t[i].Kind == Tok.Arrow) depth = 1;
            rest.Add(_t[i]);
        }
        Word(ce ? "consteval" : "constexpr");
        if (st) Word("static");
        Word("auto");
        Word("operator");
        Mark(Tok.LParen);
        Mark(Tok.RParen);
        if (pe > ps) l.AddRange(_t.AsSpan(ps, pe - ps)); else { Mark(Tok.LParen); Mark(Tok.RParen); }
        if (!mutable && !st && !explicitThis) Word("const");
        l.AddRange(rest);
        l.AddRange(_t.AsSpan(body, end + 1 - body));
        Mark(Tok.Semi);
        Mark(Tok.Eof);
        return [.. l];
    }

    /// <summary>At the start of a lambda's body: 'this' is the one captured.</summary>
    private void EnterLambda(Func f)
    {
        ClassInfo x = Info(f.X!.Cls!);
        _this = null;
        if (x.ThisCap is not { } t) return;
        Expr c = Closure(f, f.Pos);
        Expr m = new(ExprKind.Member, t.Ty.With(CvOf(c.Ty)), f.Pos) { A = c, Fld = t };
        _this = IsClass(t.Ty) ? MakeAddr(m, f.Pos) : m;
    }

    private Expr Closure(Func f, int pos)
    {
        FuncInfo x = f.X!;
        if (x.This != null) return DerefOf(new Expr(ExprKind.Var, x.This.Ty, pos) { V = x.This }, pos);
        if (f.Params.Count > 0 && x.Xobj) return AsBase(NameVar(f.Params[0], pos), Info(x.Cls!).Ty, pos, false);
        throw Err(pos, "a static lambda has no captures");
    }

    /// <summary>A variable of an enclosing function.</summary>
    private Expr Captured(Var v, int pos)
    {
        VarInfo x = v.X!;
        if (_fn?.X?.Cls is { } c && Info(c) is { Lambda: true, Caps: { } caps } && caps.TryGetValue(v, out Field? f))
        {
            if (f.X!.Checked && _contract?.F == _fn) throw Err(pos, $"'{v.Name}' is captured only by a contract assertion: capture it explicitly");
            Expr e = FieldOf(Closure(_fn!, pos), f, pos);
            (e.X ??= new ExprInfo()).IdExpr = true;
            if (x is { RefConst: false, Const: { Ty.IsScalar: true } k0 }) e.X!.Value = k0;
            e.X!.RefTy = x.Declared ?? (IsRef(v.Ty) ? v.Ty : null);
            return e;
        }
        if (x.Const is { } k) return CopyLvalue(k, pos);
        if (x.Alias is { } a && _unevaluated > 0) return CopyLvalue(a, pos);
        if (_unevaluated > 0 || _fn == null || _pat || x.Owner == Nobody)
        {
            if (!IsRef(v.Ty)) return new Expr(ExprKind.Var, v.Ty, pos) { V = v };
            return new Expr(ExprKind.Deref, v.Ty.Base!, pos) { A = new Expr(ExprKind.Var, v.Ty.Base!.Ptr, pos) { V = v }, X = new ExprInfo { RefTy = v.Ty, IdExpr = true } };
        }
        throw Err(pos, $"'{v.Name}' is not captured");
    }

    // ---- as a function pointer ----

    /// <summary>A lambda without captures converts to a pointer to a function.</summary>
    private void LambdaConversion(CType cls, ClassInfo x)
    {
        x.ConvDone = true;
        if (cls.Struct!.Fields.Count > 0) return;
        if (x.Scope.Find(N("operator()")) is not { Fns: [{ } op] } || op.X!.Xobj) return;
        x.Convs.Add(PointerConversion(cls, op));
    }

    private Func PointerConversion(CType cls, Func op)
    {
        NeedType(op);
        ClassInfo x = Info(cls);
        CType ft = FnType(op.Ty.Base!, op.Ty.Params, op.Ty.Variadic, 0, 0, op.Ty.X?.NoThrow ?? false);
        Func target = op;
        if (op.X!.This != null)
        {
            target = new Func { Name = op.Name, Ty = ft, Pos = op.Pos, Static = true, X = new FuncInfo { Scope = x.Scope, Constexpr = true, NoThrowKnown = true, Name = op.X.Name, Synth = Synth.Invoker } };
            target.Params = [.. op.Params.Where(p => p != op.X.This).Select(p => new Var { Name = p.Name, Ty = p.Ty, Pos = p.Pos, X = new VarInfo { Param = true } })];
            foreach (Var p in target.Params) p.X!.Owner = target;
            target.X.Make = f =>
            {
                var b = new Stmt(StmtKind.Block, f.Pos) { Items = [] };
                f.Body = b;
                Refer(op);
                var a = new List<Expr> { new(ExprKind.Int, op.X.This.Ty.Unq, f.Pos) };
                foreach (Var p in f.Params) a.Add(HandOn(p, f.Pos));
                PassCall(f, new Expr(ExprKind.FuncRef, CallTyOf(op).Ptr, f.Pos) { Fn = op }, a, op.Ty.Base!, b.Items!, !IsNoThrow(op), null, f.Pos);
            };
            _prog.Funcs.Add(target);
        }
        var c = new Func { Name = "operator", Ty = FnType(ft.Ptr, [], false, Quals.Const, 0, true), Pos = op.Pos, Static = true, X = new FuncInfo { Cls = cls, Scope = x.Scope, Conv = true, Constexpr = true, NoThrowKnown = true, Name = N("operator") } };
        c.X.This = new Var { Name = "this", Ty = cls.With(Quals.Const).Ptr, Pos = op.Pos, X = new VarInfo { Owner = c, Param = true } };
        c.Params = [c.X.This];
        c.X.Make = f => f.Body = new Stmt(StmtKind.Block, f.Pos) { Items = [new Stmt(StmtKind.Return, f.Pos) { E = FuncPtr(target, f.Pos) }] };
        _prog.Funcs.Add(c);
        return c;
    }

    /// <summary>A generic lambda without captures, for a pointer of that type.</summary>
    private Func? GenericConversion(CType cls, CType want, int pos)
    {
        ClassInfo x = Info(cls);
        if (!x.Lambda || cls.Struct!.Fields.Count > 0 || !want.IsPtr || want.Base!.Kind != TypeKind.Func) return null;
        if (x.Scope.Find(N("operator()")) is not { Tmpls: [{ } t] }) return null;
        List<Expr> args = [.. want.Base.Params.Select(ProbeRef)];
        Cand? c = Resolve(null, [t], args, Probe(cls.With(Quals.Const), true), null, pos, new ResolveOptions { Quiet = true }, out _);
        if (c == null) return null;
        foreach (Func o in x.Convs) if (o.X!.Of == c.F) return SameType(o.Ty.Base!.Base!.Base!, want.Base.Base!) ? o : null;
        Func f = PointerConversion(cls, c.F);
        f.X!.Of = c.F;
        x.Convs.Add(f);
        return SameSig(f.Ty.Base!.Base!, want.Base) ? f : null;
    }
}
