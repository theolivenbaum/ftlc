using Ftlc.Support;

namespace Ftlc.Front;

public sealed partial class Parser
{
    /// <summary>Messages about an expression point to its first operand.</summary>
    private static Expr At(int pos, Expr e)
    {
        if (e.Kind is not (ExprKind.Var or ExprKind.Str or ExprKind.FuncRef) && !(e.Kind == ExprKind.Add && e.Calc != null)) e.Pos = pos;
        return e;
    }

    /// <summary>-fsanitize: expressions keep the place of their operator, which is what the program's messages give.</summary>
    public Support.Checks Checks { get; init; }

    private Expr Operation(int pos, Expr e) => Checks != 0 && !_runtime ? e : At(pos, e);

    private static void AtStore(Expr v, int pos)
    {
        while (v.Kind == ExprKind.Cast) v = v.A!;
        if (v.Calc != null) return;
        if (v.Kind is >= ExprKind.Add and <= ExprKind.Rem or ExprKind.Neg or ExprKind.Deref || (v.Kind is ExprKind.Var or ExprKind.Member && v.Ty.Kind == TypeKind.Bool)) v.Pos = pos;
    }

    /// <summary>An array of one element that ends its struct may have more, as old programs do.</summary>
    private static bool EndsStruct(Expr array) =>
        array is { Kind: ExprKind.Member, Fld: { } f, Ty.Count: <= 1 } && array.A!.Ty.Struct is { } s && s.Fields.TrueForAll(x => x.Offset <= f.Offset);

    private Expr Expression()
    {
        if (_cxx) return XExpression();
        Expr e = Assignment();
        while (K == Tok.Comma)
        {
            int pos = P;
            Advance();
            Expr r = Rvalue(Assignment());
            e = new Expr(ExprKind.Comma, r.Ty.Unq, _runtime ? pos : e.Pos) { A = Rvalue(e), B = r };
        }
        return e;
    }

    private Expr Assignment()
    {
        if (_cxx) return XRvalue(XAssignment());
        int l0 = _i;
        Expr l = Conditional();
        int pos = P, at = _i;
        ExprKind op;
        switch (K)
        {
            case Tok.Assign:
                CheckAssignable(l);
                Advance();
                Expr r = Assignment();
                if (_warn && Warns(Warn.SelfAssign)) SelfAssign(l, r, l0, at);
                if (Checks != 0) AtStore(r, pos);
                return Operation(l.Pos, MakeAssign(l, r, pos));
            case Tok.PlusEq: op = ExprKind.Add; break;
            case Tok.MinusEq: op = ExprKind.Sub; break;
            case Tok.StarEq: op = ExprKind.Mul; break;
            case Tok.SlashEq: op = ExprKind.Div; break;
            case Tok.PercentEq: op = ExprKind.Rem; break;
            case Tok.AmpEq: op = ExprKind.BitAnd; break;
            case Tok.PipeEq: op = ExprKind.BitOr; break;
            case Tok.CaretEq: op = ExprKind.BitXor; break;
            case Tok.ShlEq: op = ExprKind.Shl; break;
            case Tok.ShrEq: op = ExprKind.Shr; break;
            default: return l;
        }
        Advance();
        Expr v = Assignment();
        if (_warn && op is ExprKind.Shl or ExprKind.Shr) ShiftCount(op, l, v, at);
        return Operation(l.Pos, MakeAssignOp(op, l, v, pos));
    }

