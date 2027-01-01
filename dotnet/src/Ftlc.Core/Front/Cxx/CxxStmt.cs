using Ftlc.Support;

namespace Ftlc.Front;

// Function bodies, on demand, and statements.
public sealed partial class Parser
{
    /// <summary>The function whose body is being read.</summary>
    private sealed class FnState
    {
        public Func F = null!;
        public readonly Dictionary<int, LabelDef> Labels = [];
        public readonly Stack<Stmt> Switches = new();
        public readonly Stack<CType> SwitchTypes = new();
        public Scope? Top;                                  // the outermost block's
        public readonly List<(Stmt S, Var? V)> Returns = [];
        public bool Deduced;                                // 'auto' has been given a type
        public Stmt? TopBlock;
        public int Consteval, Handlers;                     // inside those
        public CoState? Co;
    }

    private FnState? _state;
    private Expr? _this;
    private bool _inFull;
    private List<Expr>? _flags;
    private readonly Queue<Func> _bodies = new();

    /// <summary>The body is wanted some time: to be compiled, or only to be checked.</summary>
    private void NeedBody(Func f) { if (WhyOn) _neededBy.TryAdd(f, (_fn, P)); _bodies.Enqueue(f); }

    private readonly Dictionary<Func, (Func? By, int Pos)> _neededBy = [];

    /// <summary>Whether there is, or will be, a body.</summary>
    private static bool WillHaveBody(Func f) => f.Body != null || f.LazyStart >= 0 || f.X is { } x && (x.Body.Has || x.Make != null);

    /// <summary>Reads the bodies that are waiting, and those they need.</summary>
    private bool ReadBodies()
    {
        bool any = false;
        while (_bodies.TryDequeue(out Func? f))
        {
            any = true;
            if (f.X!.Broken || f.AliasTo != null) continue;
            GuardedBody(f);
        }
        return any;
    }

    /// <summary>Reads a function's body now, wherever the parser is.</summary>
    private void BodyNow(Func f)
    {
        FuncInfo x = f.X!;
        if (x.Parsing || f.Body != null || f.Runtime) return;
        if (!x.Body.Has && x.Make == null) { FindBody(f); if (!x.Body.Has) return; }
        if (WhyOn) _neededBy.TryAdd(f, (_fn, P));
        Spot p = Save();
        int lives = _lives, sf = _sfinae, trial = _trial, noabs = _noAbstract, noacc = _noAccess;
        bool cxx = _cxx;
        byte access = _access;
        var vla = _pendingVla;
        Src body = x.Body;
        Scope? unit = _libraryOf;
        if (++_nest > 700) throw Err(f.Pos, "functions nested too deeply");
        x.Parsing = true;
        bool ok = false;
        int open = 0, end = -1;
        WarnState? warnings = EnterWarnings(f, !body.Has || ReferenceEquals(body.T, _libTokens));
        try
        {
            _cxx = true;
            _trial += _sfinae;
            _sfinae = 0; _noAbstract = 0; _noAccess = 0;
            _runtime = false; _pat = false; _noGt = false; _unevaluated = 0; _loops = 0; _lives = 0; _pendingVla = null; _autoAt = -1; _access = 0; _cLinkage = false; _externBlock = false;
            _fn = f;
            _state = new FnState { F = f };
            _this = x.This != null ? new Expr(ExprKind.Var, x.This.Ty, f.Pos) { V = x.This } : null;
            if (x.This != null && x.Cls is { } cls && IsClass(cls) && !Info(cls).Laid) Complete(cls);
            if (f.Ty.Variadic) f.VaPtr = new Var { Name = ".va", Ty = CType.Char.Ptr, Pos = f.Pos };
            foreach (Var v in f.Params)
                if (!IsRef(v.Ty)) { if (IsClass(v.Ty)) Complete(v.Ty); if (!v.Ty.IsComplete) throw Err(v.Pos, $"parameter '{v.Name}' has incomplete type '{TypeText(v.Ty)}'"); }
            if (x.Make != null && !body.Has) { _scope = x.Scope; _lib = false; x.Make(f); }
            else
            {
                x.Body = default;
                if (_unit > 1 && !ReferenceEquals(body.T, _libTokens)) LibraryFor(x.Scope);
                GoTo(body, x.ParamScope!);
                _sees = SeesUpTo(f);
                if (x.Cls != null && Info(x.Cls).Lambda) EnterLambda(f);
                f.Body = new Stmt(StmtKind.Block, P) { Items = [] };
                open = _i;
                bool coro = IsCoroutine(open);
                ReadBody(f, x);
                if (!coro) end = _i;
            }
            if (f.Name == "main" && x.Scope.Space.Root && x.Cls == null) _prog.Main = f;
            FinishReturns(f, x);
            if (end >= 0 && _warnTokens && x is { Actor: false, Defaulted: false })
            {
                _i = end;
                BodyWarnings(f, open);
            }
            foreach (LabelDef l in _state.Labels.Values) if (!l.Defined && !(Engine is { Errors: > 0 })) throw Err(l.Pos, $"label '{l.Name}' used but not defined");
            ok = true;
        }
        catch (CompileError) when (WhyOn && WhyBody(f)) { throw; }
        finally
        {
            x.Parsing = false;
            if (!ok) { x.Body = body; f.Body = null; x.Broken = true; }
            _nest--;
            Restore(p);
            if (_libraryOf != unit) LibraryFor(unit);
            LeaveWarnings(warnings);
            (_lives, _sfinae, _trial, _noAbstract, _noAccess, _cxx, _access, _pendingVla) = (lives, sf, trial, noabs, noacc, cxx, access, vla);
        }
    }

    private bool WhyBody(Func f)
    {
        for (Func? g = f; g != null && _neededBy.TryGetValue(g, out var by); g = by.By) Console.Error.WriteLine($"in {Pretty(g)}, needed at {_map.Describe(by.Pos)}");
        return false;
    }

    /// <summary>A member of a class template that is defined outside of it.</summary>
    private void FindBody(Func f)
    {
        FuncInfo x = f.X!;
        if (x.Tmpl != null) { if (x.Tmpl.Def != null && x.Tmpl.Def != x.Tmpl) BodyFrom(f, x.Tmpl.Def, x.Args!); else if (x.Cls != null) OutsideBody(f, x.Tmpl); return; }
        if (x.Cls != null) OutsideBody(f, null);
    }

    /// <summary>The body from another declaration of the template, whose parameters may be named otherwise.</summary>
    private void BodyFrom(Func f, Template def, TArg[] args) => At(def.Decl, Bind(def, args), () => { TakeOutside(f, false); f.X!.Sees = def.Seq; return 0; });

    /// <summary>At a declaration outside the class: its parameters' names and its body are the function's.</summary>
    private bool TakeOutside(Func f, bool check)
    {
        FuncInfo x = f.X!;
        _pat = false; _fn = null; _state = null; _this = null; _unevaluated = 0;
        var spec = MemberSpecs();
        var d = new XDecl { A = spec.A };
        CType ty = XDeclarator(spec.Ty, d);
        Attributes(ref d.A);
        ty = Attributed(ty, ref d.A, d.Pos);
        if (IsX(Kw.Requires)) { d.ReqAt = new Src(_t, _i + 1); SkipConstraint(); }
        if (ty.Kind != TypeKind.Func) return false;
        if (check && !SameSig(ty, f.Ty, false) && !x.Dtor) return false;
        Src req = x.Tmpl?.TrailReq ?? x.ReqAt;
        if (check && (req.Has != d.ReqAt.Has || req.Has && ReqKey(req) != ReqKey(d.ReqAt))) return false;
        if (K == Tok.Assign) { Advance(); if (AcceptKwX(Kw.Default)) { SynthesizeDefault(f, f.Pos); return true; } return false; }
        if (K is not (Tok.LBrace or Tok.Colon) && !IsX(Kw.Try)) return false;
        TakeBody(f, d);
        return true;
    }

    /// <summary>The text of a requires-clause, with the parameters by number: their names may be others.</summary>
    private string HeadKey(Src req, TParam[] ps) => At(req, _scope, () =>
    {
        int from = _i--;
        SkipConstraint();
        var b = new System.Text.StringBuilder();
        for (int k = from; k < _i; k++)
        {
            int n = _t[k].Kind == Tok.Ident ? Array.FindIndex(ps, p => p.Name == _t[k].Sym) : -1;
            b.Append(n >= 0 ? "$" + n : Key(k, k + 1)).Append(' ');
        }
        return b.ToString();
    });

    private void OutsideBody(Func g, Template? t)
    {
        CType cls = g.X!.Cls!;
        ClassInfo x = Info(cls);
        foreach (var (c, args, inner) in OutsideOf(x))
        {
            foreach (Template o in c.OutDefs!)
            {
                if ((o.IsExtern ? o.Depth : 0) != inner) continue;
                if (o.Name != g.X.Name && !(g.X.Dtor && _names.Name(o.Name) == "~") && !(g.X.Conv && _names.Name(o.Name).StartsWith("operator", StringComparison.Ordinal))) continue;
                Scope at = Bind(o, args);
                bool ok;
                try
                {
                    ok = At(o.Decl, at, () =>
                    {
                        if (t == null) { if (IsX(Kw.Template)) return false; return TakeOutside(g, true); }
                        // A member template's own head: its parameters bound to the arguments.
                        if (!IsX(Kw.Template)) return false;
                        Advance();
                        TParam[] ps = TemplateHead(out Src req);
                        if (ps.Length != t.Params.Length || req.Has != t.HeadReq.Has || req.Has && HeadKey(req, ps) != HeadKey(t.HeadReq, t.Params)) return false;
                        for (int k = 0; k < ps.Length; k++) if (ps[k].Kind != t.Params[k].Kind || ps[k].Pack != t.Params[k].Pack || ps[k].ConceptAt.Has != t.Params[k].ConceptAt.Has || ps[k].Kind == 1 && ps[k].TypeAt.Has && t.Params[k].TypeAt.Has && ValueTypeKey(ps, k) != ValueTypeKey(t.Params, k) && c.OutDefs.Count(q => q.Name == o.Name) > 1) return false;
                        var m = new Template { Kind = TK.Func, Name = t.Name, Params = ps, Scope = at };
                        _scope = Bind(m, g.X.Args!);
                        return TakeOutside(g, t.Params.Length > 0);
                    });
                }
                catch (CompileError e) when (!e.Fatal && c.OutDefs.Count(q => q.Name == o.Name) > 1) { ok = false; }
                if (ok) { g.X.Sees = o.Seq; return; }
            }
        }
    }

    private void ReadBody(Func f, FuncInfo x)
    {
        bool tried = AcceptX(Kw.Try);
        List<Stmt> to = f.Body!.Items!;
        var body = new Stmt(StmtKind.Block, P) { Items = [] };
        bool coro = IsCoroutine(_i);
        BeginContracts(f, f.Body);
        if (x.Ctor) CtorParts(f, x, body.Items!);
        else if (x.Dtor) DtorParts(x, body.Items!);
        if (K != Tok.LBrace) throw Err($"expected a function body before {Shown()}");
        if (coro) { CoroutineBody(f, f.Body, tried); return; }
        body.Items!.Add(XBlock(true));
        if (tried)
        {
            // The parameters are still there in the handlers; a constructor's or destructor's rethrow at their end.
            var t = new Stmt(StmtKind.Try, P) { Body = body };
            Handlers(t, x.Ctor || x.Dtor);
            to.Add(t);
        }
        else to.Add(body);
    }

