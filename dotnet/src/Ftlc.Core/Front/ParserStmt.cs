using Ftlc.Support;

namespace Ftlc.Front;

public sealed partial class Parser
{
    private readonly Dictionary<int, LabelDef> _labels = [];
    private readonly Stack<Stmt> _switches = new();
    private readonly Stack<CType> _switchTypes = new();
    private int _loops;

    private LabelDef LabelNamed(int name, int pos)
    {
        if (!_labels.TryGetValue(name, out LabelDef? l)) _labels[name] = l = new LabelDef { Name = _names.Name(name), Pos = pos };
        return l;
    }

    /// <summary>At the '{' of a body.</summary>
    private void FunctionBody(Func f, List<Stmt>? sizes = null)
    {
        _fn = f;
        if (f.Name == "main" && !f.Runtime) _prog.Main = f;
        _labels.Clear();
        _switches.Clear();
        _switchTypes.Clear();
        _loops = 0;
        _pendingVla = null;
        CType ret = f.Ty.Base!;
        if (ret.Kind != TypeKind.Void && !ret.IsComplete) throw Err(f.Pos, $"'{f.Name}' returns the incomplete type '{ret}'");
        Enter();
        _paramDepth = Depth;
        _vlaScope = null;
        _gotos.Clear();
        _labelScopes.Clear();
        _switchScopes.Clear();
        foreach (Var p in f.Params)
        {
            if (!p.Ty.IsComplete) throw Err(p.Pos, $"parameter '{p.Name}' has incomplete type '{p.Ty}'");
            if (p.Name.Length > 0) Bind(_names.Intern(p.Name), new Symbol { Kind = SymKind.Var, V = p });
        }
        if (f.Ty.Variadic) f.VaPtr = new Var { Name = ".va", Ty = CType.Char.Ptr, Pos = f.Pos };
        f.Body = new Stmt(StmtKind.Block, P) { Items = [] };     // so that a recursive reference sees a body
        if (sizes != null)
            foreach (Stmt s in sizes) { f.Locals.Add(s.E!.A!.V!); f.Body.Items!.Add(s); }
        for (int k = 0; k < f.Params.Count; k++)
        {
            Var p = f.Params[k];
            if (p.Ty.Kind != TypeKind.Float || f.Ty.Params[k].Kind != TypeKind.Double) continue;
            var d = new Var { Name = "", Ty = CType.Double, Pos = p.Pos };
            f.Params[k] = d;
            f.Locals.Add(p);
            f.Body.Items!.Add(new Stmt(StmtKind.Decl, p.Pos) { V = p, E = Cast(VarRef(d, p.Pos), CType.Float) });
        }
        int open = _i;
        if (_warn) BeginFunctionWarnings();
        f.Body.Items!.Add(Block());
        f.End = PosOf(_i - 1);
        if (_warn) FunctionWarnings(f, open);
        Leave();
        foreach (LabelDef l in _labels.Values) if (!l.Defined) Soft(Err(l.Pos, $"label '{l.Name}' used but not defined"));
        CheckJumps();
        _paramDepth = -1;
        _fn = null;
    }

    private Stmt? _block;       // the innermost, while it is parsed

    private Stmt Block()
    {
        var b = new Stmt(StmtKind.Block, P) { Items = [] };
        Expect(Tok.LBrace);
        Enter();
        Stmt? outer = _block;
        _block = b;
        VlaScope? vla = _vlaScope;
        while (K != Tok.RBrace)
        {
            if (K == Tok.Eof) throw Err(b.Pos, "this '{' has no '}'");
            int at = _i;
            if (Recovers) GuardedItem(b);
            else BlockItem(b);
            if (_warn) UnreachableAfter(at);
        }
        _block = outer;
        _vlaScope = vla;
        Leave();
        Advance();
        return b;
    }