    private Expr Conditional()
    {
        if (_cxx) return XConditional();
        Expr c = BinaryExpr(1);
        if (K != Tok.Question) return c;
        int pos = P;
        Advance();
        if (Accept(Tok.Colon))
        {
            // GNU's a ?: b evaluates a once.
            c = Rvalue(c);
            if (c.Kind == ExprKind.Int) return MakeCond(c, c, Conditional(), pos);
            var (set, v) = Once(c);
            Expr r = MakeCond(VarRef(v, pos), VarRef(v, pos), Conditional(), pos);
            return new Expr(ExprKind.Comma, r.Ty.Unq, pos) { A = set, B = r };
        }
        c = Truth(c);
        // The operand that is not taken is not evaluated: nothing in it is needed.
        bool dead = c.Kind == ExprKind.Int;
        if (dead && c.I == 0) _unevaluated++;
        int a0 = _i;
        Expr a = Expression();
        int a1 = _i;
        if (dead) _unevaluated += c.I == 0 ? -1 : 1;
        Expect(Tok.Colon);
        Expr b = Conditional();
        if (dead && c.I != 0) _unevaluated--;
        if (_warn && Warns(Warn.DuplicatedBranches)) SameBranches(a0, a1, a1 + 1, _i, true);
        return MakeCond(c, a, b, pos);
    }

    /// <summary>An assignment of a value to a new temporary, and the temporary.</summary>
    private (Expr Set, Var V) Once(Expr e)
    {
        e = Rvalue(e);
        Var v = NewTemp(e.Ty, e.Pos);
        return (new Expr(ExprKind.Assign, v.Ty, e.Pos) { A = VarRef(v, e.Pos), B = e }, v);
    }

    private static Expr Then(Expr first, Expr second) => new(ExprKind.Comma, second.Ty.Unq, second.Pos) { A = first, B = second };

    private static int Precedence(Tok k, out ExprKind op)
    {
        (int p, op) = k switch
        {
            Tok.OrOr => (1, ExprKind.LogOr), Tok.AndAnd => (2, ExprKind.LogAnd), Tok.Pipe => (3, ExprKind.BitOr),
            Tok.Caret => (4, ExprKind.BitXor), Tok.Amp => (5, ExprKind.BitAnd), Tok.EqEq => (6, ExprKind.Eq), Tok.Ne => (6, ExprKind.Ne),
            Tok.Lt => (7, ExprKind.Lt), Tok.Le => (7, ExprKind.Le), Tok.Gt => (7, ExprKind.Gt), Tok.Ge => (7, ExprKind.Ge),
            Tok.Shl => (8, ExprKind.Shl), Tok.Shr => (8, ExprKind.Shr), Tok.Plus => (9, ExprKind.Add), Tok.Minus => (9, ExprKind.Sub),
            Tok.Star => (10, ExprKind.Mul), Tok.Slash => (10, ExprKind.Div), Tok.Percent => (10, ExprKind.Rem), _ => (0, ExprKind.Int),
        };
        return p;
    }

    private Expr BinaryExpr(int min)
    {
        int l0 = _i;
        Expr l = CastExpr();
        while (Precedence(K, out ExprKind op) is var p && p >= min && p > 0)
        {
            int pos = P, at = _i;
            Expr l1 = l;
            Advance();
            bool dead = false;
            if (op is ExprKind.LogAnd or ExprKind.LogOr)
            {
                l = Truth(l);
                dead = l.Kind == ExprKind.Int && (l.I != 0) == (op == ExprKind.LogOr);
            }
            if (dead) _unevaluated++;
            Expr r = BinaryExpr(p + 1);
            if (dead) _unevaluated--;
            if (_warn) BinaryWarnings(op, l1, r, l0, at);
            l = Operation(l1.Pos, Binary(op, l, r, pos));
        }
        return l;
    }

    private Expr CastExpr()
    {
        if (K == Tok.LParen && StartsType(1))
        {
            int pos = P;
            Advance();
            CType t = TypeName(out var sizes);
            Spec spec = _typeSpec;
            Expect(Tok.RParen);
            if (K == Tok.LBrace)
            {
                if (_fn != null && (spec.Static || spec.Tls))
                {
                    // One object, initialized once.
                    Func fn = _fn;
                    _fn = null;
                    Expr one = CompoundLiteral(t, pos);
                    _fn = fn;
                    one.V!.Tls = spec.Tls;
                    return Postfix(one);
                }
                if (sizes != null && t.IsVla) throw Err(pos, "a compound literal of variable-length array type");
                if (sizes != null) return Postfix(MakeDeref(After(sizes, MakeAddr(CompoundLiteral(t, pos), pos)), pos));
                return Postfix(CompoundLiteral(t, pos));
            }
            Expr e = Rvalue(CastExpr());
            if (t.Kind == TypeKind.Struct && t.Struct!.IsUnion && !CType.Same(t, e.Ty))
            {
                // GNU: a cast to a union initializes the member of that type.
                foreach (Field f in t.Struct.Fields)
                    if (CType.Same(f.Ty, e.Ty)) return MakeCompound(t, [new InitItem(f.Offset, f.Ty, null, e)], pos);
            }
            Expr r = Cast(e, t, true);
            return After(sizes, r);
        }
        return Unary();
    }