    private void FinishReturns(Func f, FuncInfo x)
    {
        FnState st = _state!;
        if (x.AutoRet && !st.Deduced) SetResult(f, AutoIn(f.Ty.Base!) is { } a && f.Ty.Base!.Kind == TypeKind.Auto ? CheckAuto(a, CType.Void, f.Pos) : throw Err(f.Pos, "no return statement in a function whose result is deduced"));
        EndContracts(f);
        // The one variable that every 'return' names lives in the result's place.
        CType r = f.Ty.Base!;
        if (!IsClass(r) || st.Returns.Count == 0 || st.Labels.Count > 0) return;
        Var? v = st.Returns[0].V;
        if (v == null || !st.Returns.TrueForAll(q => q.V == v) || v.Align > r.Align || !SameType(v.Ty.Unq, r.Unq)) return;
        Stmt? d = TopDecl(st, v);
        if (d == null) return;
        v.Place = DerefOf(new Expr(ExprKind.RetSlot, r.Unq.Ptr, f.Pos), f.Pos);
        d.Hi = 1;                                           // destroyed only by an exception
        foreach (var (s, _) in st.Returns) s.E = null;
    }

    private static Stmt? TopDecl(FnState st, Var v)
    {
        if (st.TopBlock == null) return null;
        foreach (Stmt s in st.TopBlock.Items!) if (s.Kind == StmtKind.Decl && s.V == v) return s;
        return null;
    }

    private void SetResult(Func f, CType r)
    {
        CType t = f.Ty;
        f.Ty = FnType(r, t.Params, t.Variadic, t.X?.FnQ ?? 0, t.X?.FnRef ?? 0, t.X?.NoThrow ?? false);
        f.X!.CallTy = null;
        f.X.AutoRet = false;
        _state!.Deduced = true;
    }

    // ---- blocks ----

    private Stmt XBlock(bool top = false)
    {
        var b = new Stmt(StmtKind.Block, P) { Items = [] };
        Expect(Tok.LBrace);
        Scope outer = _scope;
        Dictionary<int, int>? labels = _blockLabels;
        Push(ScopeKind.Block);
        if (top) { _state!.Top = _scope; _state.TopBlock = b; }
        while (K != Tok.RBrace)
        {
            if (K == Tok.Eof) throw Err(b.Pos, "this '{' has no '}'");
            int at = _i;
            GuardedX(b);
            if (!_warn) continue;
            UnreachableAfter(at);
            if (_loops == 0) EndlInLoop(at);
            CostlyStatement(at);
        }
        _scope = outer;
        _blockLabels = labels;
        Advance();
        return b;
    }

    private Dictionary<int, int>? _blockLabels;         // __label__

    private void XItem(Stmt b)
    {
        if (K == Tok.LBracket && Peek() == Tok.LBracket)
        {
            var a = new Attrs();
            int at = _i;
            Attributes(ref a);
            if (Accept(Tok.Semi)) return;
            if (IsDeclaration()) _i = at;
        }
        else if (IsX(Kw.Attribute))
        {
            var a = new Attrs();
            int at = _i;
            Attributes(ref a);
            if (Accept(Tok.Semi)) return;
            _i = at;
        }
        switch (XKw)
        {
            case Kw.StaticAssert: XStaticAssert(); return;
            case Kw.Using: LocalUsing(b); return;
            case Kw.Namespace: NamespaceDecl(false); return;
            case Kw.Label:
                Advance();
                _blockLabels = _blockLabels == null ? [] : new(_blockLabels);
                do { int n = Ident(); _blockLabels[n] = N(_names.Name(n) + "#" + P); } while (Accept(Tok.Comma));
                Expect(Tok.Semi);
                return;
            case Kw.Extension when IsDeclaration(): Advance(); XItem(b); return;
        }
        if (IsDeclaration()) { SimpleDecl(b); return; }
        b.Items!.Add(XStatement());
    }

    private void LocalUsing(Stmt b)
    {
        // using namespace N, using N::x, using T = ...: as at namespace scope, into this block.
        UsingDecl();
    }

    /// <summary>Whether a declaration starts here, rather than an expression that begins with a type.</summary>
    private bool AttributedDeclaration()
    {
        if (K != Tok.LBracket) return IsDeclaration();
        int at = _i;
        var a = new Attrs();
        Attributes(ref a);
        bool any = K != Tok.LBracket && IsDeclaration();
        _i = at;
        return any;
    }

    private bool IsDeclaration()
    {
        if (K == Tok.Ident && Peek() == Tok.Colon && IsName) return false;
        if (!XStartsType(0, true)) return false;
        Kw k = XKw;
        if (k is Kw.Static or Kw.Extern or Kw.Constexpr or Kw.Consteval or Kw.Constinit or Kw.Typedef or Kw.Register or Kw.ThreadLocal or Kw.Struct or Kw.Class or Kw.Union or Kw.Enum
            or Kw.Const or Kw.Volatile or Kw.Alignas or Kw.Attribute or Kw.Inline) return true;
        if (K == Tok.LBracket) return true;
        int save = _i;
        try
        {
            // Past the type's words: what follows decides.
            if (k is Kw.CxxCount || K == Tok.ColonColon || k is Kw.Decltype or Kw.Typename or Kw.Typeof)
            {
                if (k == Kw.Typename) Advance();
                if (k == Kw.Typeof) { Advance(); SkipBalanced(); }
                else
                {
                    NameRef r = ReadName(true);
                    if (r.IsConcept) return true;
                }
            }
            else while (IsTypeKeyword(XKw) && XKw is not (Kw.Decltype or Kw.Typeof)) Advance();
            while (XKw is Kw.Const or Kw.Volatile or Kw.Static or Kw.Constexpr) return true;
            if (K == Tok.LBrace) return false;
            if (K != Tok.LParen) return true;
            // T(x) declares x when that is all there is in the parentheses, or a pointer or reference to it.
            int i = _i + 1, e = Matching(_i);
            Tok after = _t[e + 1].Kind;
            while (_t[i].Kind == Tok.LParen && Matching(i) == e - 1) { i++; e--; }
            if (IsMemberPointerAt(i)) return true;
            bool star = false;
            while (_t[i].Kind is Tok.Star or Tok.Amp or Tok.AndAnd || KwAt(i) is Kw.Const or Kw.Volatile or Kw.Restrict) { star = true; i++; }
            if (i >= e) return false;
            if (_t[i].Kind != Tok.Ident || _t[i].Sym < (int)Kw.CxxCount) return false;
            if (star) return after is Tok.LParen or Tok.LBracket or Tok.Semi or Tok.Assign or Tok.Comma && (i + 1 == e || _t[i + 1].Kind is Tok.LBracket or Tok.LParen) && !(after is Tok.Semi && Find(_t[i].Sym) is { Kind: SK.Var });
            if (i + 1 != e) return false;
            if (after is Tok.Semi or Tok.Assign or Tok.LBracket or Tok.LBrace) return true;
            if (after == Tok.LParen && _t[Matching(_i) + 1].Kind == Tok.LParen && Matching(Matching(_i) + 1) is var m2 && _t[m2 + 1].Kind is Tok.Semi or Tok.Assign && Find(_t[i].Sym) == null) return true;
            return after == Tok.Comma && false;
        }
        finally { _i = save; }
    }

    private Expr Statementwise(Func<Expr> read) => MakeFullOf(() => Discarded(read()));

    private LabelDef XLabel(int name, int pos)
    {
        if (_blockLabels != null && _blockLabels.TryGetValue(name, out int own)) name = own;
        if (!_state!.Labels.TryGetValue(name, out LabelDef? l)) _state.Labels[name] = l = new LabelDef { Name = _names.Name(name), Pos = pos };
        return l;
    }

    private Stmt XStatement()
    {
        int pos = P;
        if (K == Tok.LBracket && Peek() == Tok.LBracket) { var a = new Attrs(); Attributes(ref a); }
        if (K == Tok.LBrace) return XBlock();
        if (Accept(Tok.Semi)) return new Stmt(StmtKind.Empty, pos);
        if (IsName && Peek() == Tok.Colon)
        {
            LabelDef l = XLabel(Ident(), pos);
            if (l.Defined) throw Err(pos, $"duplicate label '{l.Name}'");
            l.Defined = true;
            Advance();
            var a = new Attrs();
            Attributes(ref a);
            return new Stmt(StmtKind.Label, pos) { Label = l, Body = XLabelled() };
        }
        switch (XKw)
        {
            case Kw.Attribute: { var a = new Attrs(); Attributes(ref a); return XStatement(); }
            case Kw.If: return IfStatement();
            case Kw.While:
            {
                Advance();
                if (_warn) AssignInCondition();
                Expect(Tok.LParen);
                Scope outer = _scope;
                Push(ScopeKind.Block);
                var decl = new Stmt(StmtKind.Block, pos) { Items = [] };
                Expr c = Condition(decl);
                Expect(Tok.RParen);
                Stmt body = XLoopBody();
                _scope = outer;
                if (decl.Items!.Count == 0) return new Stmt(StmtKind.While, pos) { E = c, Body = body };
                decl.Items.Add(new Stmt(StmtKind.If, pos) { E = XNot(c, pos), Body = new Stmt(StmtKind.Break, pos) });
                decl.Items.Add(body);
                return new Stmt(StmtKind.While, pos) { E = IntLit(1, pos), Body = decl };
            }
            case Kw.Do:
            {
                Advance();
                Stmt body = XLoopBody();
                if (!AcceptKwX(Kw.While)) throw Err("expected 'while' after the body of 'do'");
                if (_warn) AssignInCondition();
                Expect(Tok.LParen);
                Expr c = MakeFullOf(() => Truthy(XExpression(), pos));
                Expect(Tok.RParen);
                Expect(Tok.Semi);
                return new Stmt(StmtKind.DoWhile, pos) { E = c, Body = body };
            }
            case Kw.For: return ForStatement();
            case Kw.Break:
                if (_loops == 0 && _state!.Switches.Count == 0) throw Err("break statement not within loop or switch");
                Advance();
                Expect(Tok.Semi);
                return new Stmt(StmtKind.Break, pos);
            case Kw.Continue:
                if (_loops == 0) throw Err("continue statement not within a loop");
                Advance();
                Expect(Tok.Semi);
                return new Stmt(StmtKind.Continue, pos);
            case Kw.Return: return ReturnStatement();
            case Kw.Goto:
                Advance();
                if (Accept(Tok.Star))
                {
                    Expr e = new(ExprKind.Cast, CType.Void.Ptr, pos) { A = XRvalue(XExpression()) };
                    Expect(Tok.Semi);
                    return new Stmt(StmtKind.GotoPtr, pos) { E = e };
                }
                else
                {
                    LabelDef l = XLabel(Ident(), pos);
                    Expect(Tok.Semi);
                    return new Stmt(StmtKind.Goto, pos) { Label = l };
                }
            case Kw.Switch: return SwitchStatement();
            case Kw.Case:
            {
                if (_state!.Switches.Count == 0) throw Err("case label not within a switch statement");
                Advance();
                int from = _i - 1;
                CType t = _state.SwitchTypes.Peek();
                long lo = Wrap(XConstInt(), t), hi = lo;
                if (Accept(Tok.Ellipsis)) hi = Wrap(XConstInt(), t);
                Expect(Tok.Colon);
                var s = new Stmt(StmtKind.Case, pos) { Lo = lo, Hi = hi };
                if (_warn) _caseTokens[s] = (from, _i - 1);
                bool u = t.IsUnsigned;
                if (u ? (ulong)hi >= (ulong)lo : hi >= lo)
                {
                    foreach (Stmt o in _state.Switches.Peek().Cases!)
                        if (o.Kind == StmtKind.Case && (u ? (ulong)o.Lo <= (ulong)hi && (ulong)o.Hi >= (ulong)lo : o.Lo <= hi && o.Hi >= lo)) throw Err(pos, "duplicate case value");
                    _state.Switches.Peek().Cases!.Add(s);
                }
                s.Body = XLabelled();
                return s;
            }
            case Kw.Default:
            {
                if (_state!.Switches.Count == 0) throw Err("'default' label not within a switch statement");
                Advance();
                Expect(Tok.Colon);
                var s = new Stmt(StmtKind.Default, pos);
                if (_warn) _caseTokens[s] = (_i - 2, _i - 1);
                if (_state.Switches.Peek().Cases!.Exists(c => c.Kind == StmtKind.Default)) throw Err(pos, "multiple default labels in one switch");
                _state.Switches.Peek().Cases!.Add(s);
                s.Body = XLabelled();
                return s;
            }
            case Kw.Asm: return AsmStatement();
            case Kw.Try:
            {
                Advance();
                var t = new Stmt(StmtKind.Try, pos) { Body = XBlock() };
                Handlers(t, false);
                return MayThrow(t.Body) ? t : t.Body!;
            }
            case Kw.CoReturn: return CoReturn();
        }
        if (ContractMode != 0 && !_lib && K == Tok.Ident && _t[_i].Sym == _nAssert) return ContractAssert();
        int first = _i;
        Expr x = Statementwise(() => { Expr v = XExpression(); if (_warn && K == Tok.Semi) DiscardedX(v, first); return v; });
        Expect(Tok.Semi);
        return new Stmt(StmtKind.Expr, pos) { E = x };
    }

