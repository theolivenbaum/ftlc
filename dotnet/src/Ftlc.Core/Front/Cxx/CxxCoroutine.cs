using Ftlc.Support;

namespace Ftlc.Front;

// Coroutines. The function becomes two: the ramp, which has its name, makes the frame with the promise and copies of the
// parameters and runs the coroutine for the first time; the actor, whose body is the program's, is called through the frame
// each time that it goes on. Their code around the program's is text in coroutine.hpp, read in the coroutine's scope.
// IR/Coroutines.cs cuts the actor at its suspensions.
public sealed partial class Parser
{
    /// <summary>What is being read of a coroutine.</summary>
    private sealed class CoState
    {
        public required CType P;                    // the promise type
        public required Func Actor;
        public Var? H;                              // in the actor: its parameter, the frame
        public Expr? Promise;
        public Src Body;
        public Scope? Params;
        public bool InBody;                         // where 'return' is an error
        public Expr? Mark;                          // stands for the program's body in the text around it
        public Stmt? Code;
    }

    /// <summary>A variable-length array of a coroutine: its elements are on the heap, and an object that a scope's end
    /// destroys holds them.</summary>
    private void HeapVla(Var v, bool zero, Stmt into, int pos)
    {
        CType holder = LibSym("__ftl_co_vla", pos).Ty!;
        var h = new Var { Name = "vla#", Ty = holder, Pos = pos, X = new VarInfo { Owner = _fn } };
        int align = Math.Max(16, Math.Max(v.Align, v.Ty.Align));
        AddLocal(h, new Given { Form = Tok.LParen, Args = [SizeOf(v.Ty, pos), CastTo(IntLit(align, pos), CType.ULong, pos), CastTo(IntLit(zero ? 1 : 0, pos), CType.Bool, pos)] }, into, pos, _lives, false);
        Expr p = Descend(NameVar(h, pos), holder.Struct!.Fields[0], pos)!;
        v.X!.Alias = DerefOf(CastTo(XRvalue(p), v.Ty.Ptr, pos), pos);
    }

    private const int CoBegun = 23;                 // the offset of __ftl_coro::begun

    /// <summary>Whether the body at '{' or 'try' has a co_await, co_yield or co_return of its own, not only of lambdas and
    /// local classes in it.</summary>
    private bool IsCoroutine(int i)
    {
        while (_t[i].Kind != Tok.LBrace) { if (_t[i].Kind == Tok.Eof) return false; i = _t[i].Kind is Tok.LParen or Tok.LBracket ? Matching(i) + 1 : i + 1; }
        int end = Matching(i), k = i;
        while (KwAt(end + 1) == Kw.Catch && _t[end + 2].Kind == Tok.LParen) end = Matching(Matching(end + 2) + 1);
        while (k < end && !IsCoWord(k)) k++;
        for (; i < end && k < end; i++)
        {
            if (IsCoWord(i)) return true;
            if (_t[i].Kind == Tok.LBracket && _t[i + 1].Kind != Tok.LBracket && MayBeginLambda(i))
            {
                int save = _i;
                _i = Matching(i) + 1;
                if (K is Tok.LParen or Tok.LBrace or Tok.Lt or Tok.Arrow or Tok.Ident or Tok.LBracket) i = Matching(LambdaBody());
                _i = save;
            }
            else if (KwAt(i) is Kw.Struct or Kw.Class or Kw.Union)
            {
                int j = i + 1;
                bool bases = false;
                while (_t[j].Kind is Tok.Ident or Tok.ColonColon or Tok.Colon or Tok.LBracket || bases && _t[j].Kind is Tok.Lt or Tok.Gt or Tok.Comma or Tok.LParen or Tok.Num)
                {
                    bases |= _t[j].Kind == Tok.Colon;
                    j = _t[j].Kind is Tok.LParen or Tok.LBracket ? Matching(j) + 1 : j + 1;
                }
                if (_t[j].Kind == Tok.LBrace) i = Matching(j);
            }
        }
        return false;
    }