    private int _staticLiterals;    // in the initializer of a static object of a function

    private Expr CompoundLiteral(CType t, int pos)
    {
        var items = new List<InitItem>();
        long n = Initializer(t, items);
        if (t.Kind == TypeKind.Array && t.Count < 0) t = CType.ArrayOf(t.Base!, n);
        return MakeCompound(t, items, pos);
    }

    private Expr MakeCompound(CType t, List<InitItem> items, int pos)
    {
        if (_fn == null || (_staticLiterals > 0 && items.TrueForAll(i => i.Value.Kind == ExprKind.Str || Eval(i.Value, out _))))
        {
            Var g = NewStatic("compound", t, pos);
            StaticInit(g, items);
            UseVar(g);
            return new Expr(ExprKind.CompoundLit, t, pos) { V = g, Items = items };
        }
        Var v = NewTemp(t, pos);
        v.Ty = t;
        return new Expr(ExprKind.CompoundLit, t, pos) { V = v, Items = items };
    }

    private static Expr Prefix(Expr e) => e.A != null ? At(e.A.Pos, e) : e;

    private Expr Unary()
    {
        int pos = P;
        switch (K)
        {
            case Tok.LParen when StartsType(1): return CastExpr();   // a compound literal
            case Tok.PlusPlus: Advance(); return Prefix(IncDec(Unary(), 1, false, pos));
            case Tok.MinusMinus: Advance(); return Prefix(IncDec(Unary(), -1, false, pos));
            case Tok.Amp: Advance(); return Prefix(MakeAddr(CastExpr(), pos));
            case Tok.AndAnd:
            {
                Advance();
                LabelDef l = LabelNamed(Ident(), pos);
                if (_fn == null) throw Err(pos, "the address of a label outside a function");
                _fn.HasLabelAddr = true;
                if (l.AddrId < 0) { l.AddrId = _fn.AddrLabels.Count; l.Owner = _fn; _fn.AddrLabels.Add(l); }
                return new Expr(ExprKind.LabelAddr, CType.Void.Ptr, pos) { Label = l };
            }
            case Tok.Star: Advance(); return Prefix(MakeDeref(CastExpr(), pos));
            case Tok.Plus:
            {
                Advance();
                Expr e = Promote(Rvalue(CastExpr()));
                if (!e.Ty.IsArith && !e.Ty.IsComplex && !e.Ty.IsVector) throw Err(pos, $"invalid operand '{e.Ty}'");
                return e.IsLvalue ? new Expr(ExprKind.Cast, e.Ty.Unq, pos) { A = e } : e;
            }
            case Tok.Minus: Advance(); { Expr e = CastExpr(); return e.Kind is ExprKind.Int or ExprKind.Float or ExprKind.LdConst ? Negated(e, pos) : Operation(e.Pos, Negated(e, pos)); }
            case Tok.Tilde: Advance(); return Prefix(Complemented(CastExpr(), pos));
            case Tok.Bang: Advance(); return Not(CastExpr());
        }
        switch (CurKw)
        {
            case Kw.Extension: Advance(); return CastExpr();
            case Kw.Real or Kw.Imag:
            {
                bool imag = CurKw == Kw.Imag;
                Advance();
                return RealOrImag(Rvalue(CastExpr()), imag, pos);
            }
            case Kw.Sizeof or Kw.Alignof:
            {
                bool size = IsKw(Kw.Sizeof);
                Advance();
                CType t;
                Expr? e = null;
                List<Stmt>? sizes = null;
                int at = _i;
                if (K == Tok.LParen && StartsType(1))
                {
                    Advance();
                    t = TypeName(out sizes);
                    Expect(Tok.RParen);
                    if (K == Tok.LBrace)
                    {
                        _unevaluated++;
                        t = Postfix(CompoundLiteral(t, pos)).Ty;
                        _unevaluated--;
                    }
                }
                else
                {
                    _unevaluated++;
                    e = Unary();
                    _unevaluated--;
                    t = e.Ty;
                    if (_warn && size && _fn != null && e is { Kind: ExprKind.Var, Ty.Kind: TypeKind.Ptr } && Warns(Warn.SizeofPointer)) SizeofPointer(e.V!, at - 1);
                    if (e is { Kind: ExprKind.Member, Fld.BitWidth: > 0 }) throw Err(pos, "invalid application of 'sizeof' to a bit-field");
                }
                if (size && t.IsVla && e != null && _unevaluated == 0)
                {
                    // An operand of variable-length type is evaluated.
                    _i = at;
                    e = Unary();
                    t = e.Ty;
                    return e.Kind == ExprKind.Var ? SizeOf(t, pos) : Then(Cast(Rvalue(e), CType.Void), SizeOf(t, pos));
                }
                if (size) return t.IsVla ? After(sizes, SizeOf(t, pos)) : SizeOf(t, pos);
                int al = t.Kind is TypeKind.Void or TypeKind.Func ? 1 : t.Align;
                if (e is { Fn: { } fa } && t.Kind == TypeKind.Func) al = Math.Max(al, fa.Align);
                if (e is { Kind: ExprKind.Var }) al = Math.Max(al, e.V!.Align);
                return IntLit(al, pos, CType.ULong);
            }
        }
        return Postfix(Primary());
    }

