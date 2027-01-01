using System.Text;
using Ftlc.Support;

namespace Ftlc.Front;

// The grammar of expressions, and the built-in operators.
public sealed partial class Parser
{
    private Expr XExpression()
    {
        Expr e = XAssignment();
        while (K == Tok.Comma)
        {
            int pos = P;
            Advance();
            e = XBinaryOp(",", e, XAssignment(), pos);
        }
        return e;
    }

    private Expr XAssignment()
    {
        if (IsX(Kw.Throw)) return ThrowExpr();
        if (IsX(Kw.CoYield)) return CoYield();
        int l0 = _i;
        Expr l = XConditional();
        int pos = P, at = _i;
        string? op = AssignText();
        if (op == null) return l;
        Expr r = K == Tok.LBrace ? BracedList() : XAssignment();
        if (_warn && r.Kind is not (ExprKind.List or ExprKind.Ovl) && l.Kind != ExprKind.Ovl)
        {
            if (op == "=") { if (Warns(Warn.SelfAssign)) SelfAssign(l, r, l0, at); }
            else if (op is "<<" or ">>" && l.Ty.IsInteger) ShiftCount(OpKind(op), l, r, at);
        }
        return op == "=" ? XAssign(l, r, pos) : XCompound(op, l, r, pos);
    }

    /// <summary>The assignment operator at hand, which is read.</summary>
    private string? AssignText()
    {
        string? op = K switch
        {
            Tok.Assign => "=", Tok.PlusEq => "+", Tok.MinusEq => "-", Tok.StarEq => "*", Tok.SlashEq => "/", Tok.PercentEq => "%", Tok.AmpEq => "&",
            Tok.PipeEq => "|", Tok.CaretEq => "^", Tok.ShlEq => "<<", _ => null,
        };
        if (op != null) { Advance(); return op; }
        if (K == Tok.Gt && !_noGt && Peek() == Tok.Ge && (_t[_i + 1].Flags & TokFlags.Glued) != 0) { Advance(); Advance(); return ">>"; }
        return null;
    }

    private Expr XConditional()
    {
        Expr c = XBinary(1);
        if (K != Tok.Question) return c;
        int pos = P;
        Advance();
        bool nogt = _noGt;
        _noGt = false;
        if (Accept(Tok.Colon))
        {
            _noGt = nogt;
            c = XRvalue(c);
            if (c.Kind == ExprKind.Int) return XCond(Truthy(c, pos), c, XAssignment(), pos);
            var (set, v) = Once(c);
            return Before(set, XCond(Truthy(VarRef(v, pos), pos), VarRef(v, pos), XAssignment(), pos));
        }
        if (c.Kind is not (ExprKind.Ovl or ExprKind.List) && c.Ty.IsVector)
        {
            Expr x = XRvalue(XExpression());
            Expect(Tok.Colon);
            _noGt = nogt;
            return VectorSelect(XRvalue(c), x, XRvalue(XAssignment()), pos);
        }
        c = Truthy(c, pos);
        // What a constant condition rules out needs nothing that it names.
        bool dead = c.Kind == ExprKind.Int;
        if (dead && c.I == 0) _unevaluated++;
        int a0 = _i;
        Expr a;
        try { a = XExpression(); } finally { if (dead && c.I == 0) _unevaluated--; }
        int a1 = _i;
        Expect(Tok.Colon);
        _noGt = nogt;
        if (dead && c.I != 0) _unevaluated++;
        Expr b;
        try { b = XAssignment(); } finally { if (dead && c.I != 0) _unevaluated--; }
        if (_warn && Warns(Warn.DuplicatedBranches)) SameBranches(a0, a1, a1 + 1, _i, true);
        return XCond(c, a, b, pos);
    }

    // ---- binary operators ----

    private int XPrecedence(out string op, out int tokens)
    {
        tokens = 1;
        op = "";
        switch (K)
        {
            case Tok.OrOr: op = "||"; return 1;
            case Tok.AndAnd: op = "&&"; return 2;
            case Tok.Pipe: op = "|"; return 3;
            case Tok.Caret: op = "^"; return 4;
            case Tok.Amp: op = "&"; return 5;
            case Tok.EqEq: op = "=="; return 6;
            case Tok.Ne: op = "!="; return 6;
            case Tok.Lt: op = "<"; return 7;
            case Tok.Le:
                op = "<=";
                return 7;
            case Tok.Gt:
                if (_noGt) return 0;
                if (Peek() == Tok.Gt && (_t[_i + 1].Flags & TokFlags.Glued) != 0) { op = ">>"; tokens = 2; return 9; }
                if (Peek() == Tok.Ge && (_t[_i + 1].Flags & TokFlags.Glued) != 0) return 0;
                op = ">";
                return 7;
            case Tok.Ge: if (_noGt && (_t[_i].Flags & TokFlags.Glued) != 0) return 0; op = ">="; return 7;
            case Tok.Spaceship: op = "<=>"; return 8;
            case Tok.Shl: op = "<<"; return 9;
            case Tok.Plus: op = "+"; return 10;
            case Tok.Minus: op = "-"; return 10;
            case Tok.Star: op = "*"; return 11;
            case Tok.Slash: op = "/"; return 11;
            case Tok.Percent: op = "%"; return 11;
            case Tok.Dot when Peek() == Tok.Star: op = ".*"; tokens = 2; return 12;
            case Tok.Arrow when Peek() == Tok.Star: op = "->*"; tokens = 2; return 12;
        }
        return 0;
    }

    private Expr XBinary(int min)
    {
        int l0 = _i;
        Expr l = XCastExpr();
        while (true)
        {
            int p = XPrecedence(out string op, out int n);
            if (p < min || p == 0) return l;
            // '...' after the operator: a fold, which whoever reads the parentheses sees to.
            if (_t[_i + n].Kind == Tok.Ellipsis) return l;
            int pos = P, at = _i;
            for (int k = 0; k < n; k++) Advance();
            bool dead = false;
            if (p <= 2 && !(l.Kind is not (ExprKind.List or ExprKind.Ovl) && IsClass(l.Ty)) && l.Kind == ExprKind.Int) dead = (l.I != 0) == (p == 1);
            if (dead) _unevaluated++;
            Expr r;
            try { r = XBinary(p + 1); } finally { if (dead) _unevaluated--; }
            if (_warn && l.Kind is not (ExprKind.List or ExprKind.Ovl) && r.Kind is not (ExprKind.List or ExprKind.Ovl) && l.Ty.IsScalar && r.Ty.IsScalar && OpKind(op) is not ExprKind.Int and var kind) BinaryWarnings(kind, l, r, l0, at);
            l = XBinaryOp(op, l, r, pos);
        }
    }

    private static ExprKind OpKind(string op) => op switch
    {
        "+" => ExprKind.Add, "-" => ExprKind.Sub, "*" => ExprKind.Mul, "/" => ExprKind.Div, "%" => ExprKind.Rem, "<<" => ExprKind.Shl, ">>" => ExprKind.Shr,
        "&" => ExprKind.BitAnd, "|" => ExprKind.BitOr, "^" => ExprKind.BitXor, "==" => ExprKind.Eq, "!=" => ExprKind.Ne, "<" => ExprKind.Lt, "<=" => ExprKind.Le,
        ">" => ExprKind.Gt, ">=" => ExprKind.Ge, "&&" => ExprKind.LogAnd, "||" => ExprKind.LogOr, _ => ExprKind.Int,
    };

    private Expr XBinaryOp(string op, Expr a, Expr b, int pos)
    {
        if (op == "=") return XAssign(a, b, pos);
        if (op.Length > 1 && op[^1] == '=' && op is not ("==" or "!=" or "<=" or ">=")) return XCompound(op[..^1], a, b, pos);
        if (op != ".*" && !(_lib && op == ",") && UserOp(op, [a, b], pos) is { } u) return u;
        switch (op)
        {
            case ",":
            {
                Expr first = Discarded(a);
                if (b.Kind == ExprKind.Ovl) b = Single(b);
                if (b.Kind == ExprKind.List) throw Err(pos, "a braced list as an operand");
                if (IsClass(b.Ty) || IsGl(b) || b.Kind == ExprKind.Obj) return Before(first, b);
                return new Expr(ExprKind.Comma, b.Ty.Unq, pos) { A = first, B = b };
            }
            case ".*": return MemPtrAccess(a, b, pos);
            case "->*": return MemPtrAccess(XDeref(a, pos), b, pos);
            case "<=>": return Spaceship(a, b, pos);
        }
        ExprKind k = OpKind(op);
        if (k is ExprKind.LogAnd or ExprKind.LogOr && !a.Ty.IsVector && !b.Ty.IsVector)
        {
            a = Truthy(a, pos);
            b = Truthy(b, pos);
            if (a.Kind == ExprKind.Int) return (a.I != 0) == (k == ExprKind.LogAnd) ? b : a;
            return new Expr(k, CType.Bool, pos) { A = a, B = b };
        }
        return Arith(k, a, b, pos);
    }

    /// <summary>A built-in operator on values.</summary>
    private Expr Arith(ExprKind op, Expr a, Expr b, int pos)
    {
        bool cmp = op is >= ExprKind.Eq and <= ExprKind.Ge;
        if (a.Kind == ExprKind.Ovl) a = OvlValue(a, b);
        if (b.Kind == ExprKind.Ovl) b = OvlValue(b, a);
        if (a.Kind == ExprKind.List || b.Kind == ExprKind.List) throw Err(pos, "a braced list as an operand");
        if (IsClass(a.Ty)) a = ScalarOperand(a, OpText(op), pos, IsClass(b.Ty) ? null : b.Ty);
        if (IsClass(b.Ty)) b = ScalarOperand(b, OpText(op), pos, a.Ty);
        a = XRvalue(a);
        b = XRvalue(b);
        CType x = a.Ty.Unq, y = b.Ty.Unq;
        CompileError Bad() => Err(pos, $"invalid operands of types '{TypeText(a.Ty)}' and '{TypeText(b.Ty)}' to binary 'operator{OpText(op)}'");
        if (IsMany(x) || IsMany(y)) return ManyBinary(op, a, b, pos);
        if (cmp)
        {
            if (x.Kind == TypeKind.MemPtr || y.Kind == TypeKind.MemPtr)
            {
                if (op is not (ExprKind.Eq or ExprKind.Ne)) throw Bad();
                CType t = x.Kind != TypeKind.MemPtr ? y : y.Kind != TypeKind.MemPtr ? x : StdConv(a, y) != null ? y : StdConv(b, x) != null ? x : MemPtrTo(DerivedFrom(x.X!.Class!, y.X!.Class!) ? x.X!.Class! : y.X!.Class!, x.Base!.With(CvOf(x.Base!) | CvOf(y.Base!)));
                a = ImplicitTo(a, t, pos);
                b = ImplicitTo(b, t, pos);
                if (a.Kind == ExprKind.Int && b.Kind == ExprKind.Int) return IntLit(a.I == b.I == (op == ExprKind.Eq) ? 1 : 0, pos, CType.Bool);
                return new Expr(op, CType.Bool, pos) { A = a, B = b };
            }
            if (x.Kind == TypeKind.NullPtr && y.Kind == TypeKind.NullPtr) return Then2(a, Then2(b, IntLit(op is ExprKind.Eq or ExprKind.Le or ExprKind.Ge ? 1 : 0, pos, CType.Bool)));
            if (x.IsPtr || y.IsPtr)
            {
                CType? t = Composite(a, b);
                if (t == null) throw x.IsPtr && y.IsPtr ? Err(pos, $"comparison between distinct pointer types '{TypeText(x)}' and '{TypeText(y)}' lacks a cast") : Bad();
                a = ImplicitTo(a, t, pos);
                b = ImplicitTo(b, t, pos);
                if (a.Kind == ExprKind.Int && b.Kind == ExprKind.Int) return IntLit(Compare(op, (ulong)a.I, (ulong)b.I) ? 1 : 0, pos, CType.Bool);
                if (a.Kind == ExprKind.FuncRef && b.Kind == ExprKind.Int) return IntLit(op == ExprKind.Ne ? 1 : 0, pos, CType.Bool);
                return new Expr(op, CType.Bool, pos) { A = a, B = b };
            }
            if ((x.Enum is { Scoped: true } || y.Enum is { Scoped: true }) && x.Enum != y.Enum) throw Bad();
        }
        else if (x.Enum is { Scoped: true } || y.Enum is { Scoped: true }) throw Bad();
        if (x.IsPtr || y.IsPtr)
        {
            if (x.IsPtr && x.Base!.Kind is TypeKind.Struct && !x.Base.IsComplete) Complete(x.Base);
            if (y.IsPtr && y.Base!.Kind is TypeKind.Struct && !y.Base.IsComplete) Complete(y.Base);
            if (op == ExprKind.Sub && x.IsPtr && y.IsPtr) { if (Composite(a, b) == null) throw Bad(); return Binary(op, a, new Expr(ExprKind.Cast, a.Ty.Unq, pos) { A = b }, pos); }
            if (x.IsPtr && y.IsPtr) throw Bad();
            Expr i = x.IsPtr ? b : a;
            if (!i.Ty.IsInteger || op is not (ExprKind.Add or ExprKind.Sub)) throw Bad();
            i = Promo(i);
            return x.IsPtr ? Binary(op, a, i, pos) : Binary(op, i, b, pos);
        }
        if (!x.IsArith || !y.IsArith) throw Bad();
        if (op is ExprKind.Eq or ExprKind.Ne && (Never(a, b) || Never(b, a))) { Expr no = IntLit(op == ExprKind.Ne ? 1 : 0, pos, CType.Bool); return HasEffects(a) || HasEffects(b) ? Then2(a, Then2(b, no)) : no; }
        Expr r = Binary(op, Promo(a), Promo(b), pos);
        if (cmp) r.Ty = CType.Bool;
        return r;
    }