    private bool IsCoWord(int i) => KwAt(i) is Kw.CoAwait or Kw.CoYield or Kw.CoReturn && KwAt(i - 1) != Kw.Operator;

    private bool MayBeginLambda(int i) => _t[i - 1].Kind == Tok.Ident
        ? KwAt(i - 1) is Kw.Return or Kw.CoAwait or Kw.CoYield or Kw.CoReturn or Kw.Else or Kw.Do or Kw.Case or Kw.Throw
        : _t[i - 1].Kind is not (Tok.RParen or Tok.RBracket or Tok.Str or Tok.Num) && !(_t[i - 1].Kind is Tok.Amp or Tok.AndAnd && KwAt(i - 2) == Kw.Auto);

    private Sym LibSym(string name, int pos)
    {
        bool lib = _lib;
        _lib = true;
        Sym? s = InSpace(_std, N(name));
        _lib = lib;
        return s ?? throw Err(pos, $"the library has no '{name}'");
    }

    private Expr LibTemplateCall(string name, int pos, params List<Expr> args) =>
        CallExprX(new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Tmpls = LibSym(name, pos).Tmpls, NoAdl = true, Name = N(name) } }, args, pos);

    private Expr CallMember(Expr o, string name, List<Expr> args, int pos)
    {
        Complete(o.Ty);
        Sym s = MemberOf(o.Ty, N(name)) ?? throw Err(pos, $"no member named '{name}' in '{TypeText(o.Ty.Unq)}'");
        return CallExprX(MemberIs(s, CopyLvalue(o, pos), null, N(name), false, pos), args, pos);
    }

    private void CoroutineBody(Func f, Stmt into, bool tried)
    {
        FuncInfo x = f.X!;
        int pos = f.Pos;
        var user = new Src(_t, tried ? _i - 1 : _i);
        if (x.Ctor || x.Dtor) throw Err(pos, $"a {(x.Ctor ? "constructor" : "destructor")} cannot be a coroutine");
        if (f.Name == "main" && x.Scope.Space.Root && x.Cls == null) throw Err(pos, "'main' cannot be a coroutine");
        if (x.AutoRet) throw Err(pos, "a coroutine cannot have a deduced return type");
        if (x.Consteval) throw Err(pos, "a consteval function cannot be a coroutine");
        if (InSpace(_std, N("coroutine_traits")) == null) throw Err(pos, "coroutines require a traits template; cannot find 'std::coroutine_traits' (is <coroutine> included?)");
        CType ret = f.Ty.Base!;

        // The promise type.
        var of = new List<TArg> { TArg.Of(ret) };
        foreach (Var p in f.Params) of.Add(TArg.Of(p == x.This ? RefTo(p.Ty.Base!, f.Ty.X?.FnRef == 2) : p.Ty.Kind is TypeKind.Ref or TypeKind.RRef ? p.Ty : p.Ty.Unq));
        CType promise = InstClass(LibSym("__ftl_co_promise", pos).T!, [.. of], pos).Unq;
        if (!IsClass(promise)) throw Err(pos, $"the promise type '{TypeText(promise)}' of a coroutine must be a class");
        Complete(promise);

        // A class of the parameters' copies, and where it is in the frame.
        CType head = LibSym("__ftl_coro", pos).Ty!;
        Complete(head);
        CType copies = NewClass(0, _scope, false);
        copies.Struct!.Name = "<parameters>";
        ClassInfo cx = Info(copies);
        var aligns = new List<(int, bool)>();
        foreach (Var p in f.Params)
        {
            if (IsClass(p.Ty)) Complete(p.Ty);
            copies.Struct.Fields.Add(new Field { Name = N(".p" + aligns.Count), Ty = p == x.This ? p.Ty.Unq : p.Ty, X = new FieldInfo { Pos = pos } });
            aligns.Add((p.Align, false));
        }
        cx.Completing = true;
        LayoutClass(copies, cx, aligns, new Attrs());
        cx.Laid = copies.Struct.Complete = true;
        cx.Completing = false;
        DeclareSpecials(copies);
        static long Up(long n, long a) => (n + a - 1) / a * a;
        long at = Up(head.Size, promise.Align), params_ = Up(at + promise.Size, copies.Align);

        // The actor: the program's body, in which the parameters are those in the frame.
        var h = new Var { Name = "__h", Ty = head.Ptr, Pos = pos, X = new VarInfo { Owner = f, Param = true } };
        var actor = new Func
        {
            Name = f.Name + ".resume", Ty = FnType(CType.Int, [head.Ptr], false, 0, 0, false), Pos = pos, End = _t[Matching(_i)].Pos, Static = true, Params = [h],
            X = new FuncInfo { Scope = x.Scope, NoThrowKnown = true, Name = x.Name, Actor = true, Of = f },
        };
        Expr InFrame(long off, CType t) => DerefOf(PtrAdd(new Expr(ExprKind.Var, head.Ptr, pos) { V = h }, off, t.Ptr, pos), pos);
        actor.X.InFrame = [.. f.Params.Select((p, k) => (p, params_ + copies.Struct.Fields[k].Offset))];
        var clone = new Dictionary<Var, Var>();
        for (int k = 0; k < f.Params.Count; k++)
        {
            Var p = f.Params[k];
            clone[p] = new Var
            {
                Name = p.Name, Ty = p.Ty, Pos = p.Pos, AddrTaken = true, Place = FieldPlace(InFrame(params_, copies), copies.Struct.Fields[k], pos),
                X = new VarInfo { Owner = f, Param = true, Declared = p.X?.Declared },
            };
        }
        Var Copy(Var v) => clone.TryGetValue(v, out Var? c) ? c : v;
        Scope outer = x.ParamScope!, inner = new(outer.Kind, outer.Parent) { Fn = outer.Fn, Cls = outer.Cls, Used = outer.Used };
        if (outer.Map != null)
            foreach (var (name, s) in outer.Map)
                if (s.Kind == SK.Var && s.V != null) inner.Put(name, new Sym { Kind = SK.Var, V = Copy(s.V), User = s.User });
                else if (s.VElems != null) inner.Put(name, new Sym { Kind = SK.Pack, VElems = [.. s.VElems.Select(Copy)], User = s.User });
                else (inner.Map ??= [])[name] = s;
        FnState state = _state!;
        var co = new CoState { P = promise, Actor = actor, H = h, Promise = InFrame(at, promise), Body = user, Params = inner };
        List<Var> ps = f.Params;
        Var? self = x.This;
        Expr? this_ = _this;
        Spot spot = Save();
        try
        {
            f.Params = [.. ps.Select(Copy)];
            if (self != null) { x.This = Copy(self); _this = new Expr(ExprKind.Var, self.Ty, pos) { V = x.This }; }
            if (x.Cls != null && Info(x.Cls).Lambda) EnterLambda(f);
            _state = new FnState { F = f, Co = co };
            Scope names = Names(inner);
            names.Put(N("__h"), new Sym { Kind = SK.Var, V = h, User = true });
            names.Put(N("__p"), new Sym { Kind = SK.Var, V = new Var { Name = "__p", Ty = promise, X = new VarInfo { Owner = f, Alias = co.Promise } }, User = true });
            actor.Body = new Stmt(StmtKind.Block, pos) { Items = [] };
            Text("__ftl_co_actor_text", names, actor.Body);
            PutBody(actor.Body, co);
            actor.Body.Items.Add(new Stmt(StmtKind.Return, pos) { E = IntLit(2, pos) });
            foreach (LabelDef l in _state.Labels.Values) if (!l.Defined) throw Err(l.Pos, $"label '{l.Name}' used but not defined");
            if (f.UsesAlloca) throw Unsupported(pos, "alloca in a coroutine");
        }
        finally
        {
            Restore(spot);
            f.Params = ps;
            x.This = self;
            _this = this_;
            _state = state;
        }
        (actor.Locals, f.Locals) = (f.Locals, []);
        (actor.AddrLabels, f.AddrLabels) = (f.AddrLabels, []);
        foreach (LabelDef l in actor.AddrLabels) l.Owner = actor;
        (actor.CallsSetjmp, actor.HasLabelAddr, actor.HasCleanup) = (f.CallsSetjmp, f.HasLabelAddr, f.HasCleanup);
        f.CallsSetjmp = f.HasLabelAddr = f.HasCleanup = false;
        _prog.Funcs.Add(actor);

        // The ramp.
        state.Co = new CoState { P = promise, Actor = actor };
        state.TopBlock = into;
        Scope own = Names(outer);
        var obj = self == null ? null : new Var { Name = "this", Ty = self.Ty.Base!, X = new VarInfo { Owner = f, Alias = DerefOf(new Expr(ExprKind.Var, self.Ty, pos) { V = self }, pos) } };
        own.Put(N("__L"), new Sym { Kind = SK.Type, Ty = copies, User = true });
        own.Put(N("__T"), new Sym { Kind = SK.Pack, Elems = [.. copies.Struct.Fields.Select(q => TArg.Of(q.Ty))], User = true });
        own.Put(N("__i"), new Sym { Kind = SK.Pack, VElems = [.. ps], User = true });
        own.Put(N("__a"), new Sym { Kind = SK.Pack, VElems = [.. ps.Select(p => p == self ? obj! : p)], User = true });
        _scope = own;
        Expr made = Unevaluated(() => Settled(CallMember(Probe(promise, true), "get_return_object", [], pos)));
        if (made.Ty.Kind == TypeKind.Void && ret.Kind != TypeKind.Void && !IsClass(ret)) throw Err(pos, $"cannot initialize a return object of type '{TypeText(ret)}' with an rvalue of type 'void'");
        bool same = IsClass(ret) && SameType(made.Ty.Unq, ret.Unq) && !IsGl(made);
        string tail = ret.Kind == TypeKind.Void ? "void" : made.Ty.Kind == TypeKind.Void ? "none" : !same ? "other" : Ability(ret.Unq, Synth.MoveCtor).Ok || Ability(ret.Unq, Synth.CopyCtor).Ok ? "same" : "fixed";
        Text("__ftl_co_ramp_text", own, into, () =>
        {
            // The copies that the promise's constructor gets, once the frame is there.
            Var fr = Find(N("__f"))!.V!;
            Expr Place(Field q) => FieldPlace(DerefOf(PtrAdd(new Expr(ExprKind.Var, fr.Ty, pos) { V = fr }, params_, copies.Ptr, pos), pos), q, pos);
            own.Put(N("__c"), new Sym { Kind = SK.Pack, User = true, VElems = [.. ps.Select((p, k) => p == self ? obj! : new Var { Name = p.Name, Ty = p.Ty, AddrTaken = true, Place = Place(copies.Struct.Fields[k]), X = new VarInfo { Owner = f, Param = true } })] });
        });
        _scope = _coScope!;
        Text("__ftl_co_ramp_" + tail, _coScope!, into);
        state.Co = null;

        Scope Names(Scope parent)
        {
            var s = new Scope(ScopeKind.Template, parent) { Used = [_std] };
            s.Put(N("__P"), new Sym { Kind = SK.Type, Ty = promise, User = true });
            s.Put(N("__R"), new Sym { Kind = SK.Type, Ty = ret, User = true });
            return s;
        }
    }

    private Scope? _coScope;

    /// <summary>Reads the body of a function of the library as code of this one, and adds it to <paramref name="into"/>.</summary>
    private void Text(string name, Scope scope, Stmt into, Action? atPromise = null)
    {
        Src s = LibSym(name, 0).Tmpls![0].Decl;
        int i = s.I;
        while (s.T![i].Kind != Tok.LBrace) i++;
        Spot p = Save();
        try
        {
            GoTo(new Src(s.T, i + 1), scope);
            _noGt = false;
            Push(ScopeKind.Block);
            while (K != Tok.RBrace)
            {
                XItem(into);
                if (atPromise != null && _scope.Find(N("__g")) != null) { atPromise(); atPromise = null; }
            }
            _coScope = _scope;
        }
        finally { Restore(p); }
    }

    /// <summary>Puts the program's body where the text has its mark.</summary>
    private static bool PutBody(Stmt? s, CoState co)
    {
        if (s == null) return false;
        if (s.Kind == StmtKind.Expr && ReferenceEquals(s.E, co.Mark)) { (s.Kind, s.E, s.Items) = (StmtKind.Block, null, [co.Code!]); return true; }
        if (s.Items != null) foreach (Stmt x in s.Items) if (PutBody(x, co)) return true;
        return PutBody(s.Body, co) || PutBody(s.Else, co);
    }

    /// <summary>What the texts in coroutine.hpp ask for.</summary>
    private Expr CoBuiltin(string n, int pos)
    {
        CoState co = _state?.Co ?? throw Err(pos, "only the library's coroutines use this");
        Advance();
        if (n is "co_initial" or "co_final") { Expect(Tok.LParen); Expr a = XExpression(); Expect(Tok.RParen); return Await(a, n == "co_initial", _fn!.Pos); }
        List<Expr> args = ArgsOf();
        if (n == "co_actor") return FuncPtr(co.Actor, pos);
        if (n == "co_size") return new Expr(ExprKind.Builtin, CType.ULong, pos) { Name = n, Args = [XRvalue(args[0])], Fn = co.Actor };
        int lives = _lives;
        co.InBody = true;
        co.Code = At(co.Body, co.Params!, () =>
        {
            if (!AcceptX(Kw.Try)) return XBlock(true);
            var t = new Stmt(StmtKind.Try, P) { Body = XBlock(true) };
            Handlers(t, false);
            return t;
        });
        co.InBody = false;
        _lives = lives;
        return co.Mark = new Expr(ExprKind.Int, CType.Void, pos);
    }

    // ---- the expressions ----

    private CoState InCoroutine(string word, int pos)
    {
        if (_state?.Co is not { H: not null } co) throw Err(pos, $"'{word}' cannot be used outside a function");
        if (_state.Handlers > 0 && word != "co_return") throw Err(pos, $"'{word}' expressions are not permitted in handlers");
        return co;
    }

    private Expr CoAwait()
    {
        int pos = P;
        CoState co = InCoroutine("co_await", pos);
        Advance();
        Expr a = XCastExpr();
        if (a.Kind == ExprKind.Ovl) a = Single(a);
        if (MemberOf(co.P, N("await_transform")) != null) a = CallMember(co.Promise!, "await_transform", [a], pos);
        return Await(a, false, pos);
    }

    private Expr CoYield()
    {
        int pos = P;
        CoState co = InCoroutine("co_yield", pos);
        Advance();
        return Await(CallMember(co.Promise!, "yield_value", [InitClause()], pos), false, pos);
    }

    private Stmt CoReturn()
    {
        int pos = P;
        CoState co = InCoroutine("co_return", pos);
        Advance();
        var b = new Stmt(StmtKind.Block, pos) { Items = [] };
        int lives = _lives;
        Expr r;
        if (K == Tok.Semi) r = CallMember(co.Promise!, "return_void", [], pos);
        else
        {
            Expr e = InitClause();
            while (K == Tok.Comma) { int cp = P; Advance(); e = XBinaryOp(",", e, XAssignment(), cp); }
            if (e.Kind is not (ExprKind.List or ExprKind.Ovl) && e.Ty.Kind == TypeKind.Void)
                r = new Expr(ExprKind.Comma, CType.Void, pos) { A = Discarded(e), B = Discarded(CallMember(co.Promise!, "return_void", [], pos)) };
            else
            {
                Expr? moved = null;
                if (Movable(e) != null)
                {
                    // A local variable is first taken as an rvalue.
                    _sfinae++;
                    try { moved = CallMember(co.Promise!, "return_value", [AsRvalue(e)], pos); }
                    catch (CompileError x) when (!x.Fatal) { }
                    finally { _sfinae--; }
                    if (moved != null) moved = CallMember(co.Promise!, "return_value", [AsRvalue(e)], pos);
                }
                r = moved ?? CallMember(co.Promise!, "return_value", [e], pos);
            }
        }
        Expect(Tok.Semi);
        b.Items!.Add(new Stmt(StmtKind.Expr, pos) { E = Whole(Discarded(r), lives) });
        b.Items.Add(new Stmt(StmtKind.Goto, pos) { Label = XLabel(N("__ftl_co_end"), pos) });
        return b;
    }

    /// <summary>co_await of what is an awaitable by now. The initial one also notes that the body begins.</summary>
    private Expr Await(Expr a, bool initial, int pos)
    {
        CoState co = _state!.Co!;
        if (a.Kind == ExprKind.List) throw Err(pos, "expected an expression before '{'");
        if (UserOp("co_await", [a], pos) is { } u) a = u;
        if (!IsClass(a.Ty)) throw Err(pos, $"awaitable type '{TypeText(a.Ty)}' is not a structure");
        Complete(a.Ty);
        Expr h() => new(ExprKind.Var, co.H!.Ty, pos) { V = co.H };
        Expr begun() => new(ExprKind.Assign, CType.Char, pos) { A = DerefOf(PtrAdd(h(), CoBegun, CType.Char.Ptr, pos), pos), B = IntLit(1, pos, CType.Char) };
        Expr suspend(int code) => new(ExprKind.Builtin, CType.Void, pos) { Name = "co_suspend", Args = [h(), IntLit(code, pos)], Throws = true };
        Expr both(Expr one, Expr two) => new(ExprKind.Comma, CType.Void, pos) { A = ToVoid(one, pos), B = ToVoid(two, pos) };

        // The library's own two need no questions.
        if (InSpace(_std, N("suspend_always"))?.Ty?.Struct == a.Ty.Struct || InSpace(_std, N("suspend_never"))?.Ty?.Struct == a.Ty.Struct)
        {
            Expr e = Discarded(a);
            if (a.Ty.Struct!.Name == "suspend_always") e = both(e, suspend(0));
            return initial ? both(e, begun()) : e;
        }
        Expr? first = null;
        if (a.Kind == ExprKind.Obj || HasEffects(a) || !IsGl(a))
        {
            var (set, p) = Once(AddrOf(a, pos));
            first = ToVoid(set, pos);
            a = DerefOf(VarRef(p, pos), pos);
        }
        else if (a.XVal) { a = CopyLvalue(a, pos); a.XVal = false; }
        Expr w() => CopyLvalue(a, pos);
        Expr ready = Truthy(CallMember(a, "await_ready", [], pos), pos);
        if (MemberOf(a.Ty, N("await_suspend")) == null) throw Err(pos, $"no member named 'await_suspend' in '{TypeText(a.Ty.Unq)}'");
        Expr stop = both(LibTemplateCall("__ftl_co_want", pos, h(), CopyLvalue(co.Promise!, pos), w()), suspend(1));
        Expr go = new(ExprKind.Cond, CType.Void, pos) { A = ready, B = new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) }, C = stop };
        if (first != null) go = both(first, go);
        if (initial) go = both(go, begun());
        return Before(go, CallMember(a, "await_resume", [], pos));
    }
}