    private Expr Postfix(Expr e)
    {
        while (true)
        {
            int pos = P;
            switch (K)
            {
                case Tok.LBracket:
                {
                    Advance();
                    Expr i = Expression();
                    Expect(Tok.RBracket);
                    if (_warn) ArrayBounds(e, i);
                    if (e.Ty.IsVector || i.Ty.IsVector) { e = e.Ty.IsVector ? VectorElement(e, i, pos) : VectorElement(i, e, pos); break; }
                    e = Rvalue(e);
                    i = Rvalue(i);
                    if (!e.Ty.IsPtr && !i.Ty.IsPtr) throw Err(e.Pos, $"subscripted value is not an array or pointer ('{e.Ty}')");
                    Expr sum = Binary(ExprKind.Add, e, i, pos);
                    if (Checks != 0 && e is { Kind: ExprKind.Decay, A: { Ty: { Kind: TypeKind.Array, Count: > 0 } whole } from } && sum.Kind == ExprKind.Add && !_runtime)
                        sum.Calc = EndsStruct(from) ? CType.ArrayOf(whole.Base!, 0) : whole;
                    e = Operation(e.Pos, MakeDeref(sum, pos));
                    break;
                }
                case Tok.LParen: e = CallExpr(e, pos); break;
                case Tok.Dot:
                    Advance();
                    if (Recovers && Rvalue(e).Ty is { IsPtr: true, Base.Kind: TypeKind.Struct }) throw WrongAccess(e, false, pos);
                    pos = P; e = At(e.Pos, MakeMember(e, IdentAny(), pos)); break;
                case Tok.Arrow:
                    Advance();
                    if (Recovers && e.Ty.Kind == TypeKind.Struct) throw WrongAccess(e, true, pos);
                    { Expr o = At(e.Pos, MakeDeref(e, pos)); pos = P; e = At(e.Pos, MakeMember(o, IdentAny(), pos)); } break;
                case Tok.PlusPlus: Advance(); e = Operation(e.Pos, IncDec(e, 1, true, pos)); break;
                case Tok.MinusMinus: Advance(); e = Operation(e.Pos, IncDec(e, -1, true, pos)); break;
                default: return e;
            }
        }
    }