    private void BlockItem(Stmt b)
    {
        if (IsKw(Kw.StaticAssert)) { StaticAssert(); return; }
        if (IsKw(Kw.Label))
        {
            Advance();
            do Ident(); while (Accept(Tok.Comma));
            Expect(Tok.Semi);
            return;
        }
        bool label = K == Tok.Ident && Peek() == Tok.Colon;
        bool attributeOnly = K == Tok.LBracket || IsKw(Kw.Attribute);
        if (attributeOnly)
        {
            var a = new Attrs();
            int at = _i;
            Attributes(ref a);
            if (Accept(Tok.Semi)) return;
            if (StartsType() && Peek() != Tok.Colon) _i = at;
        }
        if (!label && StartsType()) LocalDecl(b);
        else b.Items!.Add(Statement());
    }

    private void FlushVla(Stmt b)
    {
        if (_pendingVla == null) return;
        b.Items!.AddRange(_pendingVla);
        _pendingVla = null;
    }

    private void LocalDecl(Stmt b)
    {
        _pendingVla = null;
        Spec s = Specifiers();
        FlushVla(b);
        if (Accept(Tok.Semi)) return;
        do
        {
            var d = new Declared { A = s.A };
            CType t = Declarator(s.Ty, ref d);
            FlushVla(b);
            if (d.Name == 0) throw Err("expected a name in the declaration");
            AsmLabel(ref d);
            Attributes(ref d.A);
            t = TypeAttributes(t, ref d.A, d.Pos);
            FlushVla(b);
            string name = _names.Name(d.Name);
            if (!s.Typedef && !s.Extern && t.Kind != TypeKind.Func) CheckNew(d.Name, d.Pos);
            if (s.Typedef) { DeclareTypedef(ref d, t); continue; }
            if (t.Kind == TypeKind.Func)
            {
                if (K == Tok.LBrace) throw Unsupported(d.Pos, "nested functions (C# port)");
                LocalFunction(d, s, t);
                continue;
            }
            if (s.Extern)
            {
                Symbol? old = Lookup(d.Name);
                Var? g = old is { Kind: SymKind.Var, V.Global: true } ? old.V : null;
                if (g == null && !_externVars.TryGetValue(d.Label ?? name, out g))
                {
                    g = AddGlobal(new Var { Name = name, Ty = t, Pos = d.Pos, Global = true, Tls = s.Tls, Runtime = _runtime, Label = d.Label, Weak = d.A.Weak, Unit = _unit });
                    if (!_runtime) _externVars[d.Label ?? name] = g;
                }
                Bind(d.Name, new Symbol { Kind = SymKind.Var, V = g });
                continue;
            }
            Var v;
            if (s.Static || s.Tls)
            {
                v = NewStatic(name, t, d.Pos);
                v.Tls = s.Tls;
                v.Align = d.A.Align;
                Bind(d.Name, new Symbol { Kind = SymKind.Var, V = v });
                if (Accept(Tok.Assign))
                {
                    if (AtLoad) Load(v, s.AutoType);
                    else if (s.AutoType) { Expr e = Rvalue(Assignment()); v.Ty = e.Ty; StaticInit(v, [new InitItem(0, e.Ty, null, e)]); }
                    else StaticInitializer(v);
                    if (s.Constexpr) RememberConstant(d.Name, v);
                }
                else if (!t.IsComplete) throw Err(d.Pos, $"variable has incomplete type '{t}'");
                if (_warn && !s.Constexpr) NoteLocal(v, d, true);
                continue;
            }
            if (s.AutoType)
            {
                Expect(Tok.Assign);
                CType loaded = CType.Int;
                Expr e = AtLoad ? LoadCopy(name, ref loaded, true, d.Pos) : Rvalue(Assignment());
                v = new Var { Name = name, Ty = e.Ty.Unq.With(s.Ty.Q), Pos = d.Pos, Align = d.A.Align };
                _fn!.Locals.Add(v);
                Bind(d.Name, new Symbol { Kind = SymKind.Var, V = v });
                var ds = new Stmt(StmtKind.Decl, d.Pos) { V = v, E = Rvalue(e) };
                if (d.A.Cleanup is { } ac) AddCleanup(b, ds, ac);
                b.Items!.Add(ds);
                continue;
            }
            v = new Var { Name = name, Ty = t, Pos = d.Pos, Align = d.A.Align, Label = d.Label };
            _fn!.Locals.Add(v);
            Bind(d.Name, new Symbol { Kind = SymKind.Var, V = v });
            var st = new Stmt(StmtKind.Decl, d.Pos) { V = v };
            if (d.A.Cleanup is { } cf) AddCleanup(b, st, cf);
            if (t.IsVla)
            {
                _vlaScope = new VlaScope(v, _vlaScope);
                b.HasVla = true;
                _fn.UsesVla = true;
                st.E = SizeOf(t, d.Pos);
                if (K == Tok.Assign)
                {
                    if (Peek() != Tok.LBrace || Peek(2) != Tok.RBrace) throw Err(d.Pos, "a variable-length array cannot be initialized");
                    Advance(); Advance(); Advance();
                    st.Lo = 1;      // zeroed
                }
            }
            else if (Accept(Tok.Assign))
            {
                if (AtLoad)
                {
                    st.E = LoadCopy(name, ref t, false, d.Pos);
                    v.Ty = t;
                }
                else if (t.Kind is TypeKind.Array or TypeKind.Struct || (t.IsVector && K == Tok.LBrace))
                {
                    var items = new List<InitItem>();
                    long n = Initializer(t, items);
                    if (t.Kind == TypeKind.Array && t.Count < 0) v.Ty = t = CType.ArrayOf(t.Base!, n);
                    st.E = items is [{ Offset: 0, Value.Ty.Kind: TypeKind.Struct } one] && CType.Same(one.Value.Ty, t) ? one.Value
                        : new Expr(ExprKind.Init, t, d.Pos) { Items = items };
                }
                else
                {
                    var items = new List<InitItem>();
                    Initializer(t, items);
                    st.E = items[0].Value;
                    if (Checks != 0) AtStore(st.E, d.Pos);
                    if (s.Constexpr && t.IsInteger && !t.Is128 && TryConstInt(st.E, out long cv))
                        Bind(d.Name, new Symbol { Kind = SymKind.EnumConst, Value = cv, Ty = t.Unq });
                }
            }
            if (!t.IsComplete) throw Err(d.Pos, $"variable has incomplete type '{t}'");
            b.Items!.Add(st);
            if (_warn) NoteLocal(v, d, st.E != null);
        } while (Accept(Tok.Comma));
        Expect(Tok.Semi);
    }