    private Stmt XLabelled()
    {
        if (K == Tok.RBrace) return new Stmt(StmtKind.Empty, P);
        if (XKw is Kw.Using or Kw.Typedef or Kw.StaticAssert || (!(IsName && Peek() == Tok.Colon) && AttributedDeclaration()))
        {
            // Its scope is the block around, which reads it next.
            return new Stmt(StmtKind.Empty, P);
        }
        return XStatement();
    }

    /// <summary>A statement with a scope of its own.</summary>
    private Stmt Scoped()
    {
        if (K == Tok.LBrace) return XBlock();
        Scope outer = _scope;
        Push(ScopeKind.Block);
        int at = _i;
        Stmt s;
        if (AttributedDeclaration()) SimpleDecl(s = new Stmt(StmtKind.Block, P) { Items = [] });
        else if (XKw is Kw.StaticAssert or Kw.Using) XItem(s = new Stmt(StmtKind.Block, P) { Items = [] });
        else s = XStatement();
        if (_warn) CostlyStatement(at);
        _scope = outer;
        return s;
    }

    private Stmt XLoopBody()
    {
        _loops++;
        Stmt s = Scoped();
        _loops--;
        return s;
    }

    /// <summary>A condition: an expression, or a declaration, which goes into <paramref name="b"/>.</summary>
    private Expr Condition(Stmt b)
    {
        int pos = P;
        if (!IsDeclaration()) return MakeFullOf(() => Truthy(XExpression(), pos));
        XSpec s = XSpecifiers();
        if (s.Auto && K is Tok.LBracket or Tok.Amp or Tok.AndAnd && IsBinding()) throw Unsupported(pos, "a structured binding as a condition");
        var d = new XDecl { A = s.A };
        Scope at = _scope;
        CType t = XDeclarator(s.Ty, d);
        _scope = at;
        if (K is not (Tok.Assign or Tok.LBrace)) throw Err("expected an initializer in a condition");
        LocalVar(s, d, t, at, b);
        return MakeFullOf(() => Truthy(NameVar(at.Find(d.Name)!.V!, pos), pos));
    }

    /// <summary>Whether a ';' ends what comes before the condition.</summary>
    private bool HasInit()
    {
        for (int i = _i; ; i++)
        {
            Tok k = _t[i].Kind;
            if (k is Tok.LParen or Tok.LBrace or Tok.LBracket) i = Matching(i);
            else if (k == Tok.Semi) return true;
            else if (k is Tok.RParen or Tok.Eof) return false;
        }
    }

    private void InitStatement(Stmt b)
    {
        if (Accept(Tok.Semi)) return;
        if (XKw == Kw.Using) { UsingDecl(); return; }
        if (IsDeclaration()) { SimpleDecl(b); return; }
        b.Items!.Add(new Stmt(StmtKind.Expr, P) { E = Statementwise(XExpression) });
        Expect(Tok.Semi);
    }

    private static Stmt InBlock(Stmt b, Stmt s) { if (b.Items!.Count == 0) return s; b.Items.Add(s); return b; }

    private Stmt IfStatement()
    {
        int pos = P;
        Advance();
        bool ce = AcceptKwX(Kw.Constexpr);
        if (K == Tok.Bang || IsX(Kw.Consteval))
        {
            bool not = Accept(Tok.Bang);
            if (!AcceptX(Kw.Consteval)) throw Err("expected 'consteval'");
            return IfConsteval(not, pos);
        }
        if (_warn) AssignInCondition();
        Expect(Tok.LParen);
        Scope outer = _scope;
        Push(ScopeKind.Block);
        var b = new Stmt(StmtKind.Block, pos) { Items = [] };
        if (HasInit()) InitStatement(b);
        int c0 = _i;
        Expr c;
        if (ce)
        {
            Expr e = MakeFullOf(() => Truthy(XExpression(), pos));
            c = IntLit(ConstTrue(e) ? 1 : 0, pos);
        }
        else c = Condition(b);
        int c1 = _i, b0 = _i + 1, e0 = 0;
        Expect(Tok.RParen);
        var s = new Stmt(StmtKind.If, pos) { E = c };
        bool dead = !ce && c.Kind == ExprKind.Int && !HasLabel(_i);
        if (ce && c.I == 0) { SkipStatement(); s.Body = new Stmt(StmtKind.Empty, pos); }
        else
        {
            if (dead && c.I == 0) _unevaluated++;
            s.Body = Scoped();
            if (dead && c.I == 0) { _unevaluated--; s.Body = new Stmt(StmtKind.Empty, pos); }
        }
        int b1 = _i;
        if (AcceptKwX(Kw.Else))
        {
            e0 = _i;
            if (ce && c.I != 0) SkipStatement();
            else
            {
                dead = !ce && c.Kind == ExprKind.Int && c.I != 0 && !HasLabel(_i);
                if (dead) _unevaluated++;
                s.Else = Scoped();
                if (dead) { _unevaluated--; s.Else = null; }
            }
        }
        _scope = outer;
        if (_warn && !ce) IfWarnings(s, c, c0, c1, b0, b1, e0, _i);
        return InBlock(b, s);
    }

    /// <summary>if consteval: which way depends on who runs the function, which the evaluator finds out by the builtin.</summary>
    private Stmt IfConsteval(bool not, int pos)
    {
        var s = new Stmt(StmtKind.If, pos) { E = new Expr(ExprKind.Builtin, CType.Int, pos) { Name = "is_consteval" } };
        if (!not) _state!.Consteval++;
        s.Body = Scoped();
        if (!not) _state!.Consteval--;
        if (AcceptKwX(Kw.Else))
        {
            if (not) _state!.Consteval++;
            s.Else = Scoped();
            if (not) _state!.Consteval--;
        }
        if (not) (s.Body, s.Else) = (s.Else ?? new Stmt(StmtKind.Block, pos) { Items = [] }, s.Body);
        return s;
    }

    /// <summary>A statement that 'if constexpr' discards: in a template nothing in it is looked at.</summary>
    private void SkipStatement()
    {
        int from = _i;
        SkipOver();
        if (_onlyUser != null && !_lib) for (; from < _i; from++) if (_t[from].Kind == Tok.Ident) _discarded.Add(_t[from].Sym);
    }

    private void SkipOver()
    {
        if (K == Tok.LBrace) { SkipBalanced(); return; }
        if (K == Tok.LBracket && Peek() == Tok.LBracket) SkipBalanced();
        switch (XKw)
        {
            case Kw.If:
                Advance();
                if (AcceptKwX(Kw.Constexpr) || Accept(Tok.Bang)) { }
                if (!AcceptX(Kw.Consteval)) SkipBalanced();
                SkipOver();
                if (AcceptKwX(Kw.Else)) SkipOver();
                return;
            case Kw.While or Kw.For or Kw.Switch: Advance(); SkipBalanced(); SkipOver(); return;
            case Kw.Do: Advance(); SkipOver(); Advance(); SkipBalanced(); Expect(Tok.Semi); return;
            case Kw.Try: Advance(); SkipBalanced(); while (IsX(Kw.Catch)) { Advance(); SkipBalanced(); SkipBalanced(); } return;
        }
        while (K != Tok.Semi)
        {
            if (K == Tok.Eof) throw Err("unexpected end of file");
            if (K is Tok.LParen or Tok.LBrace or Tok.LBracket) SkipBalanced(); else Advance();
        }
        Advance();
    }

    private Stmt SwitchStatement()
    {
        int pos = P;
        Advance();
        Expect(Tok.LParen);
        Scope outer = _scope;
        Push(ScopeKind.Block);
        var b = new Stmt(StmtKind.Block, pos) { Items = [] };
        if (HasInit()) InitStatement(b);
        Expr e;
        int lives = _lives, q0 = _i;
        if (IsDeclaration())
        {
            XSpec s = XSpecifiers();
            var d = new XDecl { A = s.A };
            Scope at = _scope;
            CType t = XDeclarator(s.Ty, d);
            _scope = at;
            LocalVar(s, d, t, at, b);
            e = NameVar(at.Find(d.Name)!.V!, pos);
        }
        else { q0 = _i; e = XExpression(); }
        int q1 = _i;
        if (e.Kind == ExprKind.Ovl) e = Single(e);
        if (IsClass(e.Ty)) e = ScalarOperand(e, "switch", pos, CType.Int);
        e = XRvalue(e);
        CType type = e.Ty;
        if (!e.Ty.IsInteger || e.Ty.Is128) throw Err(pos, "switch quantity not an integer");
        e = Whole(e.Ty.Enum is { Scoped: true } en ? XCast(e, en.Under.Size < 4 ? CType.Int : en.Under, pos) : Promo(e), lives);
        Expect(Tok.RParen);
        var w = new Stmt(StmtKind.Switch, pos) { E = e, Cases = [] };
        _state!.Switches.Push(w);
        _state.SwitchTypes.Push(e.Ty.Unq);
        w.Body = Scoped();
        _state.Switches.Pop();
        _state.SwitchTypes.Pop();
        if (_warn) SwitchWarnings(w, type, q0, q1);
        _scope = outer;
        return InBlock(b, w);
    }

    // ---- for ----