    /// <summary>Whether a narrow integer can never be equal to a constant.</summary>
    private bool Never(Expr e, Expr k)
    {
        if (k.Kind != ExprKind.Int || e.Kind == ExprKind.Int || !e.Ty.IsInteger || e.Ty.Size > 2 || IsBits(e) || !k.Ty.IsInteger || (k.Ty.IsUnsigned && k.Ty.Size >= 4)) return false;
        int bits = (int)e.Ty.Size * 8;
        return e.Ty.IsUnsigned ? k.I < 0 || k.I >> bits != 0 : k.I < -1L << (bits - 1) || k.I >= 1L << (bits - 1);
    }

    private Expr Promo(Expr e) => e.Ty.IsInteger ? XCast(e, PromotedTy(e), e.Pos) : e;

    private Expr OvlValue(Expr e, Expr other)
    {
        if (other.Kind != ExprKind.Ovl && other.Ty.Kind is TypeKind.Ptr or TypeKind.MemPtr && Pick(e, other.Ty) is { } f) return FuncValue(f, other.Ty.Unq, e.Pos);
        return SingleMember(e) ?? XRvalue(Single(e));
    }

    /// <summary>The composite pointer type of two operands, one of which is a pointer.</summary>
    private CType? Composite(Expr a, Expr b)
    {
        CType x = a.Ty.Unq, y = b.Ty.Unq;
        if (IsNullLit(a)) return y;
        if (IsNullLit(b)) return x;
        if (!x.IsPtr || !y.IsPtr) return null;
        if (SameType(x, y)) return x;
        CType p = x.Base!, q = y.Base!;
        Quals cv = CvOf(p) | CvOf(q);
        if (p.Kind == TypeKind.Void || q.Kind == TypeKind.Void) return p.Kind == TypeKind.Func || q.Kind == TypeKind.Func ? null : CType.Void.With(cv).Ptr;
        if (SameUnq(p, q)) return p.With(cv).Ptr;
        if (p.Kind == TypeKind.Func && q.Kind == TypeKind.Func && SameSig(p, q)) return p.X?.NoThrow == true ? y : x;
        if (IsClass(p) && IsClass(q))
        {
            if (DerivedFrom(p, q)) return q.Unq.With(cv).Ptr;
            if (DerivedFrom(q, p)) return p.Unq.With(cv).Ptr;
        }
        if (p.IsPtr && q.IsPtr && Similar(x, y))
        {
            CType Join(CType s, CType t) => s.IsPtr && t.IsPtr ? Join(s.Base!, t.Base!).Ptr.With(Quals.Const) : s.With(CvOf(t));
            return Join(p, q).Ptr;
        }
        return null;
    }

    private Expr XNot(Expr e, int pos)
    {
        if (UserOp("!", [e], pos) is { } u) return u;
        if (e.Kind is not (ExprKind.Ovl or ExprKind.List) && e.Ty.IsVector) return Binary(ExprKind.Eq, XRvalue(e), Splat(IntLit(0, pos), e.Ty.Unq, pos), pos);
        e = Truthy(e, pos);
        return e.Kind == ExprKind.Int ? IntLit(e.I ^ 1, pos, CType.Bool) : new Expr(ExprKind.LogNot, CType.Bool, pos) { A = e };
    }

    /// <summary>a &lt;=&gt; b of numbers and pointers.</summary>
    private Expr Spaceship(Expr a, Expr b, int pos)
    {
        if (IsClass(a.Ty)) a = ScalarOperand(a, "<=>", pos, b.Ty);
        if (IsClass(b.Ty)) b = ScalarOperand(b, "<=>", pos, a.Ty);
        a = XRvalue(a);
        b = XRvalue(b);
        CType x = a.Ty.Unq, y = b.Ty.Unq;
        bool fl = x.IsFloat || y.IsFloat;
        if (x.IsPtr || y.IsPtr)
        {
            CType t = Composite(a, b) ?? throw Err(pos, $"invalid operands of types '{TypeText(x)}' and '{TypeText(y)}' to binary 'operator<=>'");
            a = ImplicitTo(a, t, pos); b = ImplicitTo(b, t, pos);
        }
        else if (x.Enum != null && x.Enum == y.Enum) { a = XCast(a, x.Enum.Under, pos); b = XCast(b, x.Enum.Under, pos); }
        else if (!x.IsArith || !y.IsArith || x.Enum is { Scoped: true } || y.Enum is { Scoped: true }) throw Err(pos, $"invalid operands of types '{TypeText(x)}' and '{TypeText(y)}' to binary 'operator<=>'");
        else if (x.IsInteger && y.IsInteger && x.Kind != TypeKind.Bool)
        {
            CType c = Common(Promo(a), Promo(b));
            if (c.IsUnsigned && ((!x.IsUnsigned && a is not { Kind: ExprKind.Int, I: >= 0 } && x.Size >= c.Size) || (!y.IsUnsigned && b is not { Kind: ExprKind.Int, I: >= 0 } && y.Size >= c.Size))) throw Err(pos, "narrowing conversion in 'operator<=>'");
            a = XCast(a, c, pos); b = XCast(b, c, pos);
        }
        string cat = fl ? "partial_ordering" : "strong_ordering";
        CType ct = InSpace(_std, N(cat)) is { Kind: SK.Tag or SK.Type, Ty: { } q } ? q : throw Err(pos, $"'operator<=>' needs <compare>");
        Complete(ct);
        var (s0, u) = Once(a);
        var (s1, v) = Once(b);
        Expr Lt() => Arith(ExprKind.Lt, VarRef(u, pos), VarRef(v, pos), pos);
        Expr Gt() => Arith(ExprKind.Gt, VarRef(u, pos), VarRef(v, pos), pos);
        // The value's field: -1, 0, 1, and for unordered what the library says.
        Expr n = new(ExprKind.Sub, CType.Int, pos) { A = XCast(Gt(), CType.Int, pos), B = XCast(Lt(), CType.Int, pos) };
        if (fl) n = new Expr(ExprKind.Cond, CType.Int, pos) { A = new Expr(ExprKind.LogOr, CType.Bool, pos) { A = Arith(ExprKind.Ne, VarRef(u, pos), VarRef(u, pos), pos), B = Arith(ExprKind.Ne, VarRef(v, pos), VarRef(v, pos), pos) }, B = IntLit(Unordered(ct), pos), C = n };
        Field f = ct.Struct!.Fields[0];
        return Before(new Expr(ExprKind.Comma, CType.Void, pos) { A = s0, B = new Expr(ExprKind.Cast, CType.Void, pos) { A = s1 } },
            MakeObj(ct, pos, to => new Expr(ExprKind.Assign, f.Ty.Unq, pos) { A = new Expr(ExprKind.Member, f.Ty.Unq, pos) { A = to, Fld = f }, B = XCast(n, f.Ty.Unq, pos) }));
    }

    private long Unordered(CType ct)
    {
        if (MemberOf(ct, N("unordered")) is { Kind: SK.Var, V: { } v }) { NeedInit(v); if (v.Data is { } d) { Const c = default; Read(d, ct.Struct!.Fields[0].Ty.Unq, ref c); return c.I; } }
        return 2;
    }

    // ---- lvalues that are results ----

    /// <summary>An assignment, a prefix ++, a comma or a conditional whose value is an lvalue: as one that has an address.</summary>
    private Expr Lvalued(Expr e)
    {
        if (e.X is not { Lv: true }) return e;
        int pos = e.Pos;
        CType t = e.Ty;
        e.X = null;
        switch (e.Kind)
        {
            case ExprKind.Comma: return new Expr(ExprKind.Deref, t, pos) { A = new Expr(ExprKind.Comma, t.Ptr, pos) { A = e.A, B = AddrOf(e.B!, pos) }, XVal = e.XVal };
            case ExprKind.Cond: return new Expr(ExprKind.Deref, t, pos) { A = new Expr(ExprKind.Cond, t.Ptr, pos) { A = e.A, B = AddrOf(e.B!, pos), C = AddrOf(e.C!, pos) }, XVal = e.XVal };
        }
        Expr l = e.A!;
        e.Ty = t.Unq;
        if (!HasEffects(l)) return new Expr(ExprKind.Deref, t, pos) { A = new Expr(ExprKind.Comma, t.Ptr, pos) { A = e, B = AddrOf(CopyLvalue(l, pos), pos) } };
        var (set, p) = Once(AddrOf(l, pos));
        e.A = DerefOf(VarRef(p, pos), pos);
        return new Expr(ExprKind.Deref, t, pos) { A = new Expr(ExprKind.Comma, t.Ptr, pos) { A = new Expr(ExprKind.Comma, t.Unq, pos) { A = set, B = e }, B = VarRef(p, pos) } };
    }

    /// <summary>The same as a value.</summary>
    private static Expr Plained(Expr e) { if (e.X is { Lv: true }) { e.X = null; e.Ty = e.Ty.Unq; e.XVal = false; } return e; }

    private static Expr AsLv(Expr e, CType t) { e.Ty = t; e.X = new ExprInfo { Lv = true }; return e; }

    private void CheckModifiable(Expr l, int pos, string what)
    {
        if (!IsLv(l) && !l.XVal) throw Err(pos, $"lvalue required as {what}");
        if (l.XVal && !IsClass(l.Ty)) throw Err(pos, $"using an xvalue as {what}");
        if ((CvOf(l.Ty) & Quals.Const) != 0) throw Err(pos, $"{(what[0] == 'l' ? "assignment" : what)} of read-only {(l is { Kind: ExprKind.Var } ? $"variable '{l.V!.Name}'" : l is { Kind: ExprKind.Member } ? $"member '{_names.Name(l.Fld!.Name)}'" : "location")}");
        if (l.Ty.Kind is TypeKind.Array or TypeKind.Func) throw Err(pos, "invalid array assignment");
    }