    /// <summary>f(&amp;v) when the block is left, however it is.</summary>
    private void AddCleanup(Stmt block, Stmt decl, Func f)
    {
        decl.Cleanup = MakeCall(FuncPtr(f, decl.Pos), [Rvalue(MakeAddr(VarRef(decl.V!, decl.Pos), decl.Pos))], decl.Pos);
        block.HasVla = true;
        _fn!.UsesVla = _fn.HasCleanup = true;
    }

    private void LocalFunction(in Declared d, in Spec s, CType t)
    {
        string name = _names.Name(d.Name);
        if (Lookup(d.Name) is { Kind: SymKind.Func } o) { Bind(d.Name, new Symbol { Kind = SymKind.Func, F = o.F }); return; }
        string link = d.Label ?? name;
        if (!_externFuncs.TryGetValue(link, out Func? f))
        {
            f = new Func { Name = name, Ty = t, Pos = d.Pos, Runtime = _runtime, Label = d.Label, Unit = _unit };
            _prog.Funcs.Add(f);
            _externFuncs[link] = f;
            if (RuntimeNamed(link) is { } r) UseFallback(f, r);
        }
        FunctionAttributes(f, d);
        Bind(d.Name, new Symbol { Kind = SymKind.Func, F = f });
    }

    private Stmt Statement()
    {
        int pos = P;
        if (K == Tok.LBracket) { var a = new Attrs(); Attributes(ref a); }
        if (K == Tok.LBrace) return Block();
        if (Accept(Tok.Semi)) return new Stmt(StmtKind.Empty, pos);
        if (K == Tok.Ident && Peek() == Tok.Colon && _t[_i].Sym >= (int)Kw.Count)
        {
            LabelDef l = LabelNamed(Ident(), pos);
            if (l.Defined) throw Err(pos, $"duplicate label '{l.Name}'");
            l.Defined = true;
            _labelScopes[l] = _vlaScope;
            Advance();
            var a = new Attrs();
            Attributes(ref a);
            return new Stmt(StmtKind.Label, pos) { Label = l, Body = Labelled() };
        }
        switch (CurKw)
        {
            case Kw.Attribute:
            {
                var a = new Attrs();
                Attributes(ref a);
                return Statement();
            }
            case Kw.If:
            {
                Advance();
                if (_warn) AssignInCondition();
                Expect(Tok.LParen);
                int c0 = _i, e0 = 0;
                Expr c = Truth(Expression());
                int c1 = _i, b0 = _i + 1;
                Expect(Tok.RParen);
                // What a constant condition rules out is still parsed, but needs nothing; a label in it can still be reached.
                bool dead = c.Kind == ExprKind.Int && !HasLabel(_i);
                var s = new Stmt(StmtKind.If, pos) { E = c };
                if (dead && c.I == 0) _unevaluated++;
                s.Body = Statement();
                if (dead && c.I == 0) { _unevaluated--; s.Body = new Stmt(StmtKind.Empty, pos); }
                int b1 = _i;
                if (AcceptKw(Kw.Else))
                {
                    e0 = _i;
                    dead = c.Kind == ExprKind.Int && c.I != 0 && !HasLabel(_i);
                    if (dead) _unevaluated++;
                    s.Else = Statement();
                    if (dead) { _unevaluated--; s.Else = null; }
                }
                if (_warn) IfWarnings(s, c, c0, c1, b0, b1, e0, _i);
                return s;
            }
            case Kw.While:
            {
                Advance();
                if (_warn) AssignInCondition();
                Expect(Tok.LParen);
                Expr c = Truth(Expression());
                Expect(Tok.RParen);
                return new Stmt(StmtKind.While, pos) { E = c, Body = LoopBody() };
            }
            case Kw.Do:
            {
                Advance();
                Stmt body = LoopBody();
                if (!AcceptKw(Kw.While)) throw Err("expected 'while' after the body of 'do'");
                if (_warn) AssignInCondition();
                Expect(Tok.LParen);
                Expr c = Truth(Expression());
                Expect(Tok.RParen);
                Expect(Tok.Semi);
                return new Stmt(StmtKind.DoWhile, pos) { E = c, Body = body };
            }
            case Kw.For:
            {
                Advance();
                Expect(Tok.LParen);
                Enter();
                var s = new Stmt(StmtKind.For, pos);
                if (StartsType())
                {
                    var init = new Stmt(StmtKind.Block, pos) { Items = [] };
                    LocalDecl(init);
                    s.Init = init;
                }
                else if (!Accept(Tok.Semi))
                {
                    s.Init = new Stmt(StmtKind.Expr, pos) { E = Rvalue(Expression()) };
                    Expect(Tok.Semi);
                }
                if (!Accept(Tok.Semi)) { s.E = Truth(Expression()); Expect(Tok.Semi); }
                if (K != Tok.RParen) s.Step = Rvalue(Expression());
                Expect(Tok.RParen);
                int loop = _warn ? LoopBegins(s) : 0;
                s.Body = LoopBody();
                if (_warn) LoopEnds(loop);
                Leave();
                return s;
            }
            case Kw.Break:
                if (_loops == 0 && _switches.Count == 0) throw Err("break statement not within loop or switch");
                Advance();
                Expect(Tok.Semi);
                return new Stmt(StmtKind.Break, pos);
            case Kw.Continue:
                if (_loops == 0) throw Err("continue statement not within a loop");
                Advance();
                Expect(Tok.Semi);
                return new Stmt(StmtKind.Continue, pos);
            case Kw.Return:
            {
                Advance();
                var s = new Stmt(StmtKind.Return, pos);
                CType ret = _fn!.Ty.Base!;
                if (K != Tok.Semi)
                {
                    int from = _i;
                    Expr e = Expression();
                    if (_warn) ReturnWarnings(e, from);
                    if (ret.Kind == TypeKind.Void)
                    {
                        if (Rvalue(e).Ty.Kind != TypeKind.Void && !_runtime) throw Err(pos, "a void function returns a value");
                        s.E = Rvalue(e);
                    }
                    else s.E = ConvertAssign(e, ret, e.Pos);
                }
                else if (ret.Kind != TypeKind.Void && !_runtime) throw Err(pos, "'return' without a value in a function that returns one");
                Expect(Tok.Semi);
                return s;
            }
            case Kw.Goto:
                Advance();
                if (Accept(Tok.Star))
                {
                    Expr e = Cast(Rvalue(Expression()), CType.Void.Ptr);
                    Expect(Tok.Semi);
                    return new Stmt(StmtKind.GotoPtr, pos) { E = e };
                }
                else
                {
                    LabelDef l = LabelNamed(Ident(), pos);
                    Expect(Tok.Semi);
                    _gotos.Add((l, _vlaScope, pos));
                    return new Stmt(StmtKind.Goto, pos) { Label = l };
                }
            case Kw.Switch:
            {
                Advance();
                Expect(Tok.LParen);
                int c0 = _i;
                Expr e = Rvalue(Expression());
                CType type = e.Ty;
                e = Promote(e);
                int c1 = _i;
                if (!e.Ty.IsInteger || e.Ty.Is128) throw Err(pos, "switch quantity is not an integer");
                Expect(Tok.RParen);
                var s = new Stmt(StmtKind.Switch, pos) { E = e, Cases = [] };
                _switches.Push(s);
                _switchTypes.Push(e.Ty.Unq);
                _switchScopes.Push(_vlaScope);
                s.Body = Statement();
                _switches.Pop();
                _switchTypes.Pop();
                _switchScopes.Pop();
                if (_warn) SwitchWarnings(s, type, c0, c1);
                return s;
            }
            case Kw.Case:
            {
                int at = _i;
                if (_switches.Count == 0) throw Err("'case' label not within a switch statement");
                CheckCase(pos);
                Advance();
                CType t = _switchTypes.Peek();
                long lo = Wrap(ConstInt(), t), hi = lo;
                if (Accept(Tok.Ellipsis)) hi = Wrap(ConstInt(), t);
                Expect(Tok.Colon);
                var s = new Stmt(StmtKind.Case, pos) { Lo = lo, Hi = hi };
                if (_warn) _caseTokens[s] = (at, _i - 1);
                bool u = t.IsUnsigned;
                if (u ? (ulong)hi >= (ulong)lo : hi >= lo)
                {
                    foreach (Stmt o in _switches.Peek().Cases!)
                        if (o.Kind == StmtKind.Case && (u ? (ulong)o.Lo <= (ulong)hi && (ulong)o.Hi >= (ulong)lo : o.Lo <= hi && o.Hi >= lo)) Soft(Err(pos, "duplicate case value").Second(o.Pos, 0, "previously used here"));
                    _switches.Peek().Cases!.Add(s);
                }
                s.Body = Labelled();
                return s;
            }
            case Kw.Default:
            {
                if (_switches.Count == 0) throw Err("'default' label not within a switch statement");
                CheckCase(pos);
                Advance();
                Expect(Tok.Colon);
                var s = new Stmt(StmtKind.Default, pos);
                if (_warn) _caseTokens[s] = (_i - 2, _i - 1);
                if (_switches.Peek().Cases!.Any(c => c.Kind == StmtKind.Default)) throw Err(pos, "multiple default labels in one switch");
                _switches.Peek().Cases!.Add(s);
                s.Body = Labelled();
                return s;
            }
            case Kw.Asm: return AsmStatement();
        }
        int first = _i;
        Expr x = Expression();
        if (_warn && K == Tok.Semi) Discarded(x, first);
        Expect(Tok.Semi);
        // Of a struct or volatile the value is still read.
        return new Stmt(StmtKind.Expr, pos) { E = Rvalue(x) };
    }