    private int IdentAny() => Ident();

    private Expr CallExpr(Expr callee, int pos)
    {
        int open = _i;
        Expect(Tok.LParen);
        var args = new List<Expr>();
        if (K != Tok.RParen)
            do args.Add(Rvalue(Assignment())); while (Accept(Tok.Comma));
        Expect(Tok.RParen);
        if (callee is { Kind: ExprKind.FuncRef, Fn: { Runtime: true, Name: { } n } } && args.Count > 0)
        {
            if (ComplexPart(n, args, pos) is { } part) return part;
            // Inside the runtime, which has no macros for these.
            if (_runtime && n is "isnan" or "isinf" or "isfinite" or "signbit" && args[0].Ty is { IsFloat: true, IsMemory: true } or { IsHalf: true })
                return FloatTest(n == "isinf" ? "isinf_sign" : n, null, args, pos);
        }
        if (!_warn) return MakeCall(callee, args, pos);
        List<Expr> given = [.. args];
        Expr call = MakeCall(callee, args, pos);
        CallWarnings(callee, given, open, pos);
        return call;
    }

    private Expr MakeCall(Expr callee, List<Expr> args, int pos)
    {
        callee = Rvalue(callee);
        if (!callee.Ty.IsPtr || callee.Ty.Base!.Kind != TypeKind.Func) throw Err(callee.Pos, "called object is not a function");
        CType ft = callee.Ty.Base!;
        if (ft.OldStyle)
        {
            for (int k = 0; k < Math.Min(args.Count, ft.Params.Length); k++)
                if (args[k].Ty.IsScalar && ft.Params[k] is { IsScalar: true } p && args[k].Ty.IsPtr | p.IsPtr && !args[k].Ty.IsFloat && !p.IsFloat) args[k] = Cast(args[k], p, true);
            for (int k = args.Count; k < ft.Params.Length; k++)
                if (ft.Params[k].IsScalar) args.Add(Cast(IntLit(0, pos), ft.Params[k], true));
        }
        // The library's functions take any pointer to data, as the original has it: comparisons for qsort above all.
        if (!_runtime && callee is { Kind: ExprKind.FuncRef, Fn: { } lib } && (lib.Runtime || lib.Fallback is { Runtime: true }))
            for (int k = 0; k < Math.Min(args.Count, ft.Params.Length); k++)
                if (args[k].Ty.IsPtr && ft.Params[k].IsPtr && !CType.Same(args[k].Ty, ft.Params[k])) args[k] = Cast(args[k], ft.Params[k], true);
        if (!ft.NoProto && (args.Count < ft.Params.Length || (args.Count > ft.Params.Length && !ft.Variadic && !ft.OldStyle)))
            throw ArgumentCount(callee, ft, args.Count, pos);
        for (int k = 0; k < args.Count; k++)
        {
            Expr a = args[k];
            if (k < ft.Params.Length) args[k] = ConvertArgument(a, ft.Params[k]);
            else
            {
                if (a.Ty.Kind == TypeKind.Void) throw Err(a.Pos, "a void argument");
                args[k] = a.Ty is { Kind: TypeKind.Float, Variant: 0 } ? Cast(a, CType.Double) : a.Ty.IsHalf ? Cast(a, a.Ty) : Promote(a);
            }
        }
        CType r = ft.Base!.Unq;
        if (!_runtime && ReferenceEquals(r, CType.ComplexRt))
            return Cast(new Expr(ExprKind.Call, r, pos) { A = callee, Args = [.. args] }, CType.LDouble.Complex);
        if (r.Kind != TypeKind.Void && !r.IsComplete) throw Err(pos, $"a call that returns the incomplete type '{r}'");
        if (callee.Kind == ExprKind.FuncRef && callee.Fn!.Name is "setjmp" or "sigsetjmp" or "_setjmp" or "__sigsetjmp" && _fn != null) _fn.CallsSetjmp = true;
        // An instruction; the runtime's own definition of sqrt relies on that.
        if (callee.Kind == ExprKind.FuncRef && callee.Fn is { Runtime: true, Name: "sqrt" }) return new Expr(ExprKind.Builtin, r, pos) { Name = "sqrt", Args = [.. args] };
        return new Expr(ExprKind.Call, r, pos) { A = callee, Args = [.. args], Post = !_runtime };
    }