    private Expr XAssign(Expr l, Expr r, int pos)
    {
        if (l.Kind == ExprKind.Ovl) throw Err(pos, "assignment of function");
        if (l.Kind == ExprKind.List) throw Err(pos, "a braced list on the left of an assignment");
        if (IsClass(l.Ty))
        {
            if (l.Kind == ExprKind.Obj) l = Materialize(l);
            return UserOp("=", [l, r], pos) ?? throw Err(pos, $"no match for 'operator=' (operand types are '{TypeText(l.Ty)}' and '{(r.Kind == ExprKind.List ? "<brace-enclosed initializer list>" : r.Kind == ExprKind.Ovl ? "<overloaded function>" : TypeText(r.Ty))}')");
        }
        if (l.Ty.Enum != null && UserOp("=", [l, r], pos) is { } u) return u;
        if (l.X?.Bits is var (bc, ba, bb))
        {
            var (set, y) = Once(Coerce(r, ba.Ty.Unq, pos));
            return Before(set, new Expr(ExprKind.Cond, ba.Ty.Unq, pos) { A = bc, B = Plained(XAssign(ba, VarRef(y, pos), pos)), C = Plained(XAssign(bb, VarRef(y, pos), pos)) });
        }
        CheckModifiable(l, pos, "left operand of assignment");
        l = Lvalued(l);
        Expr v = ParamValue(Coerce(r, l.Ty.Unq, pos), l.Ty.Unq);
        var a = new Expr(ExprKind.Assign, l.Ty.Unq, pos) { A = l, B = v };
        return IsBits(l) ? a : AsLv(a, l.Ty);
    }

    private Expr XCompound(string op, Expr l, Expr r, int pos)
    {
        if (UserOp(op + "=", [l, r], pos) is { } u) return u;
        if (IsClass(l.Ty)) l = AssignableOperand(l, pos) ?? l;
        if (l.Kind is ExprKind.Ovl or ExprKind.List || IsClass(l.Ty)) throw Err(pos, $"no match for 'operator{op}='");
        CheckModifiable(l, pos, "left operand of assignment");
        l = Lvalued(l);
        if (r.Kind == ExprKind.Ovl) r = Single(r);
        if (r.Kind == ExprKind.List) r = r.Args.Length == 1 ? r.Args[0] : throw Err(pos, "a braced list as an operand");
        if (IsClass(r.Ty)) r = ScalarOperand(r, op + "=", pos, l.Ty);
        r = XRvalue(r);
        if (IsMany(l.Ty) || IsMany(r.Ty)) return MakeAssignOp(OpKind(op), l, r, pos);
        if (l.Ty.Enum != null) throw Err(pos, $"invalid conversion from 'int' to '{TypeText(l.Ty)}'");
        if (r.Ty.Enum is { Scoped: true } || !r.Ty.IsArith) throw Err(pos, $"invalid operands of types '{TypeText(l.Ty)}' and '{TypeText(r.Ty)}' to binary 'operator{op}'");
        if (l.Ty.Kind is TypeKind.WChar or TypeKind.Char32) return XAssign(l, XCast(Arith(OpKind(op), CopyLvalue(HasEffects(l) ? throw Unsupported(pos, "this compound assignment to a wide character yet (C# port)") : l, pos), r, pos), l.Ty, pos), pos);
        Expr a = MakeAssignOp(OpKind(op), l, Promo(r), pos);
        return IsBits(l) ? a : AsLv(a, l.Ty);
    }

    private Expr XIncDec(Expr l, int step, bool post, int pos)
    {
        string op = step > 0 ? "++" : "--";
        if (UserOp(op, post ? [l, IntLit(0, pos)] : [l], pos) is { } u) return u;
        if (IsClass(l.Ty)) l = AssignableOperand(l, pos) ?? l;
        if (l.Kind == ExprKind.Ovl || IsClass(l.Ty)) throw Err(pos, $"no match for 'operator{op}' (operand type is '{TypeText(l.Ty)}')");
        // --v.end(), where the library's iterator is a pointer.
        if (!post && l.Ty.IsPtr && !IsLv(l) && l is { Kind: ExprKind.Call, A.Fn.X.Lib: true }) return XBinaryOp(step > 0 ? "+" : "-", l, IntLit(1, pos, CType.Long), pos);
        CheckModifiable(l, pos, step > 0 ? "increment" : "decrement");
        l = Lvalued(l);
        if (_lib && step > 0 && l.Ty.Kind == TypeKind.Bool) return XAssign(l, IntLit(1, pos, CType.Bool), pos);
        if (l.Ty.Kind == TypeKind.Bool || l.Ty.Enum != null) throw Err(pos, $"use of an operand of type '{TypeText(l.Ty)}' in 'operator{op}' is forbidden");
        if (l.Ty.IsPtr && IsClass(l.Ty.Base!)) Complete(l.Ty.Base!);
        Expr e = IncDec(l, step, post, pos);
        if (IsMany(l.Ty)) return e;
        return post || IsBits(l) ? e : AsLv(e, l.Ty);
    }

    // ---- ?: ----

    private Expr XCond(Expr c, Expr a, Expr b, int pos)
    {
        if (a.Kind == ExprKind.Ovl && b.Kind != ExprKind.Ovl && Pick(a, b.Ty) is { } fa) a = FuncValue(fa, Decayed(b.Ty), pos);
        else if (a.Kind == ExprKind.Ovl) a = SingleMember(a) ?? Single(a);
        if (b.Kind == ExprKind.Ovl && Pick(b, a.Ty) is { } fb) b = FuncValue(fb, Decayed(a.Ty), pos);
        else if (b.Kind == ExprKind.Ovl) b = SingleMember(b) ?? Single(b);
        if (a.Kind == ExprKind.List || b.Kind == ExprKind.List) throw Err(pos, "a braced list as an operand of '?:'");
        CType x = a.Ty, y = b.Ty;
        if (x.Kind == TypeKind.Void || y.Kind == TypeKind.Void)
        {
            // throw on one side: the other's type and category.
            if (x.Kind != y.Kind && (IsThrow(a) || IsThrow(b)))
            {
                bool left = IsThrow(a);
                Expr v = left ? b : a, t = left ? a : b;
                if (IsClass(v.Ty) || IsGl(v))
                {
                    if (IsGl(v) && !IsBits(v))
                    {
                        CType pt = v.Ty.Ptr;
                        Expr p = AddrOf(v, pos), z = new(ExprKind.Comma, pt, pos) { A = t, B = new Expr(ExprKind.Int, pt, pos) };
                        return new Expr(ExprKind.Deref, v.Ty, pos) { A = new Expr(ExprKind.Cond, pt, pos) { A = c, B = left ? z : p, C = left ? p : z }, XVal = !IsLv(v) };
                    }
                    return CondObj(c, a, b, v.Ty.Unq, pos);
                }
                v = XRvalue(v);
                Expr w = new(ExprKind.Comma, v.Ty.Unq, pos) { A = t, B = ZeroOf(v.Ty.Unq, pos) };
                return new Expr(ExprKind.Cond, v.Ty.Unq, pos) { A = c, B = left ? w : v, C = left ? v : w };
            }
            if (x.Kind != y.Kind) throw Err(pos, "operands to '?:' have different types");
            if (c.Kind == ExprKind.Int) return c.I != 0 ? a : b;
            return new Expr(ExprKind.Cond, CType.Void, pos) { A = c, B = a, C = b };
        }
        bool ga = IsGl(a) || a.X is { Lv: true }, gb = IsGl(b) || b.X is { Lv: true };
        if (ga && gb && IsLv(a) == IsLv(b) && SameUnq(x, y) && !IsBits(a) && !IsBits(b) && (SameType(x, y) || CvAtLeast(CvOf(x), CvOf(y)) || CvAtLeast(CvOf(y), CvOf(x))))
            return CondLv(c, a, b, CvAtLeast(CvOf(x), CvOf(y)) ? x : y, pos);
        if (IsClass(x) || IsClass(y))
        {
            if (!(IsClass(x) && IsClass(y) && x.Struct == y.Struct))
            {
                // One converts to the other's type, not both.
                bool ab = CondConv(a, b), ba = CondConv(b, a);
                if (ab && ba) throw Err(pos, "operands to '?:' have ambiguous conversions");
                if (ab || ba)
                {
                    if (ab) { if (IsLv(b) && Implicit(a, RefTo(y, false)) is { } i && !i.FromRvalue) { a = DerefOf(BindRef(a, RefTo(y, false), pos), pos); return XCond(c, a, b, pos); } a = Coerce(a, y.Unq, pos); }
                    else { if (IsLv(a) && Implicit(b, RefTo(x, false)) is { } i && !i.FromRvalue) { b = DerefOf(BindRef(b, RefTo(x, false), pos), pos); return XCond(c, a, b, pos); } b = Coerce(b, x.Unq, pos); }
                    if (IsClass(a.Ty) && IsClass(b.Ty)) return CondObj(c, a, b, a.Ty.Unq, pos);
                }
                else
                {
                    if (IsClass(x)) a = ScalarOperand(a, "?:", pos, y);
                    if (IsClass(y)) b = ScalarOperand(b, "?:", pos, a.Ty);
                }
                if (IsClass(a.Ty) || IsClass(b.Ty)) throw Err(pos, $"operands to '?:' have different types '{TypeText(x)}' and '{TypeText(y)}'");
            }
            else return CondObj(c, a, b, x.Unq.With(x.Q | y.Q), pos);
        }
        (Expr, Expr, Expr)? bits = c.Kind != ExprKind.Int && IsLv(a) && IsLv(b) && SameUnq(x, y) && (IsBits(a) || IsBits(b)) && !HasEffects(a) && !HasEffects(b) ? (c, CopyLvalue(a, pos), CopyLvalue(b, pos)) : null;
        a = XRvalue(a);
        b = XRvalue(b);
        x = a.Ty.Unq; y = b.Ty.Unq;
        CType r;
        if (SameType(x, y)) r = x;
        else if (x.IsArith && y.IsArith && x.Enum is not { Scoped: true } && y.Enum is not { Scoped: true }) r = Common(Promo(a), Promo(b));
        else if (x.IsPtr || y.IsPtr) r = Composite(a, b) ?? throw Err(pos, $"operands to '?:' have different types '{TypeText(x)}' and '{TypeText(y)}'");
        else if (x.Kind == TypeKind.MemPtr || y.Kind == TypeKind.MemPtr) r = x.Kind != TypeKind.MemPtr || StdConv(a, y) != null ? y : x;
        else if ((x.IsComplex || x.IsArith) && (y.IsComplex || y.IsArith)) r = CommonOf(x.IsComplex ? x.Base! : Promoted(a), y.IsComplex ? y.Base! : Promoted(b)).Complex;
        else throw Err(pos, $"operands to '?:' have different types '{TypeText(x)}' and '{TypeText(y)}'");
        a = ParamValue(ImplicitTo(a, r, pos), r);
        b = ParamValue(ImplicitTo(b, r, pos), r);
        if (c.Kind == ExprKind.Int) { Expr v = c.I != 0 ? a : b; if (v.X != null) { v = new Expr(ExprKind.Cast, r, pos) { A = v }; } return v; }
        return new Expr(ExprKind.Cond, r, pos) { A = c, B = a, C = b, X = bits != null ? new ExprInfo { Bits = bits } : null };
    }

    private static bool IsThrow(Expr e) => e.Ty.Kind == TypeKind.Void && e.X is { IsThrow: true };

    private static Expr ZeroOf(CType t, int pos) => t.IsX87 ? new Expr(ExprKind.LdConst, t, pos) : t.IsFloat ? FloatLit(0, t, pos) : new Expr(ExprKind.Int, t, pos);