    /// <summary>What a label is on: in C23 it may be a declaration, or the end of the block.</summary>
    private Stmt Labelled()
    {
        if (K == Tok.RBrace) return new Stmt(StmtKind.Empty, P);
        if (IsKw(Kw.Attribute))
        {
            var a = new Attrs();
            int at = _i;
            Attributes(ref a);
            if (Accept(Tok.Semi)) return new Stmt(StmtKind.Empty, P);
            _i = at;
        }
        if (!(K == Tok.Ident && Peek() == Tok.Colon) && StartsType())
        {
            var b = new Stmt(StmtKind.Block, P) { Items = [] };
            LocalDecl(b);
            // It declares for the block around it.
            if (b.HasVla && _block != null) { _block.HasVla = true; b.HasVla = false; }
            return b;
        }
        return Statement();
    }

    private Stmt LoopBody()
    {
        _loops++;
        Stmt s = Statement();
        _loops--;
        return s;
    }

    /// <summary>Whether the statement at token <paramref name="i"/> may contain a label (or case).</summary>
    private bool HasLabel(int i)
    {
        // To the end of the statement: a ';' or '}' at depth 0, if-else chains taken as a whole by being pessimistic.
        for (int depth = 0; ; i++)
        {
            Token t = _t[i];
            if (t.Kind == Tok.Eof) return true;
            if (t.Kind is Tok.LBrace or Tok.LParen or Tok.LBracket) depth++;
            else if (t.Kind is Tok.RBrace or Tok.RParen or Tok.RBracket) { depth--; if (depth == 0 && t.Kind == Tok.RBrace) return false; }
            else if (t.Kind == Tok.Semi && depth == 0) return false;
            else if (t.Kind == Tok.Ident && (t.Sym is (int)Kw.Case or (int)Kw.Default || (t.Sym >= (int)Kw.Count && _t[i + 1].Kind == Tok.Colon))) return true;
            if (depth < 0) return true;
        }
    }