    private Expr ConvertArgument(Expr a, CType to)
    {
        if (to.Struct is { Transparent: true } u && !CType.Same(a.Ty, to))
        {
            // The member that takes the argument as it is, else the first one that it converts to.
            foreach (Field f in u.Fields)
                if (CType.Same(f.Ty.Unq, a.Ty.Unq)) return MakeCompound(to.Unq, [new InitItem(f.Offset, f.Ty, null, a)], a.Pos);
            foreach (Field f in u.Fields)
                if (f.Ty.IsPtr && (IsNull(a) || (a.Ty.IsPtr && (a.Ty.Base!.Kind == TypeKind.Void || f.Ty.Base!.Kind == TypeKind.Void || CType.Same(a.Ty.Base.Unq, f.Ty.Base.Unq)))))
                    return MakeCompound(to.Unq, [new InitItem(f.Offset, f.Ty, null, Cast(a, f.Ty))], a.Pos);
        }
        return ConvertAssign(a, to, a.Pos);
    }

    private Expr RuntimeCall(string name, int pos, params ReadOnlySpan<Expr> args)
    {
        if (!_prog.Runtime.TryGetValue(name, out Func? f)) throw Err(pos, $"FTLC does not support '{name}' yet (C# port)");
        return FromRuntime(MakeCall(FuncPtr(f, pos), [.. args], pos));
    }

    private Expr StringLiteral()
    {
        int pos = P, i = _i;
        char prefix = '\0';
        for (; _t[i].Kind == Tok.Str; i++)
            if (Literals.StringPrefix(_names.Bytes(_t[i].Sym)) is var p && p != '\0') prefix = p;
        int width = prefix switch { 'L' or 'U' => 4, 'u' => 2, _ => 1 };
        var bytes = new List<byte>();
        for (; K == Tok.Str; Advance()) Literals.DecodeString(_names.Bytes(_t[_i].Sym), width, bytes);
        for (int k = 0; k < width; k++) bytes.Add(0);
        CType e = prefix switch { 'L' => Target.Current.WcharSigned ? CType.Int : CType.UInt, 'U' => CType.UInt, 'u' => CType.UShort, '8' when StdC >= 202311 => CType.UChar, _ => CType.Char };
        return MakeString([.. bytes], e, pos);
    }

    private Expr MakeString(byte[] data, CType elem, int pos)
    {
        CType t = CType.ArrayOf(elem, data.Length / elem.Size);
        // Not in the list of globals until something takes its address: lowering finds it by reference.
        var v = new Var { Name = ".str", Ty = t, Pos = pos, Global = true, Static = true, Defined = true, Data = data, IsString = true, Runtime = _runtime };
        return new Expr(ExprKind.Str, t, pos) { V = v };
    }