    private Expr CondLv(Expr c, Expr a, Expr b, CType t, int pos)
    {
        a = Lvalued(a);
        b = Lvalued(b);
        if (c.Kind == ExprKind.Int) return c.I != 0 ? a : b;
        bool xv = !IsLv(a);
        if (t.Kind == TypeKind.Func) return new Expr(ExprKind.Deref, t, pos) { A = new Expr(ExprKind.Cond, t.Ptr, pos) { A = c, B = XRvalue(a), C = XRvalue(b) } };
        if (t.IsScalar && !xv) return AsLv(new Expr(ExprKind.Cond, t, pos) { A = c, B = a, C = b }, t);
        return new Expr(ExprKind.Deref, t, pos) { A = new Expr(ExprKind.Cond, t.Ptr, pos) { A = c, B = PtrAs(AddrOf(a, pos), t, pos), C = PtrAs(AddrOf(b, pos), t, pos) }, XVal = xv };
    }

    private Expr CondObj(Expr c, Expr a, Expr b, CType t, int pos)
    {
        Expr One(Expr e, Expr to) => e.Ty.Kind == TypeKind.Void ? e : BuildInto(e.Kind == ExprKind.Obj ? e : ConstructObj(t.Unq, [e], pos, true), CopyLvalue(to, pos), pos);
        if (c.Kind == ExprKind.Int) { Expr r = c.I != 0 ? a : b; return r.Kind == ExprKind.Obj || r.Ty.Kind == TypeKind.Void ? r : ConstructObj(t.Unq, [r], pos, true); }
        return MakeObj(t, pos, to => new Expr(ExprKind.Cond, CType.Void, pos) { A = c, B = ToVoid(One(a, to), pos), C = ToVoid(One(b, to), pos) });
    }

    private static Expr ToVoid(Expr e, int pos) => e.Ty.Kind == TypeKind.Void ? e : new Expr(ExprKind.Cast, CType.Void, pos) { A = e };

    private bool CondConv(Expr e, Expr to)
    {
        CType t = to.Ty;
        if (IsLv(to) && Implicit(e, RefTo(t, false)) is { FromRvalue: false }) return true;
        if (IsClass(e.Ty) && IsClass(t) && (DerivedFrom(t, e.Ty) || (e.Ty.Struct == t.Struct && !CvAtLeast(CvOf(t), CvOf(e.Ty))))) return false;
        return Implicit(e, IsClass(t) ? t.Unq : Decayed(t)) != null;
    }

    // ---- unary ----

    private Expr XCastExpr()
    {
        if (K == Tok.LParen && Peek() != Tok.LBrace && Peek() != Tok.Ellipsis && IsCast() && !OnlyBetween(_t[Matching(_i) + 1].Kind))
        {
            int pos = P;
            Advance();
            CType t = TypeId();
            Expect(Tok.RParen);
            if (K == Tok.LBrace)
            {
                Expr l = BracedList();
                if (t.Kind == TypeKind.Array && t.Count < 0) t = SizedBy(t, l, pos);
                if (t.Kind == TypeKind.Array) return XPostfix(ArrayTemp(t, l, pos));
                return XPostfix(BraceTemp(t, l, pos));
            }
            return ExplicitCast(XCastExpr(), t, pos, true);
        }
        return XUnary();
    }

    /// <summary>'(' type ')' followed by something that a cast applies to.</summary>
    /// <summary>An operator that stands between operands: then (unsigned(char(c))) before it was a value, though it reads as a type.</summary>
    private static bool OnlyBetween(Tok t) => t is Tok.Slash or Tok.Percent or Tok.Pipe or Tok.Caret or Tok.Assign or Tok.Lt or Tok.Gt or Tok.Le or Tok.Ge or Tok.EqEq or Tok.Ne or Tok.OrOr or Tok.Shl or Tok.Shr or Tok.Question or Tok.Dot or Tok.Arrow;

    private bool IsCast()
    {
        if (PacksAround() && IsFold(_i + 1, Matching(_i))) return false;
        if (!XStartsType(1)) return false;
        int save = _i;
        try
        {
            Advance();
            _sfinae++;
            try { SkipTypeId(); }
            finally { _sfinae--; }
            // (T()) with nothing to cast after it is a value.
            return K == Tok.RParen && !(_t[_i - 1].Kind == Tok.RParen && _t[_i - 2].Kind == Tok.LParen && Peek() is Tok.RParen or Tok.Semi or Tok.Comma or Tok.RBracket or Tok.RBrace && _t[_i - 3].Kind is Tok.Ident or Tok.Gt && _unevaluated == 0);
        }
        catch (CompileError e) when (!e.Fatal) { return false; }
        finally { _i = save; }
    }

    /// <summary>Past a type-id, as far as the tokens tell.</summary>
    private void SkipTypeId()
    {
        // T(...) and T{...} are expressions; everything else that starts with a type and ends at ')' is a type.
        int u = _unevaluated++;
        try
        {
            // T(...) with something that no parameter begins with.
            if (_t[SkipTypeWords()] is { Kind: Tok.LParen } && SkipTypeWords() is var w && _t[w + 1].Kind is Tok.Num or Tok.Str or Tok.Char or Tok.Minus or Tok.Plus or Tok.Bang or Tok.Tilde) throw Err("not a type");
            TypeId();
        }
        finally { _unevaluated = u; }
    }

    private Expr XUnary()
    {
        int pos = P;
        switch (K)
        {
            case Tok.PlusPlus: Advance(); return XIncDec(XCastExpr(), 1, false, pos);
            case Tok.MinusMinus: Advance(); return XIncDec(XCastExpr(), -1, false, pos);
            case Tok.Star: Advance(); return XDeref(XCastExpr(), pos);
            case Tok.Amp:
            {
                Advance();
                bool paren = K == Tok.LParen;
                Expr e = XCastExpr();
                return XAddr(e, pos, paren);
            }
            case Tok.AndAnd:
            {
                Advance();
                LabelDef l = XLabel(Ident(), pos);
                _fn!.HasLabelAddr = true;
                if (l.AddrId < 0) { l.AddrId = _fn.AddrLabels.Count; l.Owner = _fn; _fn.AddrLabels.Add(l); }
                return new Expr(ExprKind.LabelAddr, CType.Void.Ptr, pos) { Label = l };
            }
            case Tok.Plus or Tok.Minus or Tok.Tilde:
            {
                Tok k = K;
                string op = k == Tok.Plus ? "+" : k == Tok.Minus ? "-" : "~";
                Advance();
                Expr e = XCastExpr();
                if (UserOp(op, [e], pos) is { } u) return u;
                if (e.Kind == ExprKind.Ovl) e = Single(e);
                e = XRvalue(IsClass(e.Ty) ? ScalarOperand(e, op, pos) : e);
                if (k == Tok.Plus && e.Ty.IsPtr) return AsValueOf(e);
                if (IsMany(e.Ty)) return k == Tok.Plus ? AsValueOf(e) : k == Tok.Minus ? Negated(e, pos) : Complemented(e, pos);
                if (e.Ty.Enum is { Scoped: true } || !e.Ty.IsArith || (k == Tok.Tilde && !e.Ty.IsInteger)) throw Err(pos, $"wrong type argument '{TypeText(e.Ty)}' to unary '{op}'");
                e = Promo(e);
                if (k == Tok.Plus) return AsValueOf(e);
                if (e.Kind == ExprKind.Int && !e.Ty.Is128) return IntLit(Wrap(k == Tok.Minus ? unchecked(-e.I) : ~e.I, e.Ty), pos, e.Ty);
                if (e.Kind == ExprKind.Float) return FloatLit(-e.F, e.Ty.Unq, pos);
                if (e.Kind == ExprKind.LdConst) return new Expr(ExprKind.LdConst, e.Ty, pos) { L = e.L.Negate() };
                return new Expr(k == Tok.Minus ? ExprKind.Neg : ExprKind.BitNot, e.Ty.Unq, pos) { A = e };
            }
            case Tok.Bang: Advance(); return XNot(XCastExpr(), pos);
            case Tok.ColonColon when KwAt(_i + 1) is Kw.New or Kw.Delete:
                Advance();
                return IsX(Kw.New) ? NewExpr(true) : DeleteExpr(true);
        }
        switch (XKw)
        {
            case Kw.Extension: Advance(); return XCastExpr();
            case Kw.Real or Kw.Imag:
            {
                bool imag = XKw == Kw.Imag;
                Advance();
                Expr e = XCastExpr();
                return RealOrImag(e.Ty.IsComplex && IsLv(e) ? Lvalued(e) : XRvalue(e), imag, pos);
            }
            case Kw.Sizeof or Kw.Alignof: return SizeofExpr();
            case Kw.New: return NewExpr(false);
            case Kw.Delete: return DeleteExpr(false);
            case Kw.CoAwait: return CoAwait();
            case Kw.Noexcept:
            {
                Advance();
                Expect(Tok.LParen);
                bool r = Unevaluated(() => !MightThrow(Settled(Nested(XExpression))));
                Expect(Tok.RParen);
                return IntLit(r ? 1 : 0, pos, CType.Bool);
            }
        }
        return XPostfix(XPrimary());
    }

    private Expr Settled(Expr e) => e.Kind == ExprKind.Ovl ? SingleMember(e) ?? Single(e) : e.Kind == ExprKind.Obj ? AsTemp(e) : e;

    /// <summary>Inside brackets of its own '>' is an operator again.</summary>
    private T Nested<T>(Func<T> read)
    {
        bool g = _noGt;
        _noGt = false;
        try { return read(); }
        finally { _noGt = g; }
    }

    private T Unevaluated<T>(Func<T> read)
    {
        _unevaluated++;
        int lives = _lives;
        try { return read(); }
        finally { _unevaluated--; _lives = lives; }
    }

    private Expr XDeref(Expr e, int pos)
    {
        if (UserOp("*", [e], pos) is { } u) return u;
        if (e.Kind == ExprKind.Ovl) return Single(e);
        if (IsClass(e.Ty)) e = ScalarOperand(e, "*", pos);
        e = XRvalue(e);
        if (!e.Ty.IsPtr) throw Err(pos, $"invalid type argument of unary '*' (have '{TypeText(e.Ty)}')");
        CType t = e.Ty.Base!;
        if (t.Kind == TypeKind.Void) throw Err(pos, "'void*' is not a pointer-to-object type");
        if (t.Kind == TypeKind.Func) return new Expr(ExprKind.Deref, t, pos) { A = e, Fn = e.Kind == ExprKind.FuncRef ? e.Fn : null };
        if (e.Kind == ExprKind.AddrOf && SameType(e.A!.Ty, t)) return e.A!;
        return new Expr(ExprKind.Deref, t, pos) { A = e };
    }