    private Stmt ForStatement()
    {
        int pos = P;
        Advance();
        Expect(Tok.LParen);
        Scope outer = _scope;
        Push(ScopeKind.Block);
        var b = new Stmt(StmtKind.Block, pos) { Items = [] };
        int colon = RangeColon(out bool init);
        if (colon >= 0)
        {
            if (init) InitStatement(b);
            Stmt r = RangeFor(b, pos);
            _scope = outer;
            return r;
        }
        InitStatement(b);
        var s = new Stmt(StmtKind.For, pos);
        var decl = new Stmt(StmtKind.Block, pos) { Items = [] };
        Scope head = _scope;
        if (K != Tok.Semi) { Push(ScopeKind.Block); s.E = Condition(decl); }
        Expect(Tok.Semi);
        if (K != Tok.RParen) s.Step = Statementwise(XExpression);
        Expect(Tok.RParen);
        int loop = _warn && b.Items!.Count <= 1 ? LoopBegins(new Stmt(StmtKind.For, pos) { Init = b, E = s.E == null ? null : Bared(s.E), Step = s.Step == null ? null : Bared(s.Step) }) : -1;
        s.Body = XLoopBody();
        if (loop >= 0 && _warn) LoopEnds(loop);
        _scope = head;
        if (decl.Items!.Count > 0)
        {
            decl.Items.Add(new Stmt(StmtKind.If, pos) { E = XNot(s.E!, pos), Body = new Stmt(StmtKind.Break, pos) });
            decl.Items.Add(s.Body);
            s.E = null;
            s.Body = decl;
        }
        _scope = outer;
        return InBlock(b, s);
    }

    /// <summary>The ':' of a range-for, and whether an init-statement comes first.</summary>
    private int RangeColon(out bool init)
    {
        init = false;
        int q = 0;
        for (int i = _i; ; i++)
        {
            switch (_t[i].Kind)
            {
                case Tok.LParen or Tok.LBrace or Tok.LBracket: i = Matching(i); break;
                case Tok.Semi: if (init) return -1; init = true; break;
                case Tok.Question: q++; break;
                case Tok.Colon: if (q-- == 0) return i; break;
                case Tok.RParen or Tok.Eof: return -1;
            }
        }
    }

    private Var Hidden(CType t, Expr e, Stmt into, int pos, int lives)
    {
        var g = new Given { Form = Tok.Assign, E = e };
        var v = new Var { Name = "range", Ty = Settle(t, g, null, pos), Pos = pos, X = new VarInfo { Owner = _fn } };
        AddLocal(v, g, into, pos, lives, false);
        return v;
    }