    private Expr Primary()
    {
        int pos = P;
        Token t = _t[_i];
        switch (K)
        {
            case Tok.EmbedData: ExpandEmbed(); return Primary();
            case Tok.Num:
            {
                Advance();
                if (Literals.ParseNumber(_names.Bytes(t.Sym)) is not { } n) throw Err(pos, "invalid suffix on numeric literal");
                _prog.LongDoubles |= !_runtime && !_lib && n.Real?.Kind == TypeKind.LDouble;
                return Number(n, pos);
            }
            case Tok.Char:
            {
                Advance();
                if (!_runtime && _names.Bytes(t.Sym)[^2] == '\'' && _names.Bytes(t.Sym).IndexOf((byte)'\'') == _names.Bytes(t.Sym).Length - 2) throw Err(pos, "empty character constant");
                int v = Literals.CharValue(_names.Bytes(t.Sym), out char prefix);
                CType ty = prefix switch { 'L' when !Target.Current.WcharSigned => CType.UInt, 'U' => CType.UInt, 'u' => CType.UShort, '8' => CType.UChar, _ => CType.Int };
                return IntLit(Wrap(v, ty), pos, ty);
            }
            case Tok.Str: return StringLiteral();
            case Tok.LParen:
            {
                Advance();
                Expr e;
                if (K == Tok.LBrace) e = StatementExpr(pos);
                else e = Expression();
                Expect(Tok.RParen);
                return e;
            }
            case Tok.Ident: break;
            default: throw Err(pos, K == Tok.Other && _t[_i].Sym == N("`") ? "tagged literals and template strings are C++ only" : $"expected an expression but found {Shown()}");
        }
        switch (CurKw)
        {
            case Kw.Count: break;
            case Kw.True: Advance(); return IntLit(1, pos, CType.Bool);
            case Kw.False: Advance(); return IntLit(0, pos, CType.Bool);
            case Kw.Nullptr: Advance(); return IntLit(0, pos, CType.NullptrT);
            case Kw.Generic: return GenericSelection();
            default: throw Err(pos, K == Tok.Other && _t[_i].Sym == N("`") ? "tagged literals and template strings are C++ only" : $"expected an expression but found {Shown()}");
        }
        string name = _names.Name(t.Sym);
        if (name.StartsWith("__", StringComparison.Ordinal) || name is "alloca")
        {
            if (name is "__func__" or "__FUNCTION__" or "__PRETTY_FUNCTION__" && _fn != null)
            {
                Advance();
                Expr s = MakeString([.. System.Text.Encoding.UTF8.GetBytes(_fn.Name), 0], CType.Char.With(Quals.Const), pos);
                return s;
            }
            if (Peek() == Tok.LParen && TryBuiltin(name, pos) is { } b) return b;
            if (Peek() == Tok.LParen && name.StartsWith("__ftl_tg_", StringComparison.Ordinal)) return GenericCall(name[9..], pos);
        }
        Advance();
        Symbol? y = Lookup(t.Sym);
        if (y == null && HeaderConstant(t, pos) is { } constant) return constant;
        if (y == null)
        {
            string plain = name.StartsWith("__builtin_", StringComparison.Ordinal) ? name[10..] : name;
            if ((plain != name || !_prog.Runtime.ContainsKey(name)) && RuntimeNamed(plain) is { } rf)
            {
                if (plain == name) CheckIncluded(name, pos);
                return new Expr(ExprKind.FuncRef, rf.Ty, pos) { Fn = rf };
            }
            if (K == Tok.LParen)
            {
                _i--;
                if (HeaderCall(name, pos) is { } hc) return hc;
                _i++;
            }
            if (K == Tok.LParen && Suffixed(plain, out string stem, out CType half) && half.IsHalf)
            {
                _i--;
                if (HalfCall(stem, half, Args(0, pos, true), pos) is { } h) return h;
            }
        }
        if (y == null && OldC && !_runtime && K == Tok.LParen)
        {
            CType ft = _prog.Runtime.TryGetValue(name, out Func? known) ? known.Ty : CType.Function(CType.Int, [], false, true);
            Func f = DeclareFunction(new Declared { Name = t.Sym, Pos = pos }, new Spec { Ty = ft }, ft);
            return new Expr(ExprKind.FuncRef, f.Ty, pos) { Fn = f };
        }
        if (y == null && (name is "__load" or "__load_lax")) throw Err(pos, LoadPlace.Replace("__load", name));
        if (y == null) throw Undeclared(t.Sym, pos);
        if (y is { Kind: SymKind.Func, F.Runtime: true, Depth: 0 }) CheckIncluded(name, pos);
        return y.Kind switch
        {
            SymKind.EnumConst => IntLit(y.Value, pos, Plain(y.Ty!)),
            SymKind.Var => VarRef(y.V!, pos),
            SymKind.Func => new Expr(ExprKind.FuncRef, y.F!.Ty, pos) { Fn = y.F },
            _ => throw Err(pos, $"unexpected type name '{name}'"),
        };
    }