    private Expr XAddr(Expr e, int pos, bool paren = false)
    {
        if (e.Kind == ExprKind.Ovl)
        {
            if (e.B != null) throw Err(pos, "invalid use of a pointer to member");
            if (e.X!.Obj != null && !e.X.Implicit && e.X.Fns?.Exists(f => f.X!.Static) == true) { Expr s = new(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Fns = e.X.Fns.FindAll(f => f.X!.Static), Targs = e.X.Targs, Name = e.X.Name, NoAdl = true, Addressed = true, Drop = e.X.Obj } }; return s.X!.Fns!.Count == 1 ? Then2(Discarded(e.X.Obj), XRvalue(Single(s))) : s; }
            if (e.X!.Obj != null && !e.X.Implicit) throw Err(pos, "ISO C++ forbids taking the address of a bound member function");
            if (e.X.Named != null && !paren && SingleMember(e) is { } m) return m;
            if (e.X.Fns is { Count: 1 } && e.X.Tmpls is null or [] && e.X.Targs == null) return XRvalue(Single(e));
            e.X.Addressed = true;
            return e;
        }
        if (e.Kind == ExprKind.List) throw Err(pos, "the address of a braced list");
        if (e.X?.MemberOf is { } mf && !paren) return new Expr(ExprKind.Int, MemPtrTo(mf, e.Fld!.Ty), pos) { I = OffsetIn(mf, e.Fld) + 1 };
        if (UserOp("&", [e], pos) is { } u) return u;
        if (e.Ty.Kind == TypeKind.Func) return XRvalue(e);
        if (!IsLv(e)) throw Err(pos, "taking the address of an rvalue");
        e = Lvalued(e);
        if (IsBits(e)) throw Err(pos, "attempt to take address of bit-field");
        return PtrValue(AddrOf(e, pos), pos);
    }

    private static Expr PtrValue(Expr p, int pos) => p.IsLvalue ? new Expr(ExprKind.Cast, p.Ty.Unq, pos) { A = p } : p;

    /// <summary>The offset of a field, which may be inside anonymous members.</summary>
    private static long OffsetIn(CType cls, Field f)
    {
        foreach (Field g in cls.Struct!.Fields)
        {
            if (g == f) return g.Offset;
            if (g.Name == 0 && IsClass(g.Ty) && g.X is { IsBase: false } && OffsetIn(g.Ty, f) is >= 0 and var o) return g.Offset + o;
        }
        return -1;
    }

    private Expr SizeofExpr()
    {
        int pos = P;
        bool size = XKw == Kw.Sizeof;
        Advance();
        if (size && K == Tok.Ellipsis)
        {
            Advance();
            Expect(Tok.LParen);
            int name = Ident();
            Expect(Tok.RParen);
            Sym s = Find(name) ?? throw Undeclared(_names.Name(name), pos);
            if (s.Kind != SK.Pack) throw Err(pos, $"'{_names.Name(name)}' is no parameter pack");
            return IntLit(s.PackSize, pos, CType.ULong);
        }
        CType t;
        int al = 0;
        if (K == Tok.LParen && IsCast() )
        {
            Advance();
            t = Nested(TypeId);
            Expect(Tok.RParen);
            if (K == Tok.LBrace) { CType tt = t; t = Unevaluated(() => XPostfix(BraceTemp(tt, BracedList(), pos))).Ty; }
        }
        else
        {
            Expr e = Unevaluated(() => size ? XUnary() : XUnary());
            if (e.Kind == ExprKind.Ovl) e = Single(e);
            if (IsBits(e)) throw Err(pos, "invalid application of 'sizeof' to a bit-field");
            t = e.Ty;
            if (e is { Kind: ExprKind.Var }) al = e.V!.Align;
        }
        t = NoRef(t);
        CType el = t;
        while (el.Kind == TypeKind.Array) el = el.Base!;
        if (IsClass(el)) Complete(el);
        if (size && (t.Kind == TypeKind.Array && !t.IsVla && t.Count < 0)) throw Err(pos, $"invalid application of 'sizeof' to incomplete type '{TypeText(t)}'");
        return size ? SizeOf(t, pos) : IntLit(Math.Max(al, Aligned(t)), pos, CType.ULong);
    }

    // ---- postfix ----

    private Expr XPostfix(Expr e)
    {
        while (true)
        {
            int pos = P;
            switch (K)
            {
                case Tok.LBracket when Peek() != Tok.LBracket:
                {
                    Advance();
                    List<Expr> i = Nested(() => ListOf(Tok.RBracket, InitClause));
                    if (_warn && i.Count == 1 && e.Kind is not (ExprKind.List or ExprKind.Ovl) && i[0].Kind is not (ExprKind.List or ExprKind.Ovl) && e.Ty.Kind == TypeKind.Array) ArrayBounds(e, i[0]);
                    e = Subscript(e, i, pos);
                    break;
                }
                case Tok.LParen:
                {
                    int open = _i;
                    Advance();
                    List<Expr> a = Nested(() => ListOf(Tok.RParen, InitClause));
                    if (e.Kind == ExprKind.Ovl && SpecialCall(e, a, pos) is { } s) e = s;
                    else if (!_warnTokens) e = CallExprX(e, a, pos);
                    else
                    {
                        List<Expr> given = [.. a];
                        e = CallExprX(e, a, pos);
                        if (given.Count == 1 && Kind(open - 1) == Tok.Ident && Named(open - 1, "move") && Moved(e)) { NoteMove(e, given[0]); PointlessMove(open); }
                        CallMade(e, given, open, pos);
                    }
                    break;
                }
                case Tok.Dot when Peek() != Tok.Star: Advance(); e = XMember(e, pos); break;
                case Tok.Arrow when Peek() != Tok.Star: Advance(); e = XMember(Arrow(e, pos), pos); break;
                case Tok.PlusPlus: Advance(); e = XIncDec(e, 1, true, pos); break;
                case Tok.MinusMinus: Advance(); e = XIncDec(e, -1, true, pos); break;
                default: return e;
            }
        }
    }

    private Expr InitClause() => K == Tok.LBrace ? BracedList() : XAssignment();

    private Expr Subscript(Expr e, List<Expr> i, int pos)
    {
        if (e.Kind == ExprKind.Ovl) e = Single(e);
        if (IsClass(e.Ty) || i.Exists(x => x.Kind is not (ExprKind.List or ExprKind.Ovl) && IsClass(x.Ty)))
        {
            if (IsClass(e.Ty))
            {
                Complete(e.Ty);
                if (e.Kind == ExprKind.Obj) e = Materialize(e);
                if (MemberOf(e.Ty, N("operator[]")) is { Kind: SK.Func } m)
                {
                    var l = new List<Cand>();
                    Gather(l, m.Fns, m.Tmpls, i, e, null, pos, default);
                    Cand? c = BestOf(l, out bool amb);
                    if (c != null) { CheckAccess(c.F.X!.Cls!, c.F.X.Access, pos, c.F, e.Ty); return BuildCall(c.F, e, i, pos); }
                    if (amb) throw Err(pos, "ambiguous overload for 'operator[]'");
                    if (i.Count != 1 || !BuiltinFits([e])) throw Err(pos, $"no match for 'operator[]' (operand types are '{TypeText(e.Ty)}' and '{ArgTexts(i)}')");
                }
                e = ScalarOperand(e, "[]", pos, i.Count == 1 ? i[0].Ty.IsPtr ? CType.Long : CType.Void.Ptr : null);
            }
            if (i.Count == 1 && i[0].Kind is not (ExprKind.List or ExprKind.Ovl) && IsClass(i[0].Ty)) i[0] = ScalarOperand(i[0], "[]", pos, CType.Long);
        }
        if (i.Count != 1) throw Err(pos, "a built-in subscript takes one operand");
        if (e.Ty.IsVector) return VectorElement(IsLv(e) ? Lvalued(e) : XRvalue(e), XRvalue(i[0]), pos);
        bool xv = e.Ty.Kind == TypeKind.Array && !IsLv(e);
        if (xv) e = Materialize(e);
        Expr a = XRvalue(e), b = XRvalue(i[0]);
        Expr? first = null;
        if (HasEffects(a) && HasEffects(b) && !IsClass(a.Ty)) { var (set, v) = Once(a); (first, a) = (set, VarRef(v, pos)); }
        if (!a.Ty.IsPtr) (a, b) = (b, a);
        if (!a.Ty.IsPtr || !b.Ty.IsInteger || b.Ty.Enum is { Scoped: true }) throw Err(pos, $"invalid types '{TypeText(e.Ty)}[{ArgTexts(i)}]' for array subscript");
        if (IsClass(a.Ty.Base!)) Complete(a.Ty.Base!);
        Expr p = Binary(ExprKind.Add, a, Promo(b), pos);
        CType t = p.Ty.Base!;
        if (first != null) p = new Expr(ExprKind.Comma, p.Ty, pos) { A = first, B = p };
        return p.Kind == ExprKind.AddrOf && SameType(p.A!.Ty, t) ? p.A! : new Expr(ExprKind.Deref, t, pos) { A = p, XVal = xv };
    }

    private Expr Arrow(Expr e, int pos)
    {
        for (int n = 0; e.Kind != ExprKind.Ovl && IsClass(e.Ty); n++)
        {
            if (n > 50) throw Err(pos, "'operator->' goes round in circles");
            e = UserOp("->", [e.Kind == ExprKind.Obj ? Materialize(e) : e], pos) ?? throw Err(pos, $"base operand of '->' has non-pointer type '{TypeText(e.Ty)}'");
        }
        if (e.Kind == ExprKind.Ovl) e = Single(e);
        e = XRvalue(e);
        if (!e.Ty.IsPtr) throw Err(pos, $"base operand of '->' has non-pointer type '{TypeText(e.Ty)}'");
        if (e.Kind == ExprKind.AddrOf && SameType(e.A!.Ty, e.Ty.Base!)) return e.A!;
        return new Expr(ExprKind.Deref, e.Ty.Base!, pos) { A = e };
    }

    /// <summary>After '.' or '->': the member that is named.</summary>
    private Expr XMember(Expr o, int pos)
    {
        if (o.Kind == ExprKind.Ovl) o = Single(o);
        if (o.Kind == ExprKind.List) throw Err(pos, "a member of a braced list");
        o = Lvalued(o);
        bool tmpl = AcceptX(Kw.Template);
        if (o.Ty.IsVector && IsName && _names.Name(_t[_i].Sym) is "__ftl_v" or "__ftl_vy" or "__ftl_vz") return MakeMember(o, Ident(), pos);
        if (!IsClass(o.Ty)) return o.Ty.IsPtr && XKw == Kw.Operator ? PointerOperator(o, pos) : PseudoDtor(o, pos);
        Complete(o.Ty);
        if (o.Kind == ExprKind.Obj) o = Materialize(o);
        int at = P;
        if (K == Tok.Tilde) { ReadDtorName(); return DtorSet(o, pos); }
        // A qualified name says where to look.
        if (K == Tok.ColonColon || (IsName && (_t[_i + 1].Kind == Tok.ColonColon || (_t[_i + 1].Kind == Tok.Lt && MemberOf(o.Ty, _t[_i].Sym) is not { Tmpls: not null } && OpensAngle(_i + 1) && _t[SkipAngles(_i + 1)].Kind == Tok.ColonColon))))
        {
            NameRef r = QualifiedMember(o.Ty);
            if (r.Dtor) return DtorSet(o, pos, true);
            CType? home = r.In?.Cls;
            if (r.S == null || home == null) throw Err(at, $"'{TypeText(o.Ty)}' has no member named '{_names.Name(r.Name)}'");
            return MemberIs(r.S, IsClass(home) && home.Struct != o.Ty.Struct && r.S.Kind is SK.Func or SK.Field && DerivedFrom(o.Ty, home) ? AsBase(o, home, at) : o, r.Args, r.Name, true, at);
        }
        if (_warn) NoteContainer(o);
        int name;
        if (XKw == Kw.Operator)
        {
            var r = new NameRef();
            Advance();
            name = OperatorId(r, Info(o.Ty).Scope);
            if (r.ConvTy != null)
            {
                Func f = ConversionTo(o.Ty, r.ConvTy, at) ?? throw Err(at, $"'{TypeText(o.Ty)}' has no conversion to '{TypeText(r.ConvTy)}'");
                return new Expr(ExprKind.Ovl, OvlTy, at) { X = new ExprInfo { Fns = [f], Obj = o, Named = f.X!.Cls, Name = f.X.Name, NoAdl = true } };
            }
        }
        else { if (!IsName) throw Err($"expected a member's name before {Shown()}"); name = _t[_i].Sym; Advance(); }
        Sym s = MemberOf(o.Ty, name) ?? throw Err(at, $"'{TypeText(o.Ty)}' has no member named '{_names.Name(name)}'");
        TArg[]? args = K == Tok.Lt && (tmpl || s.Tmpls != null) && s.Kind == SK.Func ? ReadArgs() : null;
        if (s.Kind == SK.Template && s.T!.Kind == TK.Var && K == Tok.Lt) return NameVar(InstVar(s.T, ReadArgs(), at), at);
        return MemberIs(s, o, args, name, false, at);
    }

    private NameRef QualifiedMember(CType cls)
    {
        // Names here are looked up in the class first, then where the expression is.
        Scope old = _scope;
        if (K == Tok.Ident && MemberOf(cls, _t[_i].Sym) is not null) _scope = Info(cls).Scope;
        try { return ReadName(false); }
        finally { _scope = old; }
    }

    private Expr MemberIs(Sym s, Expr o, TArg[]? args, int name, bool qualified, int pos)
    {
        CType owner = s.Owner.Kind == ScopeKind.Class ? s.Owner.Cls! : o.Ty;
        if (s.Kind != SK.Func && s.Access != 0) CheckAccess(owner, s.Access, pos, _names.Name(name), o.Ty);
        switch (s.Kind)
        {
            case SK.Field: return FieldAccess(o, s, pos);
            case SK.Func: return new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Fns = s.Fns, Tmpls = s.Tmpls, Obj = o, Named = owner, Name = name, Targs = args, Qualified = qualified, NoAdl = true } };
            case SK.Var: { Expr v = NameVar(s.V!, pos); return HasEffects(o) ? Before(Discarded(o), v) : v; }
            case SK.Value: return CopyLvalue(s.Val!, pos);
        }
        throw Err(pos, $"invalid use of '{TypeText(o.Ty)}::{_names.Name(name)}'");
    }

    private Expr FieldAccess(Expr o, Sym s, int pos)
    {
        CType home = s.Owner.Kind == ScopeKind.Class ? s.Owner.Cls! : s.InClass!;
        if (s.Using) home = s.InClass ?? home;
        if (IsClass(o.Ty) && o.Ty.Struct != home.Struct && !IsWithin(home, s.Fld!)) home = s.InClass!;
        if (o.Ty.Struct != home.Struct) o = AsBase(o, home, pos, false);
        return Descend(o, s.Fld!, pos) ?? throw Err(pos, $"no member '{_names.Name(s.Fld!.Name)}' here");
    }

    private static bool IsWithin(CType c, Field f) => OffsetIn(c, f) >= 0;

    private Expr? Descend(Expr o, Field f, int pos)
    {
        foreach (Field g in o.Ty.Struct!.Fields)
        {
            if (g == f) return FieldOf(o, g, pos);
            if (g.Name == 0 && IsClass(g.Ty) && g.X is { IsBase: false } && IsWithin(g.Ty, f)) return Descend(FieldOf(o, g, pos), f, pos);
        }
        return null;
    }

    /// <summary>it.operator*(): the library's iterators are pointers.</summary>
    private Expr PointerOperator(Expr o, int pos)
    {
        Advance();
        string op = _names.Name(OperatorId(new NameRef(), null))["operator".Length..];
        Expect(Tok.LParen);
        List<Expr> a = Nested(() => ListOf(Tok.RParen, InitClause));
        return (op, a.Count) switch
        {
            ("->", 0) => XRvalue(o),
            ("*", 0) => new Expr(ExprKind.Deref, o.Ty.Base!, pos) { A = XRvalue(o) },
            ("++" or "--", <= 1) => XIncDec(o, op == "++" ? 1 : -1, a.Count == 1, pos),
            ("[]", 1) => Subscript(o, a, pos),
            (_, 1) => XBinaryOp(op, o, a[0], pos),
            _ => throw Err(pos, $"'{TypeText(o.Ty)}' has no 'operator{op}'"),
        };
    }

    private Expr PseudoDtor(Expr o, int pos)
    {
        // p->~T(), p->T::~T()
        int save = _i;
        while (IsName && (_t[_i + 1].Kind == Tok.ColonColon || _t[_i + 1].Kind == Tok.Lt)) { if (_t[_i + 1].Kind == Tok.Lt) _i = SkipAngles(_i + 1) - 1; Advance(); Advance(); }
        if (K != Tok.Tilde) { _i = save; throw Err(pos, $"request for member {Shown()} in something of non-class type '{TypeText(o.Ty)}'"); }
        ReadDtorName();
        return new Expr(ExprKind.Pseudo, OvlTy, pos) { A = o };
    }

    private void ReadDtorName()
    {
        Advance();
        if (XKw == Kw.Decltype) { ReadName(true); return; }
        if (IsName) { Advance(); if (K == Tok.Lt) { _i = SkipAngles(_i) - 1; Advance(); } if (K == Tok.ColonColon) { Advance(); ReadDtorName2(); } return; }
        if (K == Tok.Ident) { Advance(); return; }
        throw Err($"expected a type after '~' before {Shown()}");
    }

    private void ReadDtorName2() { if (K == Tok.Tilde) Advance(); if (IsName) Advance(); }

    private Expr DtorSet(Expr o, int pos, bool direct = false)
    {
        Func d = Info(o.Ty).Dtor!;
        return new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Fns = [d], Obj = o, Named = o.Ty, Name = N("~"), Qualified = direct, NoAdl = true, Dtor = true } };
    }

    /// <summary>x.~T() written out.</summary>
    private Expr? SpecialCall(Expr e, List<Expr> args, int pos)
    {
        if (e.X is not { Dtor: true, Obj: { } o }) return null;
        if (args.Count > 0) throw Err(pos, "a destructor takes no arguments");
        Func d = e.X.Fns![0];
        if (d.X!.Deleted) throw Err(pos, $"use of deleted function '{Pretty(d)}'");
        CheckAccess(d.X.Cls!, d.X.Access, pos, d);
        if (d.X.Virtual && !e.X.Qualified && !(o is { Kind: ExprKind.Var })) return VirtualDestroy(AddrOf(o, pos), o.Ty.Unq, 0, pos);
        if (Info(o.Ty).TrivialDtor) return Discarded(o);
        return DtorCall(AddrOf(o, pos), o.Ty, pos, true);
    }

    // ---- primary ----

    private Expr XPrimary()
    {
        int pos = P;
        Token t = _t[_i];
        switch (K)
        {
            case Tok.Num or Tok.Char or Tok.Str: return XLiteral();
            case Tok.EmbedData: ExpandEmbed(); return XLiteral();
            case Tok.LParen:
            {
                if (Peek() == Tok.LBrace)
                {
                    Advance();
                    Expr s = XStatementExpr(pos);
                    Expect(Tok.RParen);
                    return s;
                }
                if (PacksAround() && IsFold(_i + 1, Matching(_i))) return Fold();
                Advance();
                Expr e = Nested(XExpression);
                Expect(Tok.RParen);
                if (e.Kind is not (ExprKind.Ovl or ExprKind.List)) { if (e.X == null) e.X = new ExprInfo { Paren = true }; else { e.X.Paren = true; e.X.IdExpr = false; e.X.MemberOf = null; } }
                return e;
            }
            case Tok.LBracket: return Lambda();
            case Tok.LBrace: throw Err("a braced list where an expression is needed");
            case Tok.ColonColon or Tok.Tilde: break;
            case Tok.Ident: break;
            default: throw Err(pos, $"expected primary-expression before {Shown()}");
        }
        if (K == Tok.Tilde) throw Err(pos, "expected primary-expression before '~'");
        switch (XKw)
        {
            case Kw.CxxCount: break;
            case Kw.True: Advance(); return IntLit(1, pos, CType.Bool);
            case Kw.False: Advance(); return IntLit(0, pos, CType.Bool);
            case Kw.Nullptr: Advance(); return new Expr(ExprKind.Int, CType.NullPtr, pos);
            case Kw.This:
                Advance();
                return ThisExpr(pos);
            case Kw.StaticCast or Kw.ConstCast or Kw.ReinterpretCast or Kw.DynamicCast: return NamedCast();
            case Kw.Typeid: return TypeidExpr();
            case Kw.Requires: return RequiresExpr();
            case Kw.Operator: return IdExpr();
            case Kw.Decltype:
            {
                int save = _i;
                NameRef r = ReadName(false);
                if (r.Ty != null && r.S == null && r.Qualified == false) return Functional(r.Ty, pos);
                _i = save;
                return IdExpr();
            }
            case Kw.Generic: throw Err(pos, "_Generic is not C++");
            default:
                if (XStartsType()) { CType ty = SimpleType(); return Functional(ty, pos); }
                throw Err(pos, $"expected primary-expression before {Shown()}");
        }
        if (t.Kind == Tok.Ident)
        {
            ReadOnlySpan<byte> n = _names.Bytes(t.Sym);
            if (n.Length > 2 && n[0] == '_' && n[1] == '_' && SpecialName(_names.Name(t.Sym), pos) is { } b) return b;
        }
        return IdExpr();
    }

    private Expr ThisExpr(int pos)
    {
        if (_this == null) throw Err(pos, "invalid use of 'this' outside a non-static member function");
        return AsValueOf(CopyLvalue(_this, pos));
    }

    /// <summary>A type of one word or name, before '(' or '{'.</summary>
    private CType SimpleType()
    {
        XSpec s = XSpecifiers(typeOnly: true);
        if (s.Ctad != null) return new CType(TypeKind.Auto) { X = new CxxType { Tmpl = s.Ctad } };
        return s.Ty;
    }

    /// <summary>alloca, which is a macro in C's headers: at the '(' after the name that nothing else has.</summary>
    private Expr? Alloca() { _i--; return TryBuiltin("alloca", P); }

    private Expr IdExpr()
    {
        int pos = P;
        if ((_t[_i].Flags & TokFlags.Constant) != 0 && K == Tok.Ident && Find(_t[_i].Sym) == null && HeaderConstant(_t[_i], pos) is { } constant) { Advance(); return constant; }
        NameRef r = ReadName(false);
        if (r.Val != null) return r.Val;
        if (r.IsConcept) throw Err(pos, $"a concept without its arguments");
        if (r.Dtor) { if (_this != null) return DtorSet(DerefOf(ThisExpr(pos), pos), pos); throw Err(pos, "a destructor's name alone"); }
        if (r.ConvTy != null) { if (_this == null) throw Err(pos, "a conversion function's name alone"); CType c = NoRef(DerefOf(ThisExpr(pos), pos).Ty); Func f = ConversionTo(c, r.ConvTy, pos) ?? throw Err(pos, "no such conversion"); return new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Fns = [f], Obj = DerefOf(ThisExpr(pos), pos), Named = f.X!.Cls, Name = f.X.Name, NoAdl = true, Implicit = true } }; }
        if (r.Ty != null) return Functional(r.Ty, pos);
        if (r.T is { Kind: TK.Class or TK.Alias } ct) return Functional(new CType(TypeKind.Auto) { X = new CxxType { Tmpl = ct } }, pos);
        Sym? s = r.S;
        if (s == null)
        {
            string n = _names.Name(r.Name);
            if (K == Tok.LParen || (K == Tok.Lt && OpensAngle(_i)))
            {
                // Found by its arguments, or C's, or not at all.
                if (r.In is null or { Root: true } && n.StartsWith("__builtin_", StringComparison.Ordinal) && _prog.Runtime.TryGetValue(n[10..], out Func? rf))
                {
                    rf.X ??= new FuncInfo { Scope = _root, CLinkage = true, Name = N(rf.Name) };
                    return new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Fns = [rf], Name = rf.X.Name, NoAdl = true } };
                }
                if (n == "alloca" && K == Tok.LParen && !r.Qualified && Alloca() is { } room) return room;
                if (!r.Qualified) return new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Name = r.Name, Targs = K == Tok.Lt ? ReadArgs() : null } };
            }
            if (r.In is { Kind: ScopeKind.Class } hc) throw Err(pos, $"'{n}' is not a member of '{TypeText(hc.Cls!)}'");
            throw Err(pos, r.Qualified ? $"'{n}' is not a member of '{(r.In == null || r.In.Root ? "::" : ScopeText(r.In).TrimEnd(':'))}'" : Undeclared(n, pos).Diagnostic.Message);
        }
        switch (s.Kind)
        {
            case SK.Var: return s.V!.X?.Cls == null || r.Qualified || true ? _contract != null ? ContractVar(s.V, pos) : NameVar(s.V, pos) : throw Err(pos, "");
            case SK.Value: return s.Val != null ? CopyLvalue(s.Val, pos) : throw Err(pos, $"'{_names.Name(r.Name)}' depends on a template parameter");
            case SK.Field: return ImplicitField(s, r, pos);
            case SK.Func:
            {
                var x = new ExprInfo { Fns = s.Fns, Tmpls = s.Tmpls, Targs = r.Args, Name = r.Name, Qualified = r.Qualified };
                if (s.Owner.Kind == ScopeKind.Class)
                {
                    x.Named = r.In is { Kind: ScopeKind.Class } inside ? inside.Cls : s.Owner.Cls;
                    x.NoAdl = true;
                    if (_this != null)
                    {
                        CType own = _this.Ty.Base!;
                        if (own.Struct == s.Owner.Cls!.Struct || DerivedFrom(own, s.Owner.Cls)) {
                            x.Obj = DerefOf(ThisExpr(pos), pos);
                            x.Implicit = true;
                            if (r.In is { Kind: ScopeKind.Class, Cls: { } via } && via.Struct != own.Struct && via.Struct != s.Owner.Cls.Struct && BasePath(own, via, out _) == 1) x.Obj = AsBase(x.Obj, via, pos, false);
                        }
                    }
                }
                else if (s.Owner.Kind == ScopeKind.Block && !s.Using) x.NoAdl = true;       // (a function declared there, not one that 'using' names)
                else if (_sees != int.MaxValue && s.Fns is { Count: > 1 } && s.Fns.Exists(f => f.X!.Seq > _sees))
                {
                    var l = s.Fns.FindAll(f => f.X!.Seq <= _sees);
                    if (l.Count > 0 || s.Tmpls is { Count: > 0 }) x.Fns = l;
                }
                else if (_sees != int.MaxValue && s.Fns is [{ X: { } x0 }] && x0.Seq > _sees && s.Tmpls is { Count: > 0 }) x.Fns = null;
                if (_sees != int.MaxValue && s.Owner.Kind == ScopeKind.Namespace && x.Tmpls is { } ts && ts.Exists(Later) && (x.Fns is { Count: > 0 } || !ts.TrueForAll(Later))) x.Tmpls = ts.FindAll(t => !Later(t));
                bool Later(Template t) => !t.Lib && t.Seq > _sees;
                return new Expr(ExprKind.Ovl, OvlTy, pos) { X = x };
            }
            case SK.Namespace: throw Err(pos, $"expected primary-expression; '{_names.Name(r.Name)}' is a namespace");
        }
        throw Err(pos, $"'{_names.Name(r.Name)}' cannot be used here");
    }

    private Expr ImplicitField(Sym s, NameRef r, int pos)
    {
        CType home = s.Owner.Cls ?? s.InClass!;
        if (_this != null && IsClass(_this.Ty.Base!) && (_this.Ty.Base!.Struct == home.Struct || DerivedFrom(_this.Ty.Base, home)))
        {
            Expr o = DerefOf(ThisExpr(pos), pos);
            // The class that is named decides which of several bases is meant.
            if (r.In is { Kind: ScopeKind.Class, Cls: { } via } && via.Struct != o.Ty.Struct && via.Struct != home.Struct && BasePath(_this.Ty.Base, via, out _) == 1) o = AsBase(o, via, pos, false);
            Expr e = FieldAccess(o, s, pos);
            (e.X ??= new ExprInfo()).IdExpr = true;
            if (r.Qualified) e.X.MemberOf = OffsetIn(home, s.Fld!) >= 0 ? home : s.InClass;
            return e;
        }
        // Only its type counts, or it is the operand of '&'.
        if (_unevaluated > 0 || r.Qualified)
        {
            if (!IsClass(home)) throw Err(pos, "invalid use of a member");
            Expr e = Descend(new Expr(ExprKind.Deref, Info(home).Ty, pos) { A = new Expr(ExprKind.Int, Info(home).Ty.Ptr, pos) }, s.Fld!, pos)!;
            e.X = new ExprInfo { MemberOf = home, IdExpr = true, RefTy = IsRef(s.Fld!.Ty) ? s.Fld.Ty : null };
            if (IsRef(s.Fld.Ty)) e.Fld = s.Fld;
            if (_unevaluated == 0 && !(_i >= 0 && r.Qualified)) throw Err(pos, $"invalid use of non-static data member '{_names.Name(r.Name)}'");
            return e;
        }
        throw Err(pos, $"invalid use of non-static data member '{TypeText(home)}::{_names.Name(r.Name)}'");
    }

    /// <summary>T(args), T{args}, and for a class template's name what is deduced.</summary>
    private Expr Functional(CType t, int pos)
    {
        if (K == Tok.LBrace)
        {
            Expr l = Nested(BracedList);
            if (t.Kind == TypeKind.Auto) t = t.X!.Tmpl != null ? DeduceClass(t.X.Tmpl, [.. l.Args], true, pos) : Decayed(l.Args is [{ } o] ? Settled(o).Ty : throw Err(pos, "auto{} takes one expression"));
            return BraceTemp(t, l, pos);
        }
        if (K != Tok.LParen) throw Err(pos, $"expected '(' or '{{' after a type before {Shown()}");
        if (_deprecated.Count > 0) DeprecatedClass(t, pos);
        Advance();
        List<Expr> a = Nested(() => ListOf(Tok.RParen, InitClause));
        if (t.Kind == TypeKind.Auto) t = t.X!.Tmpl != null ? DeduceClass(t.X.Tmpl, a, false, pos) : Decayed(a is [{ } o] ? Settled(o).Ty : throw Err(pos, "auto() takes one expression"));
        return Construct(t, a, pos);
    }

    private Expr Construct(CType t, List<Expr> a, int pos)
    {
        if (IsClass(t))
        {
            Expr o = a.Count == 1 && a[0].Kind != ExprKind.List ? ExplicitCast(a[0], t, pos, true) : ConstructObj(t, a, pos, true);
            if (o.Kind == ExprKind.Obj) o.Ty = t;       // const T() is const
            return o;
        }
        if (a.Count == 1) return ExplicitCast(a[0], t, pos, true);
        if (a.Count > 1) { if (t.Kind == TypeKind.Array) return ArrayTemp(t.Count < 0 ? CType.ArrayOf(t.Base!, a.Count) : t, new Expr(ExprKind.List, ListTy, pos) { Args = [.. a], X = new ExprInfo { Paren = true } }, pos); throw Err(pos, $"too many initializers for '{TypeText(t)}'"); }
        if (t.Kind == TypeKind.Void) return new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) };
        if (IsRef(t)) throw Err(pos, "value-initialization of a reference");
        if (t.Kind == TypeKind.Array) return ArrayTemp(t, new Expr(ExprKind.List, ListTy, pos), pos);
        return ZeroOf(t.Unq, pos);
    }

    /// <summary>T{...} as an expression.</summary>
    private Expr BraceTemp(CType t, Expr l, int pos)
    {
        if (IsRef(t))
        {
            Expr p = Coerce(l, t, pos, true);
            return new Expr(ExprKind.Deref, t.Base!, pos) { A = p, XVal = t.Kind == TypeKind.RRef };
        }
        if (t.Kind == TypeKind.Array) return ArrayTemp(t.Count < 0 ? SizedBy(t, l, pos) : t, l, pos);
        if (t.Kind == TypeKind.Void) return new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) };
        Expr o = ListInit(t.Unq, l, pos, true);
        if (o.Kind == ExprKind.Obj) o.Ty = t;
        return o;
    }

    /// <summary>An array as a temporary: an xvalue.</summary>
    private Expr ArrayTemp(CType t, Expr l, int pos)
    {
        Var v = NewTemp(t, pos);
        v.Ty = t;
        Expr init = AggregateAt(t, VarRef(v, pos), l, pos);
        if (Destroy(VarRef(v, pos), pos) is { } d) { init = MakeLive(init, d); init.V = v; }
        return new Expr(ExprKind.Deref, t, pos) { A = new Expr(ExprKind.Comma, t.Ptr, pos) { A = init, B = AddrOfVar(v, pos) }, XVal = true, X = new ExprInfo { Temp = v } };
    }

    // ---- literals ----

    private static CType CharTy(char prefix) => prefix switch { 'L' => CType.WChar, 'U' => CType.Char32, 'u' => CType.Char16, '8' => CType.Char8, _ => CType.Char };

    private static int SuffixAt(ReadOnlySpan<byte> s, byte quote)
    {
        int e = s.LastIndexOf(quote) + 1;
        return e < s.Length ? e : -1;
    }

    private Expr XLiteral()
    {
        int pos = P;
        Token t = _t[_i];
        if (K == Tok.Num)
        {
            ReadOnlySpan<byte> s = _names.Bytes(t.Sym);
            if (Literals.ParseNumber(s) is not null && !(s.Length > 1 && s[^1] is (byte)'s' or (byte)'d' && !(s[0] == '0' && s[1] is (byte)'x' or (byte)'X')) && !Imaginary(s))
            {
                Expr n = Primary();
                if (n is { Kind: ExprKind.Int, I: 0 } && s is [(byte)'0', ..]) n.X = new ExprInfo { NullLit = true };
                return n;
            }
            Advance();
            return NumberWithSuffix(_names.Name(t.Sym), pos);
        }
        if (K == Tok.Char)
        {
            Advance();
            ReadOnlySpan<byte> s = _names.Bytes(t.Sym);
            int e = SuffixAt(s, (byte)'\'');
            string? suf = e < 0 ? null : Encoding.UTF8.GetString(s[e..]);
            if (e >= 0) s = s[..e];
            int v = Literals.CharValue(s, out char prefix);
            CType ty = CharTy(prefix);
            // Several characters make an int.
            if (prefix == '\0' && MultiChar(s)) ty = CType.Int;
            Expr r = IntLit(Wrap(v, ty.Kind == TypeKind.WChar ? CType.Int : ty.Kind == TypeKind.Char32 ? CType.UInt : ty.Kind == TypeKind.Char8 ? CType.UChar : ty.Kind == TypeKind.Char16 ? CType.UShort : ty), pos, ty);
            return suf == null ? r : Udl(suf, [r], pos);
        }
        // Strings: pieces next to each other are one.
        char pre = '\0';
        string? us = null;
        for (int i = _i; _t[i].Kind == Tok.Str; i++)
        {
            ReadOnlySpan<byte> s = _names.Bytes(_t[i].Sym);
            if (Literals.StringPrefix(s) is var p && p != '\0' && p != 'R') pre = p;
            if (SuffixAt(s, (byte)'"') is > 0 and var e) us = Encoding.UTF8.GetString(s[e..]);
        }
        CType el = CharTy(pre);
        int width = (int)el.Size;
        var bytes = new List<byte>();
        for (; K == Tok.Str; Advance())
        {
            ReadOnlySpan<byte> s = _names.Bytes(_t[_i].Sym);
            if (SuffixAt(s, (byte)'"') is > 0 and var e) s = s[..e];
            Literals.DecodeString(s, width, bytes);
        }
        int len = bytes.Count / width;
        for (int k = 0; k < width; k++) bytes.Add(0);
        Expr str = MakeString([.. bytes], el.With(Quals.Const), pos);
        str.X = new ExprInfo { StrLit = true };
        return us == null ? str : Udl(us, [str, IntLit(len, pos, CType.ULong)], pos);
    }

    private static bool MultiChar(ReadOnlySpan<byte> s)
    {
        s = s[1..^1];
        if (s.Length <= 1) return false;
        if (s[0] != '\\') return s[0] < 0x80 || s.Length > 4;
        if (s.Length == 2) return false;
        return s[1] switch { (byte)'x' or (byte)'u' or (byte)'U' or (byte)'N' or (byte)'o' => s[2..].IndexOf((byte)'\\') >= 0, >= (byte)'0' and <= (byte)'7' => s.Length > 4 || s[1..].IndexOfAnyExceptInRange((byte)'0', (byte)'7') >= 0, _ => true };
    }

    /// <summary>2.0i and the like when the operators of &lt;complex&gt; are seen; else GNU's complex numbers.</summary>
    private bool Imaginary(ReadOnlySpan<byte> s)
    {
        int k = s.IndexOf((byte)'i');
        return k > 0 && !s.StartsWith("0x"u8) && s[k..] is [(byte)'i'] or [(byte)'i', (byte)'f' or (byte)'l'] && Find(N("operator\"\"" + Encoding.ASCII.GetString(s[k..]))) != null;
    }

    private Expr NumberWithSuffix(string s, int pos)
    {
        // The longest part that is a number and leaves an operator's name.
        bool hex = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        int k = 0;
        bool flt = false;
        for (; k < s.Length; k++)
        {
            char c = s[k];
            if (char.IsAsciiDigit(c) || c == '\'' || (k == 1 && c is 'x' or 'X' or 'b' or 'B' && s[0] == '0') || (hex && char.IsAsciiHexDigit(c))) continue;
            if (c == '.') { flt = true; continue; }
            if (!hex && c is 'e' or 'E' && k + 1 < s.Length && (char.IsAsciiDigit(s[k + 1]) || (s[k + 1] is '+' or '-' && k + 2 < s.Length && char.IsAsciiDigit(s[k + 2])))) { flt = true; k++; continue; }
            if (hex && c is 'p' or 'P') { flt = true; k++; continue; }
            break;
        }
        string num = s[..k], suf = s[k..];
        Number? parsed = Literals.ParseNumber(Encoding.ASCII.GetBytes(num));
        if (suf.Length == 0) throw Err(pos, $"invalid number '{s}'");
        int name = N("operator\"\"" + suf);
        Sym? y = Find(name);
        if (y == null)
        {
            if (Literals.ParseNumber(Encoding.ASCII.GetBytes(s)) is { } plain) { _i--; Expr e = Primary(); return e; }
            throw Err(pos, $"unable to find numeric literal operator 'operator\"\"{suf}'");
        }
        Expr? v = parsed is not { } n ? null : flt ? Literal(Exactly(num), CType.LDouble, pos) : IntLit((long)(ulong)n.Int, pos, CType.ULLong);
        foreach (bool raw in (ReadOnlySpan<bool>)[false, true])
            foreach (Func f in y.Fns ?? [])
                if (f.Ty.Params is [{ } p])
                {
                    if (raw && p.IsPtr) return BuildCall(f, null, [MakeString([.. Encoding.ASCII.GetBytes(num), 0], CType.Char.With(Quals.Const), pos)], pos);
                    if (!raw && v != null && p.Kind == (flt ? TypeKind.LDouble : TypeKind.ULLong)) return BuildCall(f, null, [v], pos);
                }
        if (y.Tmpls != null)
        {
            TArg[] cs = [.. num.Select(c => TArg.Value(CType.Char, c))];
            if (Resolve(null, y.Tmpls, [], null, cs, pos, default, out _) is { } c0) return BuildCall(c0.F, null, [], pos);
        }
        throw Err(pos, $"unable to find numeric literal operator 'operator\"\"{suf}'");
    }

    private static Const Exactly(string num) => Literals.ParseNumber(Encoding.ASCII.GetBytes((num.Contains('.') || num.Contains('e') || num.Contains('E') || num.Contains('p') ? num : num + ".") + "L")) is { } n ? n.Value : default;

    private Expr Udl(string suffix, List<Expr> args, int pos)
    {
        Sym? y = Find(N("operator\"\"" + suffix));
        if (y == null) throw Err(pos, $"unable to find literal operator 'operator\"\"{suffix}'");
        Cand? c = y.Fns != null ? Resolve(y.Fns, null, args, null, null, pos, default, out _) : null;
        if (c == null && args.Count == 2 && y.Tmpls != null)
            foreach (Template t in y.Tmpls)
                if (t.Params is [{ Kind: 1 }, ..] && InstFunc(t, FixArgs(t, [new TArg { Raw = args[0], VTy = args[0].Ty }], pos), pos) is { } f) return BuildCall(f, null, [], pos);
        if (c == null) throw Err(pos, $"unable to find literal operator 'operator\"\"{suffix}' with these arguments");
        return BuildCall(c.F, null, args, pos);
    }

    // ---- folds ----

    private Expr Fold()
    {
        int pos = P, open = _i, close = Matching(open), dots = open + 1;
        while (_t[dots].Kind != Tok.Ellipsis) { if (_t[dots].Kind is Tok.LParen or Tok.LBrace or Tok.LBracket) dots = Matching(dots); dots++; }
        bool left = dots == open + 1;
        string OpAt(ref int i, bool before)
        {
            // The operator's tokens next to the '...'.
            if (before)
            {
                i = dots - 1;
                Tok k = _t[i].Kind, p = _t[i - 1].Kind;
                if (k is Tok.Gt or Tok.Ge && p == Tok.Gt && (_t[i].Flags & TokFlags.Glued) != 0) { i--; return k == Tok.Gt ? ">>" : ">>="; }
                if (k == Tok.Star && p is Tok.Dot or Tok.Arrow) { i--; return p == Tok.Dot ? ".*" : "->*"; }
            }
            else
            {
                Tok k = _t[dots + 1].Kind, q = _t[dots + 2].Kind;
                i = dots + 2;
                if (k == Tok.Gt && q is Tok.Gt or Tok.Ge && (_t[dots + 2].Flags & TokFlags.Glued) != 0) { i++; return q == Tok.Gt ? ">>" : ">>="; }
                if (k is Tok.Dot or Tok.Arrow && q == Tok.Star) { i++; return k == Tok.Dot ? ".*" : "->*"; }
            }
            return Encoding.UTF8.GetString(Lexer.Spelling(_t[before ? i : dots + 1].Kind));
        }
        int opEnd = 0, opStart = 0;
        string op;
        List<Expr> items = [];
        Expr? init = null;
        List<Expr> Items(int from, int to)
        {
            var l = new List<Expr>();
            Expand(PacksIn(from, to) ?? throw Err(pos, "operand of fold expression has no unexpanded parameter packs"), () => { _i = from; l.Add(IsX(Kw.CoYield) ? CoYield() : XCastExpr()); if (_i != to) throw Err("expected ')' after a fold expression"); });
            return l;
        }
        Expr One(int from, int to) { _i = from; Expr e = XCastExpr(); if (_i != to) throw Err("binary expression in operand of fold expression"); return e; }
        bool nogt = _noGt;
        _noGt = false;
        if (left) { op = OpAt(ref opEnd, false); items = Items(opEnd, close); }
        else
        {
            op = OpAt(ref opStart, true);
            if (dots + 1 == close) { items = Items(open + 1, opStart); }
            else
            {
                OpAt(ref opEnd, false);
                if (PacksIn(open + 1, opStart) != null) { items = Items(open + 1, opStart); init = One(opEnd, close); }
                else { init = One(open + 1, opStart); items = Items(opEnd, close); left = true; }
            }
        }
        _noGt = nogt;
        _i = close;
        Advance();
        if (items.Count == 0 && init == null)
            return op switch
            {
                "&&" => IntLit(1, pos, CType.Bool), "||" => IntLit(0, pos, CType.Bool), "," => new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) },
                _ => throw Err(pos, $"fold of empty expansion over operator{op}"),
            };
        Expr r;
        if (left)
        {
            int k = 0;
            r = init ?? items[k++];
            for (; k < items.Count; k++) r = XBinaryOp(op, r, items[k], pos);
        }
        else
        {
            int k = items.Count - 1;
            r = init ?? items[k--];
            for (; k >= 0; k--) r = XBinaryOp(op, items[k], r, pos);
        }
        return r;
    }

    // ---- decltype ----

    /// <summary>decltype(e)</summary>
    private CType DecltypeOf(Expr e)
    {
        if (e.Kind == ExprKind.Ovl) e = SingleMember(e) ?? Single(e);
        if (e.X is { Paren: false } x)
        {
            if (x.RefTy != null && x.IdExpr) return x.RefTy;
            if (x.IdExpr && x.MemberOf != null) return e.Fld!.Ty;
        }
        if (e.X is not { Paren: true })
        {
            if (e.Kind == ExprKind.Var) return e.V!.X?.Declared ?? e.V.Ty;
            if (e.Kind == ExprKind.Member && e.Fld!.Name != 0) return e.Fld.Ty;
            if (e is { Kind: ExprKind.Deref, A: { Kind: ExprKind.Member, Fld: { } rf } } && IsRef(rf.Ty) && e.X?.RefTy != null) return rf.Ty;
            if (e.Kind == ExprKind.FuncRef && e.Ty.Kind == TypeKind.Func) return e.Ty;
        }
        return DecltypeParen(e);
    }

    /// <summary>decltype((e)): with its category.</summary>
    private CType DecltypeParen(Expr e)
    {
        if (e.Kind == ExprKind.Ovl) e = SingleMember(e) ?? Single(e);
        if (IsLv(e)) return RefTo(e.Ty, false);
        if (e.IsLvalue && e.XVal && e.X?.Temp == null) return RefTo(e.Ty, true);
        return e.Ty.IsScalar && e.Ty.Kind != TypeKind.Array ? e.Ty.Unq : e.Ty;
    }

    /// <summary>Between the parentheses of decltype.</summary>
    private CType DecltypeRead()
    {
        if (XKw == Kw.Auto && Peek() == Tok.RParen) { Advance(); return DeclAutoTy; }
        return Unevaluated(() => Nested(() => { Expr e = XExpression(); if (e is { Kind: ExprKind.Obj, A.Kind: not ExprKind.Call }) Complete(e.Ty); return DecltypeOf(e); }));
    }

    /// <summary>The function of an overload set that a type picks, as an expression.</summary>
    private Expr Resolve(Expr ovl, CType t, int pos) => new(ExprKind.FuncRef, (Pick(ovl, t) ?? throw NoConv(ovl, t, pos)).Ty, pos) { Fn = Pick(ovl, t) };

    // ---- exceptions: can it throw? ----

    private bool MayThrow(Expr? e)
    {
        if (e == null) return false;
        if (e.Kind == ExprKind.Unwind || (e.Throws && !(_asked && QuietCall(e)))) return true;
        if (e.Kind == ExprKind.Ovl) return false;
        if (MayThrow(e.A) || MayThrow(e.B) || MayThrow(e.C)) return true;
        foreach (Expr a in e.Args) if (MayThrow(a)) return true;
        if (e.Items != null) foreach (InitItem i in e.Items) if (MayThrow(i.Value)) return true;
        return e.Body != null && MayThrow(e.Body);
    }

    private bool MayThrow(Stmt? s)
    {
        if (s == null) return false;
        if (MayThrow(s.E) || MayThrow(s.Step) || MayThrow(s.Init) || MayThrow(s.Body) || MayThrow(s.Else) || MayThrow(s.Drop)) return true;
        if (s.Items != null) foreach (Stmt x in s.Items) if (MayThrow(x)) return true;
        return false;
    }

    private long XConstInt()
    {
        Expr e = XConditional();
        if (IsClass(e.Ty)) e = ScalarOperand(e, "constant", e.Pos, CType.Long);
        e = XRvalue(e);
        if (!e.Ty.IsInteger && e.Ty.Enum == null) throw Err(e.Pos, "an integer constant is needed here");
        if (!ConstEval(e, out Const c) || c.IsAddress) throw NotConst(e.Pos);
        return c.I;
    }
}