    private Stmt RangeFor(Stmt b, int pos)
    {
        // The declaration is read when the element's type is known.
        int decl = _i;
        while (K != Tok.Colon) { if (K is Tok.LParen or Tok.LBrace or Tok.LBracket) SkipBalanced(); else Advance(); }
        Advance();
        int lives = _lives;
        Scope inner = _scope;
        int ranged = _i;
        Expr r = K == Tok.LBrace ? BracedList() : XExpression();
        Expect(Tok.RParen);
        int body = _i;
        if (_warnTokens && PlainNameX(ranged) && ranged + 2 == body && Engine!.On(Warn.IteratorInvalidation)) NoteVectorView(ranged, 0, body, false, false);
        Var range = Hidden(RefTo(AutoTy, true), r, b, pos, lives);
        // All temporaries of the range's expression last as long as the loop.
        KeepAll(b, pos);
        CType rt = range.Ty.Base!;
        Expr first, last;
        lives = _lives;
        if (rt.Kind == TypeKind.Array)
        {
            if (rt.Count < 0 && !rt.IsVla) throw Err(pos, "range-based 'for' on an array of unknown size");
            first = XRvalue(NameVar(range, pos));
            last = Binary(ExprKind.Add, XRvalue(NameVar(range, pos)), rt.IsVla ? Cast(VarRef(rt.VlaCount!, pos), CType.Long) : IntLit(rt.Count, pos, CType.Long), pos);
        }
        else
        {
            if (!IsClass(rt)) throw Err(pos, $"'begin' was not declared in this scope for a range of type '{TypeText(rt)}'");
            Complete(rt);
            int bn = N("begin"), en = N("end");
            if (MemberOf(rt, bn) is { } mb && MemberOf(rt, en) is { } me)
            {
                first = CallExprX(MemberIs(mb, NameVar(range, pos), null, bn, false, pos), [], pos);
                last = CallExprX(MemberIs(me, NameVar(range, pos), null, en, false, pos), [], pos);
            }
            else
            {
                first = CallExprX(new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Name = bn } }, [NameVar(range, pos)], pos);
                last = CallExprX(new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Name = en } }, [NameVar(range, pos)], pos);
            }
        }
        Var it = Hidden(AutoTy, first, b, pos, lives);
        lives = _lives;
        Var stop = Hidden(AutoTy, last, b, pos, lives);
        var s = new Stmt(StmtKind.For, pos)
        {
            E = MakeFullOf(() => Truthy(XBinaryOp("!=", NameVar(it, pos), NameVar(stop, pos), pos), pos)),
            Step = MakeFullOf(() => Discarded(XIncDec(NameVar(it, pos), 1, false, pos))),
        };
        var one = new Stmt(StmtKind.Block, pos) { Items = [] };
        Push(ScopeKind.Block);
        _i = decl;
        Var? plain = null;
        XSpec sp = XSpecifiers();
        lives = _lives;
        Expr elem = XDeref(NameVar(it, pos), pos);
        if (sp.Auto && K is Tok.LBracket or Tok.Amp or Tok.AndAnd && IsBinding())
        {
            CType t = sp.Ty;
            if (K is Tok.Amp or Tok.AndAnd) { t = RefTo(t, K == Tok.AndAnd); Advance(); }
            Expect(Tok.LBracket);
            var names = new List<int>();
            int pack = -1;
            do { if (Accept(Tok.Ellipsis)) pack = names.Count; names.Add(Ident()); } while (Accept(Tok.Comma));
            Expect(Tok.RBracket);
            BindNames(t, names, pack, one, pos, sp, elem);
        }
        else
        {
            var d = new XDecl { A = sp.A };
            Scope at = _scope;
            CType t = XDeclarator(sp.Ty, d);
            _scope = at;
            // The iterators of vector<bool> give bool&, where the standard has a proxy: auto b is one, not a copy.
            if (sp.Auto && !IsRef(t) && elem.Ty.Kind == TypeKind.Bool && (CvOf(elem.Ty) & Quals.Const) == 0 && IsClass(rt) && Info(rt).Tmpl is { Lib: true } lib && _names.Name(lib.Name) == "vector")
                elem = ConstructObj(LibSym("__ftl_bool_ref", pos).Ty!, [elem], pos, true);
            var g = new Given { Form = Tok.Assign, E = elem };
            var v = new Var { Name = _names.Name(d.Name), Pos = d.Pos, Ty = t, Align = d.A.Align, X = new VarInfo { Owner = _fn } };
            v.Ty = Settle(t, g, sp.Ctad, d.Pos);
            if (_warn && !sp.Auto) RangeConverts(v.Ty, elem, decl, ranged - 2);
            AddLocal(v, g, one, d.Pos, lives, false);
            at.Put(d.Name, new Sym { Kind = SK.Var, V = v, User = true });
            plain = v;
        }
        _i = body;
        one.Items!.Add(XLoopBody());
        if (_warn && plain != null) RangeCopy(plain, decl, ranged - 2, _i);
        _scope = inner;
        s.Body = one;
        return InBlock(b, s);
    }

    /// <summary>C++23: every temporary in the declaration just added lives until the end of the block.</summary>
    private void KeepAll(Stmt b, int pos)
    {
        Stmt d = b.Items![^1];
        if (d.E is not { Kind: ExprKind.Full } f) return;
        var l = new List<Expr>();
        Walk(f, x => { if (x.Kind == ExprKind.Live && !x.Post) l.Add(x); });
        b.Items.RemoveAt(b.Items.Count - 1);
        foreach (Expr x in l) Outlive(x, b, pos);
        b.Items.Add(d);
    }

    // ---- return ----

    /// <summary>The local or parameter an expression names, which a return may move from.</summary>
    private Var? Movable(Expr e)
    {
        if (e is { Kind: ExprKind.Var, V: { Global: false } v } && v.X?.Owner == _fn && v.X?.Alias == null && !v.Ty.Volatile) return v;
        if (e is { Kind: ExprKind.Deref, A: { Kind: ExprKind.Var, V: { Global: false } r } } && r.Ty.Kind == TypeKind.RRef && r.X?.Owner == _fn && e.X is { IdExpr: true }) return r;
        return null;
    }

    private static Expr AsRvalue(Expr e) => new(e.Kind, e.Ty, e.Pos) { V = e.V, A = e.A, XVal = true };

    private Stmt ReturnStatement()
    {
        int pos = P;
        if (_state?.Co is { InBody: true }) throw Err(pos, "a 'return' statement is not allowed in a coroutine; did you mean 'co_return'?");
        Advance();
        var s = new Stmt(StmtKind.Return, pos);
        Func f = _fn!;
        FuncInfo x = f.X!;
        int lives = _lives;
        if (K == Tok.Semi)
        {
            Advance();
            if (x.AutoRet && !_state!.Deduced) SetResult(f, CheckAuto(AutoIn(f.Ty.Base!)!, CType.Void, pos));
            if (f.Ty.Base!.Kind != TypeKind.Void && !x.Ctor && !x.Dtor) throw Err(pos, $"return-statement with no value, in function returning '{TypeText(f.Ty.Base)}'");
            return s;
        }
        int from = _i;
        if (_warn) ReturnMove();
        Expr e = InitClause();
        while (K == Tok.Comma) { int cp = P; Advance(); e = XBinaryOp(",", e, XAssignment(), cp); }
        if (_warn) ReturnWarningsX(e, from);
        Expect(Tok.Semi);
        bool paren = e.X is { Paren: true };
        Var? named = Movable(e);
        if (x.AutoRet)
        {
            CType want = x.RetWant ??= f.Ty.Base!;
            CType got = AutoIn(want)!.X!.Decltype && named != null && paren && !IsRef(named.Ty) ? DeduceAuto(want, AsRvalue(e), pos, false) : e.Ty.Kind == TypeKind.Void && e.Kind != ExprKind.Ovl && want.Kind == TypeKind.Auto ? CheckAuto(want, CType.Void, pos) : DeduceAuto(want, e, pos, false);
            SetResult(f, got);
            x.WasAuto = true;
        }
        else if (x.WasAuto)
        {
            CType want = x.RetWant!, got = e.Ty.Kind == TypeKind.Void && e.Kind != ExprKind.Ovl ? CType.Void : DeduceAuto(want, e, pos, false);
            if (!SameType(got, f.Ty.Base!)) throw Err(pos, $"inconsistent deduction for auto return type: '{TypeText(f.Ty.Base!)}' and then '{TypeText(got)}'");
        }
        CType r = f.Ty.Base!;
        if (r.Kind == TypeKind.Void)
        {
            if (e.Kind is ExprKind.List || Settled(e).Ty.Kind != TypeKind.Void) throw Err(pos, "return-statement with a value, in function returning 'void'");
            s.E = Whole(Discarded(e), lives);
            return s;
        }
        if (IsRef(r))
        {
            if (named != null && r.Kind == TypeKind.RRef) e = AsRvalue(e);
            Expr p = PtrValue(Coerce(e, r, pos), pos);
            s.E = Whole(p, lives);
            return s;
        }
        if (IsClass(r))
        {
            Complete(r);
            CType u = r.Unq;
            Var? nrvo = named != null && IsClass(e.Ty) && named.X?.Param != true && !IsRef(named.Ty) && !f.Params.Contains(named) && e.Ty.Struct == r.Struct && !paren && (CvOf(e.Ty) & Quals.Volatile) == 0 ? named : null;
            Expr o = e;
            if (named != null && Implicit(AsRvalue(e), u) is { Ambiguous: false }) o = AsRvalue(e);
            o = Coerce(o, u, pos);
            Expr slot = DerefOf(new Expr(ExprKind.RetSlot, u.Ptr, pos), pos);
            s.E = Whole(ToVoid(o.Kind == ExprKind.Obj ? BuildInto(o, slot, pos) : CopyObj(slot, o, pos), pos), lives);
            _state!.Returns.Add((s, nrvo));
            return s;
        }
        if (named != null && IsClass(e.Ty) && Implicit(AsRvalue(e), r) != null) e = AsRvalue(e);
        s.E = Whole(ParamValue(Coerce(e, r.Unq, pos), r.Unq), lives);
        return s;
    }

    /// <summary>GNU's ({ ... }).</summary>
    private Expr XStatementExpr(int pos)
    {
        if (_fn == null) throw Err(pos, "statement-expressions are not allowed outside functions");
        var outer = _pendingVla;
        var b = new Stmt(StmtKind.Block, pos) { Items = [] };
        Expect(Tok.LBrace);
        Scope old = _scope;
        Push(ScopeKind.Block);
        Expr? value = null;
        int lives = _lives;
        Dictionary<int, int>? labels = _blockLabels;
        while (K != Tok.RBrace)
        {
            if (K == Tok.Eof) throw Err(pos, "this '{' has no '}'");
            value = null;
            if (K is Tok.Semi or Tok.LBrace || (IsName && Peek() == Tok.Colon) || IsStatementWord() || IsDeclaration() || (K == Tok.LBracket && Peek() == Tok.LBracket)) { XItem(b); continue; }
            lives = _lives;
            Expr e = XExpression();
            Expect(Tok.Semi);
            if (K == Tok.RBrace) value = e; else b.Items!.Add(new Stmt(StmtKind.Expr, pos) { E = Whole(Discarded(e), lives) });
        }
        _scope = old;
        _blockLabels = labels;
        Advance();
        _pendingVla = outer;
        if (value == null || value.Ty.Kind == TypeKind.Void)
        {
            if (value != null) b.Items!.Add(new Stmt(StmtKind.Expr, pos) { E = Whole(value, lives) });
            return new Expr(ExprKind.StmtExpr, CType.Void, pos) { Body = b };
        }
        if (value.Kind == ExprKind.Ovl) value = Single(value);
        if (IsClass(value.Ty))
        {
            Expr v = value;
            return MakeObj(v.Ty.Unq, pos, to =>
            {
                Expr o = v.Kind == ExprKind.Obj ? v : ConstructObj(v.Ty.Unq, [v], pos, true);
                b.Items!.Add(new Stmt(StmtKind.Expr, pos) { E = Whole(ToVoid(BuildInto(o, to, pos), pos), lives) });
                return new Expr(ExprKind.StmtExpr, CType.Void, pos) { Body = b };
            });
        }
        value = AsValueOf(XRvalue(value));
        return new Expr(ExprKind.StmtExpr, value.Ty.Unq, pos) { Body = b, A = Whole(value, lives) };
    }

    private bool IsStatementWord() => XKw is Kw.If or Kw.While or Kw.Do or Kw.For or Kw.Break or Kw.Continue or Kw.Return or Kw.Goto or Kw.Switch or Kw.Case or Kw.Default or Kw.Asm or Kw.Try or Kw.StaticAssert or Kw.Using or Kw.Label or Kw.CoReturn;

    // ---- constructors and destructors ----

    private sealed class MemInit { public CType? Base; public Field? F; public Src At; public List<(Sym S, int Cur)>? Packs; public bool Used; }

    /// <summary>At ':' or the body: the initializers as they are written.</summary>
    private List<MemInit> ReadMemInits(CType cls, ClassInfo x)
    {
        var l = new List<MemInit>();
        if (!Accept(Tok.Colon)) return l;
        do
        {
            int start = _i;
            // The end of this one, to see whether '...' follows.
            int e = start;
            while (_t[e].Kind is not (Tok.LParen or Tok.LBrace)) { if (_t[e].Kind == Tok.Lt) e = SkipAngles(e); else e++; }
            int end = Matching(e) + 1;
            if (_t[end].Kind == Tok.Ellipsis)
            {
                List<Sym> packs = PacksIn(start, end) ?? throw Err("no parameter packs to expand in a member initializer");
                Expand(packs, () => { _i = start; MemInit m = One(); m.Packs = [.. packs.Select(p => (p, p.Cur))]; l.Add(m); });
                _i = end;
                Advance();
                continue;
            }
            l.Add(One());
            _i = end - 1;
            Advance();
        } while (Accept(Tok.Comma));
        return l;
        MemInit One()
        {
            int pos = P;
            if (IsName && Peek() is Tok.LParen or Tok.LBrace && x.Scope.Find(_t[_i].Sym) is { Kind: SK.Field or SK.Pack } s) { s = Element(s); Advance(); return new MemInit { F = s.Fld, At = Here }; }
            CType b = ReadName(true) is { } r ? r.Ty ?? (r.CtadOf != null ? BaseOf(x, r.CtadOf) : null) ?? throw Err(pos, $"class '{TypeText(cls)}' does not have any field named '{_names.Name(r.Name)}'") : throw Err(pos, "a member initializer");
            return new MemInit { Base = b.Unq, At = Here };
        }
    }

    private static CType? BaseOf(ClassInfo x, Template t) => x.Bases.Find(b => Info(b.Ty).Tmpl == t)?.Ty;

    private void CtorParts(Func f, FuncInfo x, List<Stmt> to)
    {
        CType cls = Info(x.Cls!).Ty;
        ClassInfo c = Info(cls);
        int pos = f.Pos;
        List<MemInit> l = ReadMemInits(cls, c);
        int body = _i;
        if (_warn && l.Count > 1) ReorderWarnings(c, l);
        Var? complete = NeedsComplete(f) ? CompleteParam(f) : null;
        Expr This() => new(ExprKind.Var, x.This!.Ty, pos) { V = x.This };
        if (l is [{ Base: { } self }] && self.Struct == cls.Struct)
        {
            // Another constructor of the class does it.
            Given g = GivenAt(l[0]);
            int lives = _lives;
            Expr o = DerefOf(This(), pos);
            Expr call = MakeFullOf(() => complete == null ? InitCode(cls, o, g, pos, "")! : Delegate(cls, o, g, complete, pos));
            to.Add(new Stmt(StmtKind.Expr, pos) { E = Whole(ToVoid(call, pos), lives) });
            if (Destroy(o, pos) is { } d)
            {
                if (complete != null && d.Kind == ExprKind.Call && NeedsComplete(Info(cls).Dtor!)) d.Args[1] = VarRef(complete, pos);
                to.Add(new Stmt(StmtKind.Cleanup, pos) { E = d, Lo = 1 });
            }
            _i = body;
            return;
        }
        Parts(f, x, to, l, null);
        foreach (MemInit m in l) if (!m.Used) throw Err(m.At.T![m.At.I].Pos, m.F != null ? $"multiple initializations given for '{_names.Name(m.F.Name)}'" : $"type '{TypeText(m.Base!)}' is not a direct base of '{TypeText(cls)}'");
        _i = body;
    }

    private Expr Delegate(CType cls, Expr o, Given g, Var complete, int pos)
    {
        List<Expr> args = g.Args ?? [.. g.E!.Args];
        Cand? c = Resolve(Info(cls).Ctors, Info(cls).CtorTmpls, args, null, null, pos, new ResolveOptions { Class = cls }, out _) ?? throw Err(pos, "no matching constructor to delegate to");
        Expr e = CtorCall(c.F, o, args, pos, true);
        if (e.Kind == ExprKind.Call && NeedsComplete(c.F)) e.Args[1] = VarRef(complete, pos);
        return e;
    }

    private static Var CompleteParam(Func f)
    {
        FuncInfo x = f.X!;
        if (f.Params.Count > 1 && f.Params[1].Name == ".complete") return f.Params[1];
        var v = new Var { Name = ".complete", Ty = CType.Void.Ptr, Pos = f.Pos, X = new VarInfo { Owner = f } };
        f.Params = [.. f.Params];
        f.Params.Insert(x.This != null ? 1 : 0, v);
        return v;
    }

    private Given GivenAt(MemInit m)
    {
        m.Used = true;
        int save = _i;
        _i = m.At.I;
        if (m.Packs != null) foreach (var (s, cur) in m.Packs) s.Cur = cur;
        try { return ReadInit(); }
        finally { if (m.Packs != null) foreach (var (s, _) in m.Packs) s.Cur = -1; _i = save; }
    }

    /// <summary>Bases, table pointers and members of the object under construction, in order. <paramref name="from"/>: of a copy or move,
    /// what is copied.</summary>
    private void Parts(Func f, FuncInfo x, List<Stmt> to, List<MemInit> l, Expr? from)
    {
        CType cls = Info(x.Cls!).Ty;
        ClassInfo c = Info(cls);
        int pos = f.Pos;
        bool move = x.Synth == Synth.MoveCtor;
        Var? complete = NeedsComplete(f) ? CompleteParam(f) : null;
        Expr self = new(ExprKind.Var, x.This!.Ty, pos) { V = x.This };
        Expr obj = DerefOf(self, pos);
        void Base(BaseInfo b, List<Stmt> into, bool keep)
        {
            MemInit? m = l.Find(q => q.Base != null && !q.Used && (q.Base.Struct == b.Ty.Struct));
            Expr bo = BaseAt(self, b.Ty.Unq, b.Offset, pos);
            Expr? code;
            int lives = _lives;
            _noAbstract++;
            if (from != null)
            {
                Expr src = AsBase(CopyLvalue(from, pos), b.Ty, pos, false);
                src.XVal = move;
                code = CtorCall(SpecialFn(b.Ty, move ? Synth.MoveCtor : Synth.CopyCtor) ?? SpecialFn(b.Ty, Synth.CopyCtor, false) ?? throw Err(pos, $"no way to copy the base '{TypeText(b.Ty)}'"), bo, [src], pos, false);
            }
            else if (x.Synth == Synth.InheritCtor && x.Of!.X!.Cls!.Struct == b.Ty.Struct) code = PassOn(x.Of, bo, f, pos);
            else if (m != null) code = BaseInit(b.Ty.Unq, bo, GivenAt(m), pos);
            else
            {
                Func d = DefaultCtor(b.Ty.Unq) ?? throw Err(pos, $"no matching function for call to '{TypeText(b.Ty.Unq)}::{_names.Name(Info(b.Ty).Name)}()'");
                if (d.X!.Deleted) throw Err(pos, $"use of deleted function '{Pretty(d)}'");
                if (d.X.Access != 0) CheckAccess(b.Ty, d.X.Access, pos, d, cls);
                code = d.X.Synth == Synth.DefaultCtor && Info(b.Ty).TrivialDefault ? null : CtorCall(d, bo, [], pos, false);
            }
            _noAbstract--;
            code = WithTables(code, cls, b, complete, pos);
            if (code != null) into.Add(new Stmt(StmtKind.Expr, pos) { E = Whole(ToVoid(code, pos), lives) });
            if (!keep) return;
            _noAccess++;
            Expr? drop = WithTables(Destroy(bo, pos, false), cls, b, complete, pos);
            _noAccess--;
            if (drop != null) to.Add(new Stmt(StmtKind.Cleanup, pos) { E = b.Virtual ? When(complete!, drop, pos) : drop, Lo = 1 });
        }
        if (c.VBases.Count > 0)
        {
            var v = new Stmt(StmtKind.Block, pos) { Items = [] };
            // Where the virtual bases are, for every part of the object that has some.
            foreach (var (s, off) in Subobjects(cls))
                foreach (BaseInfo b in Info(s).Bases)
                    if (b.Virtual && b.Ptr != null)
                        v.Items!.Add(new Stmt(StmtKind.Expr, pos) { E = new Expr(ExprKind.Assign, CType.Void.Ptr, pos) { A = new Expr(ExprKind.Deref, CType.Void.Ptr, pos) { A = PtrAdd(CopyLvalue(self, pos), off + b.Ptr.Offset, CType.Void.Ptr.Ptr, pos) }, B = PtrAdd(CopyLvalue(self, pos), VOffset(c, b.Ty), CType.Void.Ptr, pos) } });
            to.Add(new Stmt(StmtKind.If, pos) { E = IsWhole(complete!, pos), Body = v });
            // One at a time: when one throws, those before it are destroyed.
            if (!c.Abstract) foreach (BaseInfo b in c.VBases)
            {
                var one = new Stmt(StmtKind.Block, pos) { Items = [] };
                to.Add(new Stmt(StmtKind.If, pos) { E = IsWhole(complete!, pos), Body = one });
                Base(b, one.Items!, true);
            }
        }
        foreach (BaseInfo b in c.Bases) if (!b.Virtual) Base(b, to, true);
        SetTables(cls, self, to, pos, complete);
        if (cls.Struct!.IsUnion && from != null)
        {
            to.Add(new Stmt(StmtKind.Expr, pos) { E = ToVoid(new Expr(ExprKind.Assign, cls.Unq, pos) { A = obj, B = CopyLvalue(from, pos) }, pos) });
            return;
        }
        bool anyUnion = false;
        foreach (Field m in cls.Struct.Fields)
        {
            if (m.X is { IsVptr: true }) continue;
            if (m.Name == 0 && !IsClass(m.Ty)) continue;
            if (m.X!.IsBase) continue;
            Expr place = FieldPlace(obj, m, pos);
            Expr? code = null;
            int lives = _lives;
            MemInit? i = l.Find(q => q.F == m && !q.Used);
            if (from != null) code = CopyMember(m, place, FieldOf(CopyLvalue(from, pos), m, pos), move, pos);
            else if (i != null)
            {
                Given g = GivenAt(i);
                if (_warnOn && IsRef(m.Ty)) ReferenceMember(m, g.Args is [{ } one] ? one : g.E, pos);
                code = MemberCode(m, place, g, pos);
            }
            else if (m.Name == 0 && IsClass(m.Ty))
            {
                // An anonymous union or struct: whichever of its members has an initializer.
                AnonParts(m.Ty, place, l, to, pos);
                continue;
            }
            else if (cls.Struct.IsUnion && (anyUnion || l.Exists(q => q.F != null))) continue;
            else if (m.X.Init.Has)
            {
                Given g = CalledAt(_fn?.X is { Ctor: true, Synth: Synth.None } ? _t[l.Count == 0 ? _i : _i - 1].Pos : c.Pos, () => At(m.X.Init, c.Scope, () => { Expr? old = _this; _this = self; try { return ReadInit(); } finally { _this = old; } }));
                code = MemberCode(m, place, g, pos);
            }
            else if (cls.Struct.IsUnion) continue;
            else
            {
                if (IsRef(m.Ty)) throw Err(pos, $"uninitialized reference member in '{TypeText(m.Ty)} {TypeText(cls)}::{_names.Name(m.Name)}'");
                if ((CvOf(m.Ty) & Quals.Const) != 0 && !IsClass(ElementOf(m.Ty)) && !_lib) throw Err(pos, $"uninitialized const member in '{TypeText(cls)}::{_names.Name(m.Name)}'");
                code = DefaultInit(m.Ty.Unq, place, pos);
            }
            anyUnion = true;
            if (code != null) to.Add(new Stmt(StmtKind.Expr, pos) { E = Whole(ToVoid(code, pos), lives) });
            if (cls.Struct.IsUnion) continue;
            _noAccess++;
            Expr? drop = IsRef(m.Ty) ? null : Destroy(place, pos);
            _noAccess--;
            if (drop != null) to.Add(new Stmt(StmtKind.Cleanup, pos) { E = drop, Lo = 1 });
        }
    }

    private void AnonParts(CType u, Expr obj, List<MemInit> l, List<Stmt> to, int pos)
    {
        bool given = u.Struct!.IsUnion && u.Struct.Fields.Exists(m => l.Exists(q => q.F == m));
        foreach (Field m in u.Struct!.Fields)
        {
            Expr place = FieldPlace(obj, m, pos);
            int lives = _lives;
            MemInit? i = l.Find(q => q.F == m && !q.Used);
            Expr? code = null;
            if (i != null) code = MemberCode(m, place, GivenAt(i), pos);
            else if (m.Name == 0 && IsClass(m.Ty)) { AnonParts(m.Ty, place, l, to, pos); continue; }
            else if (m.X!.Init.Has && !given) { Given g = At(m.X.Init, Info(u).Scope, () => ReadInit(m.Ty)); code = MemberCode(m, place, g, pos); }
            else if (!u.Struct.IsUnion) code = DefaultInit(m.Ty.Unq, place, pos);
            if (code != null) to.Add(new Stmt(StmtKind.Expr, pos) { E = Whole(ToVoid(code, pos), lives) });
        }
    }

    private Expr? MemberCode(Field m, Expr place, in Given g, int pos)
    {
        if (IsRef(m.Ty))
        {
            Expr r = g.E ?? (g.Args is [{ } o] ? o : throw Err(pos, "a reference member takes one initializer"));
            return new Expr(ExprKind.Assign, place.Ty.Unq, pos) { A = place, B = PtrValue(Coerce(r, m.Ty, pos, true), pos) };
        }
        if (g.Args is [] && m.Ty.Kind == TypeKind.Array) return AggregateAt(m.Ty.Unq, place, new Expr(ExprKind.List, ListTy, pos), pos);
        return InitCode(m.Ty.Kind == TypeKind.Array ? m.Ty : m.Ty.Unq, place, g, pos, _names.Name(m.Name));
    }

    /// <summary>A base from constructor arguments; an aggregate one from a list.</summary>
    private Expr BaseInit(CType b, Expr to, in Given g, int pos)
    {
        ClassInfo x = Info(b);
        List<Expr> args = g.Args ?? [.. g.E!.Args];
        if (g.E != null && x.Aggregate && !x.UserCtor && !(args is [{ Kind: not (ExprKind.List or ExprKind.Ovl) } s] && IsClass(s.Ty) && (s.Ty.Struct == b.Struct || DerivedFrom(s.Ty, b)))) return AggregateAt(b, to, g.E, pos);
        if (args.Count == 0 && ZeroesFirst(x)) return ValueInit(b, to, pos, false);
        if (g.E != null)
        {
            Func f = ListCtor(b, g.E, pos, out bool amb, out bool asList) ?? throw Err(pos, $"no matching function for call to '{TypeText(b)}::{_names.Name(x.Name)}({ArgTexts(args)})'");
            _ = amb;
            return CtorCall(f, to, asList ? [g.E] : args, pos, false);
        }
        if (args is [{ Kind: ExprKind.Obj } o] && o.Ty.Struct == b.Struct) { AsTemp(o); args = [Materialize(o)]; }
        return ConstructAt(b, to, args, pos, true, false, false);
    }

    private Expr When(Var flag, Expr then, int pos) => new(ExprKind.Cond, CType.Void, pos) { A = IsWhole(flag, pos), B = ToVoid(then, pos), C = new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) } };

    private Expr CopyMember(Field m, Expr place, Expr src, bool move, int pos)
    {
        if (IsRef(m.Ty)) return new Expr(ExprKind.Assign, place.Ty.Unq, pos) { A = place, B = new Expr(ExprKind.Cast, place.Ty.Unq, pos) { A = src.A } };
        if (m.Ty.Kind == TypeKind.Array) return CopyArray(place, src, pos, move);
        if (IsClass(m.Ty)) { src.XVal = move; return CtorCall(SpecialFn(m.Ty, move && (CvOf(src.Ty) & Quals.Const) == 0 ? Synth.MoveCtor : Synth.CopyCtor, (CvOf(src.Ty) & Quals.Const) != 0 || !move) ?? SpecialFn(m.Ty, Synth.CopyCtor, false) ?? throw Err(pos, $"no way to copy the member '{_names.Name(m.Name)}'"), place, [src], pos, true); }
        return new Expr(ExprKind.Assign, place.Ty.Unq, pos) { A = place, B = src };
    }

    private void DtorParts(FuncInfo x, List<Stmt> to)
    {
        CType cls = Info(x.Cls!).Ty;
        ClassInfo c = Info(cls);
        Func f = c.Dtor!;
        int pos = f.Pos;
        Expr self = new(ExprKind.Var, x.This!.Ty, pos) { V = x.This };
        Var? complete = NeedsComplete(f) ? CompleteParam(f) : null;
        _noAccess++;
        foreach (BaseInfo b in c.VBases) if (WithTables(Destroy(BaseAt(self, b.Ty.Unq, b.Offset, pos), pos, false), cls, b, complete, pos) is { } d) to.Add(new Stmt(StmtKind.Cleanup, pos) { E = When(complete!, d, pos) });
        foreach (BaseInfo b in c.Bases) if (!b.Virtual && WithTables(Destroy(BaseAt(self, b.Ty.Unq, b.Offset, pos), pos, false), cls, b, complete, pos) is { } d) to.Add(new Stmt(StmtKind.Cleanup, pos) { E = d });
        if (!cls.Struct!.IsUnion)
            foreach (Field m in cls.Struct.Fields)
                if (!IsRef(m.Ty) && !(m.Name == 0 && IsClass(m.Ty) && m.Ty.Struct!.IsUnion) && !m.X!.IsVptr && !m.X.IsBase && Destroy(FieldPlace(DerefOf(self, pos), m, pos), pos) is { } d) to.Add(new Stmt(StmtKind.Cleanup, pos) { E = d });
        _noAccess--;
        SetTables(cls, self, to, pos, complete);
    }

    // ---- bodies the compiler makes ----

    /// <summary>A parameter handed on as it is: an object without a copy.</summary>
    private Expr HandOn(Var p, int pos)
    {
        if (IsRef(p.Ty)) return new Expr(ExprKind.Cast, p.Ty.Base!.Ptr, pos) { A = new Expr(ExprKind.Var, p.Ty.Base!.Ptr, pos) { V = p } };
        if (!IsClass(p.Ty)) return p.Ty.IsMemory ? VarRef(p, pos) : new Expr(ExprKind.Cast, p.Ty.Unq, pos) { A = VarRef(p, pos) };
        var v = new Var { Name = "", Ty = p.Ty.Unq, Place = VarRef(p, pos) };
        return new Expr(ExprKind.Obj, p.Ty.Unq, pos) { V = v, B = new Expr(ExprKind.Var, p.Ty.Unq, pos) { V = v }, A = new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) } };
    }

    private Expr PassOn(Func ctor, Expr to, Func f, int pos)
    {
        Refer(ctor);
        var a = new List<Expr> { new(ExprKind.Cast, ctor.X!.This!.Ty.Unq, pos) { A = MakeAddr(CopyLvalue(to, pos), pos) } };
        if (NeedsComplete(ctor)) a.Add(new Expr(ExprKind.Int, CType.Void.Ptr, pos));
        foreach (Var p in f.Params) if (p != f.X!.This && p.Name != ".complete") a.Add(HandOn(p, pos));
        return new Expr(ExprKind.Call, CType.Void, pos) { A = new Expr(ExprKind.FuncRef, CallTyOf(ctor).Ptr, pos) { Fn = ctor }, Args = [.. a], Throws = !IsNoThrow(ctor) };
    }

    private void SynthBody(Func f)
    {
        FuncInfo x = f.X!;
        int pos = f.Pos;
        var b = new Stmt(StmtKind.Block, pos) { Items = [] };
        f.Body = b;
        List<Stmt> to = b.Items!;
        _noAccess++;
        _t = _emptyInit.T!;
        _i = 0;
        Expr This() => new(ExprKind.Var, x.This!.Ty, pos) { V = x.This };
        Expr Param(int k)
        {
            Var p = f.Params[k + (x.This != null ? 1 : 0)];
            return IsRef(p.Ty) ? new Expr(ExprKind.Deref, p.Ty.Base!, pos) { A = new Expr(ExprKind.Var, p.Ty.Base!.Ptr, pos) { V = p } } : VarRef(p, pos);
        }
        void Return(Expr e) => to.Add(new Stmt(StmtKind.Return, pos) { E = e });
        switch (x.Synth)
        {
            case Synth.DefaultCtor or Synth.InheritCtor: Parts(f, x, to, [], null); break;
            case Synth.CopyCtor or Synth.MoveCtor: { Expr src = Param(0); Parts(f, x, to, [], src); break; }
            case Synth.Dtor: DtorParts(x, to); break;
            case Synth.CopyAssign or Synth.MoveAssign:
            {
                CType cls = Info(x.Cls!).Ty;
                ClassInfo c = Info(cls);
                bool move = x.Synth == Synth.MoveAssign;
                Expr from = Param(0);
                if (cls.Struct!.IsUnion) to.Add(new Stmt(StmtKind.Expr, pos) { E = ToVoid(new Expr(ExprKind.Assign, cls.Unq, pos) { A = DerefOf(This(), pos), B = from }, pos) });
                else
                {
                    foreach (BaseInfo q in c.Bases)
                    {
                        Expr s = AsBase(CopyLvalue(from, pos), q.Ty, pos, false), d = AsBase(DerefOf(This(), pos), q.Ty, pos, false);
                        s.XVal = move;
                        Func g = SpecialFn(q.Ty, x.Synth) ?? throw Err(pos, "no assignment for a base");
                        to.Add(new Stmt(StmtKind.Expr, pos) { E = MakeFullOf(() => Discarded(BuildCall(g, d, [s], pos, true))) });
                    }
                    foreach (Field m in cls.Struct.Fields)
                    {
                        if (m.X is { IsVptr: true } or { IsBase: true } || (m.Name == 0 && !IsClass(m.Ty))) continue;
                        Expr s = FieldOf(CopyLvalue(from, pos), m, pos), d = FieldOf(DerefOf(This(), pos), m, pos);
                        to.Add(new Stmt(StmtKind.Expr, pos) { E = MakeFullOf(() => Discarded(AssignPart(d, s, move, pos))) });
                    }
                }
                Return(This());
                break;
            }
            case Synth.Thunk:
            {
                Func g = x.Of!;
                Refer(g);
                CType[] ct = CallTyOf(g).Params;
                var a = new List<Expr> { PtrAdd(This(), x.Adjust, ct[0].Unq, pos) };
                foreach (Var p in f.Params) if (p != x.This) a.Add(HandOn(p, pos));
                PassCall(f, new Expr(ExprKind.FuncRef, CallTyOf(g).Ptr, pos) { Fn = g }, a, g.Ty.Base!, to, !IsNoThrow(g), x.RetAdjust, pos);
                break;
            }
            case Synth.Invoker:
            {
                Func g = x.Of!;
                CType ct = CallTyOf(g);
                Expr table = new(ExprKind.Cast, ct.Ptr.Ptr, pos) { A = VptrOf(This(), x.Cls!, pos) };
                var a = new List<Expr> { This() };
                foreach (Var p in f.Params) if (p != x.This) a.Add(HandOn(p, pos));
                PassCall(f, SlotOf(table, g, ct, pos), a, g.Ty.Base!, to, !IsNoThrow(g), null, pos);
                break;
            }
            case Synth.Body:
            {
                // A virtual destructor's slot.
                CType cls = Info(x.Cls!).Ty;
                Expr free = DeleteCall(cls, new Expr(ExprKind.Cast, CType.Void.Ptr, pos) { A = This() }, false, null, pos);
                Func d = Info(cls).Dtor!;
                if (d.X!.Deleted) break;
                if (Destroying(cls, false))
                {
                    // Its operator delete calls the destructor itself.
                    to.Add(new Stmt(StmtKind.If, pos) { E = new Expr(ExprKind.Ne, CType.Int, pos) { A = VarRef(f.Params[1], pos), B = IntLit(0, pos) }, Body = new Stmt(StmtKind.Expr, pos) { E = free }, Else = new Stmt(StmtKind.Expr, pos) { E = DtorCall(This(), cls, pos, true) } });
                    break;
                }
                Expr destroy = DtorCall(This(), cls, pos, true);
                Expr yes = new(ExprKind.Ne, CType.Int, pos) { A = VarRef(f.Params[1], pos), B = IntLit(0, pos) };
                if (destroy.Throws) to.Add(new Stmt(StmtKind.Cleanup, pos) { E = When(f.Params[1], free, pos), Lo = 1 });
                to.Add(new Stmt(StmtKind.Expr, pos) { E = destroy });
                to.Add(new Stmt(StmtKind.If, pos) { E = yes, Body = new Stmt(StmtKind.Expr, pos) { E = destroy.Throws ? CopyLvalue(free, pos) : free } });
                break;
            }
            case Synth.Compare: CompareBody(f, x, to, This, Param); break;
            default: throw Err(pos, "a body without a kind");
        }
        _noAccess--;
    }

    private void PassCall(Func f, Expr callee, List<Expr> a, CType ret, List<Stmt> to, bool throws, CType? adjust, int pos)
    {
        var s = new Stmt(StmtKind.Return, pos);
        if (ret.Kind == TypeKind.Void) s.E = new Expr(ExprKind.Call, CType.Void, pos) { A = callee, Args = [.. a], Throws = throws };
        else if (IsClass(ret)) s.E = ToVoid(new Expr(ExprKind.Call, ret.Unq, pos) { A = callee, Args = [.. a], Throws = throws, C = DerefOf(new Expr(ExprKind.RetSlot, ret.Unq.Ptr, pos), pos) }, pos);
        else
        {
            CType rt = IsRef(ret) ? ret.Base!.Ptr : ret.Unq;
            s.E = new Expr(ExprKind.Call, rt, pos) { A = callee, Args = [.. a], Throws = throws };
            if (adjust != null) s.E = UpPtr(s.E, adjust.Base!, pos, !IsRef(adjust), false);
        }
        to.Add(s);
    }

    private Expr AssignPart(Expr d, Expr s, bool move, int pos)
    {
        if (IsRef(d.Ty)) throw Err(pos, "assignment of a reference");
        if (d.Ty.Kind == TypeKind.Array)
        {
            CType e = ElementOf(d.Ty);
            if (!IsClass(e) || (move ? Info(e).TrivialMoveAssign : Info(e).TrivialAssign)) return new Expr(ExprKind.Assign, d.Ty.Unq, pos) { A = d, B = s };
            var (s0, p) = Once(new Expr(ExprKind.Cast, e.Ptr, pos) { A = AddrOf(d, pos) });
            var (s1, q) = Once(new Expr(ExprKind.Cast, e.With(CvOf(s.Ty)).Ptr, pos) { A = AddrOf(s, pos) });
            Expr all = ConstructMany(VarRef(p, pos), IntLit(d.Ty.Size / e.Size, pos, CType.Long), 0, pos, o =>
            {
                Expr i = new(ExprKind.Sub, CType.Long, pos) { A = new Expr(ExprKind.Cast, CType.Long, pos) { A = AddrOf(CopyLvalue(o, pos), pos) }, B = new Expr(ExprKind.Cast, CType.Long, pos) { A = VarRef(p, pos) } };
                Expr r = new(ExprKind.Deref, q.Ty.Base!, pos) { A = new Expr(ExprKind.Add, q.Ty, pos) { A = VarRef(q, pos), B = i }, XVal = move };
                return Discarded(XAssign(o, r, pos));
            });
            // Nothing is destroyed when an assignment throws.
            Walk(all.Body, _ => { });
            all.Body!.Items!.RemoveAll(z => z.Kind == StmtKind.Cleanup);
            return new Expr(ExprKind.Comma, CType.Void, pos) { A = new Expr(ExprKind.Comma, CType.Void, pos) { A = s0, B = ToVoid(s1, pos) }, B = all };
        }
        if (IsClass(d.Ty))
        {
            s.XVal = move;
            Func g = SpecialFn(d.Ty, move ? Synth.MoveAssign : Synth.CopyAssign) ?? throw Err(pos, "no assignment for a member");
            return BuildCall(g, d, [s], pos, true);
        }
        return new Expr(ExprKind.Assign, d.Ty.Unq, pos) { A = d, B = s };
    }

    /// <summary>A defaulted comparison: of bases and members in turn.</summary>
    private void CompareBody(Func f, FuncInfo x, List<Stmt> to, Func<Expr> self, Func<int, Expr> param)
    {
        int pos = f.Pos;
        Expr A() => x.This != null ? DerefOf(self(), pos) : param(0);
        Expr B() => param(x.This != null ? 0 : 1);
        CType cls = A().Ty;
        void Ret(Expr e) => to.Add(new Stmt(StmtKind.Return, pos) { E = e });
        void RetObj(Expr e, CType r)
        {
            Expr o = Coerce(e, r.Unq, pos);
            Expr slot = DerefOf(new Expr(ExprKind.RetSlot, r.Unq.Ptr, pos), pos);
            to.Add(new Stmt(StmtKind.Return, pos) { E = Whole(ToVoid(o.Kind == ExprKind.Obj ? BuildInto(o, slot, pos) : CopyObj(slot, o, pos), pos), -1) });
        }
        string op = f.Name["operator".Length..];
        if (op is "!=" or "<" or ">" or "<=" or ">=") { Expr r = op == "!=" ? XNot(XBinaryOp("==", A(), B(), pos), pos) : XBinaryOp(op, XBinaryOp("<=>", A(), B(), pos), new Expr(ExprKind.Int, CType.Int, pos) { X = new ExprInfo { NullLit = true } }, pos); Ret(Whole(Truthy(r, pos), -1)); return; }
        var parts = new List<(Expr L, Expr R)>();
        ClassInfo c = Info(cls);
        foreach (BaseInfo b in c.Bases) parts.Add((AsBase(A(), b.Ty, pos, false), AsBase(B(), b.Ty, pos, false)));
        void Fields(Expr l, Expr r)
        {
            foreach (Field m in l.Ty.Struct!.Fields)
            {
                if (m.X is { IsVptr: true } or { IsBase: true } || (m.Name == 0 && !IsClass(m.Ty))) continue;
                Elements(FieldOf(CopyLvalue(l, pos), m, pos), FieldOf(CopyLvalue(r, pos), m, pos));
            }
        }
        void Elements(Expr l, Expr r)
        {
            if (l.Ty.Kind != TypeKind.Array) { parts.Add((l, r)); return; }
            if (l.Ty.Count > 64) throw Unsupported(pos, "a defaulted comparison of a large array yet (C# port)");
            for (long k = 0; k < l.Ty.Count; k++) Elements(ElementAt(l, l.Ty.Base!, k, pos), ElementAt(r, r.Ty.Base!, k, pos));
        }
        Fields(A(), B());
        if (op == "==")
        {
            foreach (var (l, r) in parts)
                to.Add(new Stmt(StmtKind.If, pos) { E = MakeFullOf(() => XNot(Truthy(XBinaryOp("==", l, r, pos), pos), pos)), Body = new Stmt(StmtKind.Return, pos) { E = IntLit(0, pos, CType.Bool) } });
            Ret(IntLit(1, pos, CType.Bool));
            return;
        }
        // <=>: with 'auto' the common category of all.
        var made = new List<Expr>();
        CType? cat = x.AutoRet ? null : f.Ty.Base;
        foreach (var (l, r) in parts) made.Add(ThreeWay(l, r, cat, pos));
        if (cat == null)
        {
            int rank = 0;
            foreach (Expr e in made) rank = Math.Max(rank, e.Ty.Struct!.Name switch { "strong_ordering" => 0, "weak_ordering" => 1, _ => 2 });
            string n = rank == 0 ? "strong_ordering" : rank == 1 ? "weak_ordering" : "partial_ordering";
            cat = InSpace(_std, N(n))?.Ty ?? throw Err(pos, "'operator<=>' needs <compare>");
            SetResult(f, cat);
        }
        foreach (Expr e in made)
        {
            var b = new Stmt(StmtKind.Block, pos) { Items = [] };
            Var v = Hidden(AutoTy, e, b, pos, -1);
            int at = to.Count;
            var saved = to;
            to = b.Items!;
            RetObj(NameVar(v, pos), cat);
            Stmt ret = to[^1];
            to.RemoveAt(to.Count - 1);
            to = saved;
            b.Items!.Add(new Stmt(StmtKind.If, pos) { E = MakeFullOf(() => Truthy(XBinaryOp("!=", NameVar(v, pos), new Expr(ExprKind.Int, CType.Int, pos) { X = new ExprInfo { NullLit = true } }, pos), pos)), Body = ret });
            to.Add(b);
        }
        CType so = InSpace(_std, N("strong_ordering"))?.Ty ?? throw Err(pos, "'operator<=>' needs <compare>");
        Complete(so);
        RetObj(NameVar(MemberOf(so, N("equal"))!.V!, pos), cat);
    }

    private Expr ThreeWay(Expr l, Expr r, CType? cat, int pos)
    {
        _sfinae++;
        try { return XBinaryOp("<=>", CopyLvalue(l, pos), CopyLvalue(r, pos), pos); }
        catch (CompileError e) when (!e.Fatal && cat != null && IsClass(cat)) { }
        finally { _sfinae--; }
        // With a category given, == and < do.
        Complete(cat!);
        Expr V(string n) => NameVar(MemberOf(cat!, N(n))!.V!, pos);
        string eq = MemberOf(cat!, N("equal")) != null ? "equal" : "equivalent";
        Expr less = Truthy(XBinaryOp("<", CopyLvalue(l, pos), CopyLvalue(r, pos), pos), pos), same = Truthy(XBinaryOp("==", l, r, pos), pos);
        return XCond(same, V(eq), XCond(less, V("less"), V("greater"), pos), pos);
    }

    // ---- try, throw ----

    private void Handlers(Stmt t, bool rethrow)
    {
        int pos = P;
        if (!IsX(Kw.Catch)) throw Err("expected 'catch' after a try block");
        Scope outer = _scope;
        Var p = NewTemp(CType.Void.Ptr, pos);
        // if (it is a T) { ... } else if ... else go on unwinding
        var top = new Stmt(StmtKind.Block, pos) { Items = [] };
        Stmt? tail = null;
        bool all = false, cleans = false;
        while (AcceptX(Kw.Catch))
        {
            int at = P;
            Expect(Tok.LParen);
            Push(ScopeKind.Block);
            var b = new Stmt(StmtKind.Block, at) { Items = [] };
            b.Items!.Add(new Stmt(StmtKind.Cleanup, at) { E = ToVoid(LibCall("__ftl_end_catch", at), at) });
            Expr ti = new(ExprKind.Int, CType.Void.Ptr, at);
            if (Accept(Tok.Ellipsis)) all = true;
            else
            {
                int from = _i;
                XSpec s = XSpecifiers();
                var d = new XDecl { A = s.A };
                Scope here = _scope;
                CType ct = XDeclarator(s.Ty, d);
                _scope = here;
                if (ct.Kind == TypeKind.Array) ct = ct.Base!.Ptr;
                if (ct.Kind == TypeKind.Func) ct = ct.Ptr;
                CType vt = NoRef(ct);
                if (IsClass(vt)) Complete(vt);
                if (_warn && IsClass(ct) && K == Tok.RParen) CatchWarnings(ct, from, d.Name);
                ti = new Expr(ExprKind.Cast, CType.Void.Ptr, at) { A = AddrOfVar(TypeInfoOf(vt.Unq, at), at) };
                var v = new Var { Name = d.Name == 0 ? "" : _names.Name(d.Name), Ty = ct, Pos = at, X = new VarInfo { Owner = _fn } };
                if (d.Name != 0 || IsClass(ct))
                {
                    Expr obj = new(ExprKind.Deref, vt, at) { A = new Expr(ExprKind.Cast, vt.Ptr, at) { A = vt.IsPtr || vt.Kind is TypeKind.NullPtr or TypeKind.MemPtr && false ? AddrOfVar(p, at) : VarRef(p, at) } };
                    // The exception still counts as uncaught while the program's code copies it.
                    bool counts = IsClass(ct) && !Info(ct).TrivialCopy && !_lib;
                    void Flying(int by) { if (counts) b.Items!.Add(new Stmt(StmtKind.Expr, at) { E = ToVoid(IncDec(VarRef(LibVar("__ftl_flying"), at), by, false, at), at) }); }
                    Flying(1);
                    AddLocal(v, new Given { Form = Tok.Assign, E = obj }, b, at, _lives, false);
                    Flying(-1);
                    if (d.Name != 0) _scope.Put(d.Name, new Sym { Kind = SK.Var, V = v, User = true });
                }
            }
            Expect(Tok.RParen);
            _state!.Handlers++;
            b.Items.Add(XBlock());
            _state.Handlers--;
            cleans = all && tail == null && _fn is { X.Lib: true } && KwAt(_i - 3) == Kw.Throw;
            if (rethrow) b.Items.Add(new Stmt(StmtKind.Expr, at) { E = Rethrow(at) });
            _scope = outer;
            var one = new Stmt(StmtKind.If, at) { E = Truth(LibCall("__ftl_catch", at, ti, AddrOfVar(p, at))), Body = b };
            if (tail == null) top.Items!.Add(one); else tail.Else = one;
            tail = one;
            if (all) break;
        }
        tail!.Else = new Stmt(StmtKind.Expr, pos) { E = new Expr(ExprKind.Unwind, CType.Void, pos) };
        t.Else = top;
        (t.Hi, t.Lo) = (all ? 1 : 0, cleans ? 1 : 0);
    }

    private Var LibVar(string name)
    {
        bool lib = _lib;
        _lib = true;
        Var v = InSpace(_std, N(name))?.V ?? throw new CompileError($"error: the library has no '{name}'");
        _lib = lib;
        UseVar(v);
        return v;
    }

    private Expr Rethrow(int pos)
    {
        Expr r = LibCall("__ftl_rethrow", pos);
        return new Expr(ExprKind.Comma, CType.Void, pos) { A = r, B = new Expr(ExprKind.Unwind, CType.Void, pos), X = new ExprInfo { IsThrow = true } };
    }

    /// <summary>The library's 'throw T()' and 'throw T("text")': a call of one function for each T, which is not inlined.</summary>
    private Expr? PlainThrow()
    {
        int k = _i, pos = P;
        while (_t[k].Kind == Tok.Ident && _t[k].Sym >= (int)Kw.CxxCount && _t[k + 1].Kind == Tok.ColonColon) k += 2;
        if (_t[k].Kind != Tok.Ident || _t[k].Sym < (int)Kw.CxxCount || _t[k + 1].Kind != Tok.LParen) return null;
        bool text = _t[k + 2].Kind == Tok.Str;
        if (_t[k + (text ? 3 : 2)].Kind != Tok.RParen || _t[k + (text ? 4 : 3)].Kind is not (Tok.Semi or Tok.RParen)) return null;
        int from = _i;
        CType t = XSpecifiers(typeOnly: true).Ty;
        if (!IsClass(t)) { _i = from; return null; }
        List<Expr> args = ArgsOf();
        Expr call = CallExprX(new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Tmpls = LibSym("__ftl_raise", pos).Tmpls, Targs = [TArg.Of(t)], NoAdl = true, Name = N("__ftl_raise") } }, args, pos);
        return new Expr(ExprKind.Comma, CType.Void, pos) { A = ToVoid(call, pos), B = new Expr(ExprKind.Unwind, CType.Void, pos), X = new ExprInfo { IsThrow = true } };
    }

    private Expr ThrowExpr()
    {
        int pos = P;
        Advance();
        if (K is Tok.Semi or Tok.RParen or Tok.Comma or Tok.Colon or Tok.RBrace) return Rethrow(pos);
        if (_fn is { X.Lib: true } && PlainThrow() is { } raise) return raise;
        Expr e = XAssignment();
        if (e.Kind == ExprKind.Ovl) e = Single(e);
        CType t = Decayed(e.Ty);
        if (IsClass(t)) { Complete(t); if (Info(t).Abstract) throw Err(pos, $"cannot throw an object of the abstract type '{TypeText(t)}'"); }
        else if (t.Kind == TypeKind.Void) throw Err(pos, "expression of type 'void' thrown");
        if (Movable(e) != null && IsClass(t) && Implicit(AsRvalue(e), t) != null) e = AsRvalue(e);
        var (set, p) = Once(LibCall("__ftl_exc_alloc", pos, SizeOf(t, pos)));
        Expr obj = new(ExprKind.Deref, t, pos) { A = new Expr(ExprKind.Cast, t.Ptr, pos) { A = VarRef(p, pos) } };
        Expr make;
        if (IsClass(t)) { Expr o = Coerce(e, t, pos); make = ToVoid(o.Kind == ExprKind.Obj ? BuildInto(o, obj, pos) : CopyObj(obj, o, pos), pos); }
        else make = ToVoid(new Expr(ExprKind.Assign, t, pos) { A = obj, B = ParamValue(XRvalue(e), t) }, pos);
        if (MayThrow(make)) make = new Expr(ExprKind.Guard, CType.Void, pos) { A = make, B = ToVoid(LibCall("__ftl_exc_free", pos, VarRef(p, pos)), pos) };
        Expr dtor = new(ExprKind.Int, CType.Void.Ptr, pos);         // called with (object, 1): some take 'complete'
        if (IsClass(t) && !Info(t).TrivialDtor)
        {
            Func d = Info(t).Dtor!;
            Expr dl = Destroy(obj, pos)!;       // checks that it may be used
            _ = dl;
            dtor = new Expr(ExprKind.Cast, CType.Void.Ptr, pos) { A = FuncPtr(d, pos) };
        }
        Expr go = LibCall("__ftl_throw", pos, VarRef(p, pos), new Expr(ExprKind.Cast, CType.Void.Ptr, pos) { A = AddrOfVar(TypeInfoOf(t, pos), pos) }, dtor);
        Expr r = new(ExprKind.Comma, CType.Void, pos) { A = ToVoid(set, pos), B = new Expr(ExprKind.Comma, CType.Void, pos) { A = make, B = new Expr(ExprKind.Comma, CType.Void, pos) { A = ToVoid(go, pos), B = new Expr(ExprKind.Unwind, CType.Void, pos) } } };
        r.X = new ExprInfo { IsThrow = true };
        return r;
    }
}