    private Expr Number(in Number n, int pos)
    {
        Expr e;
        if (n.Real != null) e = Literal(n.Value, n.Real, pos);
        else if (n.BitInt)
        {
            int bits = Math.Max(128 - (int)UInt128.LeadingZeroCount(n.Int), 1);
            if (!n.Unsigned) bits = Math.Max(bits + 1, 2);
            if (bits > 128) throw Err(pos, $"FTLC does not support a _BitInt of {bits} bits: the widest is 128");
            e = Literal(new Const { I = (long)(ulong)n.Int, Hi = (long)(ulong)(n.Int >> 64) }, CType.BitInt(bits, n.Unsigned), pos);
        }
        else
        {
            if (n.Int > ulong.MaxValue) throw Err(pos, "integer constant is too large for its type");
            ulong v = (ulong)n.Int;
            CType ty;
            if (n.Unsigned) ty = n.Longs == 0 && v <= uint.MaxValue ? CType.UInt : n.Longs == 2 ? CType.ULLong : CType.ULong;
            else if (n.Longs == 0 && v <= int.MaxValue) ty = CType.Int;
            else if (n.Longs == 0 && !n.Decimal && v <= uint.MaxValue) ty = CType.UInt;
            else if (v <= long.MaxValue) ty = n.Longs == 2 ? CType.LLong : CType.Long;
            else if (n.Decimal) ty = CType.Int128;
            else ty = n.Longs == 2 ? CType.ULLong : CType.ULong;
            e = Literal(new Const { I = (long)v }, ty, pos);
        }
        return n.Imaginary ? MakeOf(e.Ty.Unq.Complex, pos, IntLit(0, pos), e) : e;
    }

    private Expr GenericSelection()
    {
        int pos = P;
        Advance();
        Expect(Tok.LParen);
        CType c;
        if (StartsType()) c = TypeName(out _);
        else
        {
            _unevaluated++;
            Expr e = Rvalue(Assignment());
            _unevaluated--;
            c = e is { Kind: ExprKind.Member, Fld.BitWidth: > 0 } ? e.Ty.Unq : e.Ty.Unq;
        }
        if (c.Enum != null) c = Plain(c);
        if (c is { Kind: TypeKind.Ptr, Base: { Kind: TypeKind.Func, NoProto: true } g } && StdC >= 202311 && !OldC) c = CType.Function(g.Base!, [], false, false).Ptr;
        Expr? chosen = null, other = null;
        while (Accept(Tok.Comma))
        {
            CType? t = null;
            if (!AcceptKw(Kw.Default)) t = TypeName(out _);
            Expect(Tok.Colon);
            bool match = t != null && chosen == null && CType.Same(t.Enum != null ? Plain(t.Unq).With(t.Q) : t, c, true);
            // The chosen one's side effects on what is needed count; the others' do not.
            if (!match && t != null) _unevaluated++;
            Expr v = Assignment();
            if (!match && t != null) _unevaluated--;
            if (match) chosen = v;
            else if (t == null) other = v;
        }
        Expect(Tok.RParen);
        return chosen ?? other ?? throw Err(pos, "_Generic: no association matches the controlling expression");
    }

    private Expr StatementExpr(int pos)
    {
        if (_fn == null) throw Err(pos, "a statement expression at file scope");
        var outer = _pendingVla;
        Stmt b = Block();
        _pendingVla = outer;
        Expr? value = null;
        if (b.Items is { Count: > 0 } l)
        {
            // ({ ...; label: value; }) too.
            Stmt? outside = null, last = l[^1];
            while (last is { Kind: StmtKind.Label, Body: { } inner }) (outside, last) = (last, inner);
            if (last is { Kind: StmtKind.Expr })
            {
                value = last.E!;
                if (outside == null) l.RemoveAt(l.Count - 1); else outside.Body = new Stmt(StmtKind.Empty, last.Pos);
            }
        }
        CType t = value?.Ty.Unq ?? CType.Void;
        return new Expr(ExprKind.StmtExpr, t, pos) { Body = b, A = value };
    }
}