    private Stmt AsmStatement()
    {
        int pos = P;
        Advance();
        while (AcceptKw(Kw.Volatile) || AcceptKw(Kw.Inline) || AcceptKw(Kw.Goto)) { }
        Expect(Tok.LParen);
        Expr s = StringLiteral();
        string text = System.Text.Encoding.UTF8.GetString(s.V!.Data.AsSpan(0, s.V.Data!.Length - 1)).Trim();
        var outs = new List<Expr>();
        var ins = new List<Expr>();
        var cons = new List<string>();
        for (int part = 0; K is Tok.Colon or Tok.ColonColon; part++)
        {
            if (K == Tok.ColonColon) part++;
            Advance();
            if (K is Tok.Colon or Tok.ColonColon or Tok.RParen) continue;
            do
            {
                if (part >= 2) { if (K == Tok.Str) StringLiteral(); else Ident(); continue; }
                if (Accept(Tok.LBracket)) { Ident(); Expect(Tok.RBracket); }
                Expr c = StringLiteral();
                cons.Add(System.Text.Encoding.UTF8.GetString(c.V!.Data.AsSpan(0, c.V.Data!.Length - 1)));
                Expect(Tok.LParen);
                Expr e = Expression();
                Expect(Tok.RParen);
                (part == 0 ? outs : ins).Add(part == 0 || (cons[^1] == "m" && text.Length > 0) ? e : Rvalue(e));
            } while (Accept(Tok.Comma));
        }
        Expect(Tok.RParen);
        Expect(Tok.Semi);
        if (text.Length == 0)
        {
            // An empty template: a barrier; what goes in must be computed, what comes out is what was there (a "+r")
            // or the input tied to it.
            foreach (Expr o in outs) MakeAddrOfAny(o);
            for (int k = 0; k < outs.Count; k++)
            {
                if (cons[k].StartsWith('+') || cons[k].Contains('m')) continue;
                int tied = cons.FindIndex(outs.Count, c => c == k.ToString());
                if (tied < 0) throw Unsupported(pos, "this inline asm (C# port)");
                outs[k] = MakeAssign(outs[k], ins[tied - outs.Count], pos);
            }
            return new Stmt(StmtKind.Asm, pos) { E = new Expr(ExprKind.Builtin, CType.Void, pos) { Name = "asm_barrier", Args = [.. outs, .. ins] } };
        }
        // cpuid that saves rbx itself, and inputs tied to an output's register.
        if (text is "xchg{q}\t{%%}rbx, %q1; cpuid; xchg{q}\t{%%}rbx, %q1" && cons.IndexOf("=&r") is >= 0 and var saved && saved < outs.Count) (text, cons[saved]) = ("cpuid", "=b");
        if (text == "cpuid")
            for (int k = outs.Count; k < cons.Count; k++) if (int.TryParse(cons[k], out int n) && n < outs.Count) cons[k] = cons[n].TrimStart('=', '+', '&');
        Expr In(string c, CType t)
        {
            int k = cons.FindIndex(outs.Count, x => x == c);
            return k < 0 ? throw Unsupported(pos, "this inline asm (C# port)") : Cast(ins[k - outs.Count], t);
        }
        Expr? Out(string c) => cons.FindIndex(0, outs.Count, x => x == c) is var k and >= 0 ? outs[k] : null;
        Expr Raw(int kind, Expr a, Expr b, Expr c) => new(ExprKind.Builtin, CType.Long, pos) { Name = "asm_op", I = kind, Args = [a, b, c] };
        Expr FloatState(int op, Expr p) => Raw(AsmKind.Fenv | op << 8, IntLit(0, pos, CType.Long), p, IntLit(0, pos, CType.Long));
        var body = new Stmt(StmtKind.Block, pos) { Items = [] };
        void Do(Expr e) => body.Items!.Add(new Stmt(StmtKind.Expr, pos) { E = e });
        void Set(Expr? to, Expr v) { if (to != null) Do(MakeAssign(to, Cast(v, to.Ty.Unq), pos)); }
        Expr Hi(Var v) => Binary(ExprKind.Shr, Cast(VarRef(v, pos), CType.ULong), IntLit(32, pos), pos);
        switch (text)
        {
            case "divq %4":
            {
                var (s0, u0) = Once(In("a", CType.ULong));
                var (s1, u1) = Once(In("d", CType.ULong));
                var (s2, v) = Once(In("r", CType.ULong));
                Do(s0); Do(s1); Do(s2);
                var (sq, q) = Once(Raw(AsmKind.DivQ, Cast(VarRef(u0, pos), CType.Long), Cast(VarRef(u1, pos), CType.Long), Cast(VarRef(v, pos), CType.Long)));
                Do(sq);
                Set(Out("=a"), VarRef(q, pos));
                Set(Out("=d"), Binary(ExprKind.Sub, VarRef(u0, pos), Binary(ExprKind.Mul, VarRef(q, pos), VarRef(v, pos), pos), pos));
                break;
            }
            case "cpuid":
            {
                var (s0, a) = Once(In("a", CType.UInt));
                var (s1, c) = Once(In("c", CType.UInt));
                Do(s0); Do(s1);
                var (s2, ab) = Once(Raw(AsmKind.CpuidAB, Cast(VarRef(a, pos), CType.Long), Cast(VarRef(c, pos), CType.Long), IntLit(0, pos, CType.Long)));
                var (s3, cd) = Once(Raw(AsmKind.CpuidCD, Cast(VarRef(a, pos), CType.Long), Cast(VarRef(c, pos), CType.Long), IntLit(0, pos, CType.Long)));
                Do(s2); Do(s3);
                Set(Out("=a"), VarRef(ab, pos)); Set(Out("=b"), Hi(ab)); Set(Out("=c"), VarRef(cd, pos)); Set(Out("=d"), Hi(cd));
                break;
            }
            case "xgetbv":
            {
                var (s0, x) = Once(Raw(AsmKind.Xgetbv, IntLit(0, pos, CType.Long), IntLit(0, pos, CType.Long), IntLit(0, pos, CType.Long)));
                Do(s0);
                Set(Out("=a"), VarRef(x, pos)); Set(Out("=d"), Hi(x));
                break;
            }
            // Without the arguments that need variables in named registers.
            case "syscall" when Target.Current.Os == Os.Linux && ins.Count is >= 1 and <= 4:
            {
                string[] regs = ["a", "D", "S", "d"];
                if (outs.Count == 1 && cons[0] == "=a" && cons.IndexOf("0") is var tie and > 0) cons[tie] = "a";
                if (outs.Count > 0 && Out("=a") == null) throw Unsupported(pos, "this inline asm (C# port)");
                Expr call = Special("syscall", CType.Long, pos, [.. regs.Take(ins.Count).Select(r => In(r, CType.Long))]);
                Do(outs.Count == 0 ? call : MakeAssign(outs[0], Cast(call, outs[0].Ty.Unq), pos));
                break;
            }
            case "fninit": Do(FloatState(8, IntLit(0, pos, CType.Long))); break;
            case "stmxcsr %0" or "ldmxcsr %0" or "fnstcw %0" or "fldcw %0" when outs.Count + ins.Count == 1 && cons[0].EndsWith('m'):
                Do(FloatState(text[0] == 's' ? 0 : text[0] == 'l' ? 1 : text[1] == 'n' ? 2 : 3, Cast(MakeAddr(outs.Count > 0 ? outs[0] : ins[0], pos), CType.Long)));
                break;
            case "pcmpistri %3, %2, %1" or "pcmpistrm %3, %2, %1" or "pcmpestri %5, %4, %3" or "pcmpestrm %5, %4, %3":
            {
                bool lengths = text[4] == 'e';
                int k = lengths ? 2 : 0;
                if (ins.Count != k + 3 || !TryConstInt(ins[k + 2], out long imm)) throw Unsupported(pos, "a string compare whose control is not an integer constant");
                int want = cons[0] switch { "=c" => 0, "=Yz" => 1, "=@cca" => 0x97, "=@ccc" => 0x92, "=@cco" => 0x90, "=@ccs" => 0x98, "=@ccz" => 0x94, _ => throw Unsupported(pos, "this inline asm (C# port)") };
                Var r = NewTemp(want == 1 ? outs[0].Ty.Unq : CType.Int, pos);
                Expr At(Expr e) => e.IsLvalue ? MakeAddr(e, pos) : throw Unsupported(pos, "this inline asm (C# port)");
                Do(new Expr(ExprKind.Builtin, CType.Void, pos) { Name = "vstr", I = imm & 255 | (long)(uint)want << 8,
                    Args = [MakeAddr(VarRef(r, pos), pos), At(ins[k]), At(ins[k + 1]), .. lengths ? (Expr[])[Cast(ins[0], CType.Int), Cast(ins[1], CType.Int)] : []] });
                Do(MakeAssign(outs[0], Cast(VarRef(r, pos), outs[0].Ty.Unq), pos));
                break;
            }
            // An error where it is reached: headers have functions with such asm that nobody calls.
            default: Do(new Expr(ExprKind.Builtin, CType.Void, pos) { Name = "asm_unknown", Args = [] }); break;
        }
        return body;
    }

    private void MakeAddrOfAny(Expr o)
    {
        for (Expr b = o; ; b = b.A!)
        {
            if (b.V != null) b.V.AddrTaken = true;
            if (b.Kind != ExprKind.Member) break;
        }
    }
}

/// <summary>Instructions with fixed registers, by FTLC's numbers (<c>AsmOp</c>); the last is the port's own.</summary>
public static class AsmKind
{
    public const int Syscall = 0, CpuidAB = 1, CpuidCD = 2, Xgetbv = 3, Rdtsc = 4, Pause = 5, Mfence = 6, Lfence = 7, Sfence = 8,
        FrameAddr = 9, Barrier = 10, AtomicLoad = 11, AtomicStore = 12, Xchg = 13, Xadd = 14, Cas = 15, And = 16, Or = 17, Xor = 18,
        ThreadPtr = 19, ReturnAddr = 20, X87 = 21, Fenv = 22, Nand = 23, Cas16 = 26, Trap = 30, DivQ = 40;
}
