namespace Ftlc.Front;

// Numbers beyond C's basic ones: constants of every format, _BitInt, halves and quads, _Complex, vectors.
public sealed partial class Parser
{
    private static bool IsNumber(Expr e) => e.Kind is ExprKind.Int or ExprKind.Float or ExprKind.LdConst or ExprKind.Quad;

    /// <summary>The constant as an expression.</summary>
    private static Expr Literal(in Const c, CType t, int pos)
    {
        t = t.Unq;
        if (t.IsX87) return new(ExprKind.LdConst, t, pos) { L = c.L };
        if (t.Kind == TypeKind.Float128) return new(ExprKind.Quad, t, pos) { Quad = new((ulong)c.Hi, (ulong)c.I) };
        if (t.IsFloat) return new(ExprKind.Float, t, pos) { F = c.F };
        if (t.Is128 && c.Hi != (t.IsUnsigned ? 0 : c.I >> 63)) return new(ExprKind.Quad, t, pos) { Quad = new((ulong)c.Hi, (ulong)c.I) };
        return new(ExprKind.Int, t, pos) { I = c.I };
    }

    /// <summary>The operation done now, when its operands are numbers and it has a value.</summary>
    private Expr Fold(Expr e) => IsNumber(e.A!) && (e.B == null || IsNumber(e.B)) && Eval(e, out Const c) && !c.IsAddress ? Literal(c, e.Ty, e.Pos) : e;

    /// <summary>What arithmetic on a type is done in: a _BitInt's container, a half's float.</summary>
    private static CType CalcOf(CType t)
    {
        if (t.IsHalf) return CType.Float;
        if (t.Bits == 0) return t;
        bool u = t.IsUnsigned;
        return t.Bits <= 32 ? u ? CType.UInt : CType.Int : t.Bits <= 64 ? u ? CType.ULong : CType.Long : u ? CType.UInt128 : CType.Int128;
    }

    private static int FloatRank(CType t) => t.Kind switch
    {
        TypeKind.Float16 or TypeKind.BFloat16 => 1, TypeKind.Float => 2, TypeKind.Double => 3, TypeKind.LDouble => 4, _ => 5,
    };

    /// <summary>The common type of two real types, at least one of them floating.</summary>
    private static CType CommonFloat(CType x, CType y)
    {
        if (!x.IsFloat) return y;
        if (!y.IsFloat) return x;
        int a = FloatRank(x), b = FloatRank(y);
        if (a == 1 && b == 1 && x.Kind != y.Kind) return CType.Float;
        return a != b ? a > b ? x : y : x.Variant >= y.Variant ? x : y;
    }

    /// <summary>Whether a half's value has been rounded to its format, not only computed in float.</summary>
    private static bool IsRounded(Expr e) => e.Kind switch
    {
        ExprKind.Comma => IsRounded(e.B!),
        ExprKind.Add or ExprKind.Sub or ExprKind.Mul or ExprKind.Div or ExprKind.Cond or ExprKind.StmtExpr or ExprKind.Builtin => false,
        ExprKind.Neg => IsRounded(e.A!),
        _ => true,
    };

    // ---- aggregates of numbers ----

    /// <summary>A member at a fixed place in a complex number or vector.</summary>
    private static Expr Part(Expr e, long k)
    {
        if (e.Kind == ExprKind.Make && e.Items!.TrueForAll(i => IsNumber(i.Value))) return e.Items[(int)k].Value;
        CType b = e.Ty.Base!;
        return new Expr(ExprKind.Member, b.With(e.Ty.Q), e.Pos) { A = e, Fld = new Field { Ty = b, Offset = k * b.Size } };
    }

    private Expr MakeOf(CType t, int pos, params ReadOnlySpan<Expr> parts)
    {
        var items = new List<InitItem>(parts.Length);
        CType b = t.Base!;
        for (int k = 0; k < parts.Length; k++) items.Add(new InitItem(k * b.Size, b, null, Cast(parts[k], b)));
        return new Expr(ExprKind.Make, t.Unq, pos) { Items = items };
    }

    private static bool IsConstMake(Expr e) => e.Kind == ExprKind.Make && e.Items!.TrueForAll(i => IsNumber(i.Value));

    /// <summary>An operand that can be read several times; what has to run before is added to <paramref name="first"/>.</summary>
    private Expr Reusable(Expr e, List<Expr> first)
    {
        if (IsNumber(e) || IsConstMake(e) || (e.Kind == ExprKind.Var && !e.V!.Global && !e.V.AddrTaken && !e.Ty.Volatile && first.Count == 0 && e.V.Name.StartsWith(".tmp"))) return e;
        var (set, v) = Once(e);
        first.Add(set);
        return VarRef(v, e.Pos);
    }

    private static Expr Sequence(List<Expr> first, Expr last)
    {
        for (int k = first.Count - 1; k >= 0; k--) last = Then(first[k], last);
        return last;
    }

    /// <summary>An lvalue that names the same object each time, with no effects in computing it.</summary>
    private Expr StableLvalue(Expr l, List<Expr> first)
    {
        for (Expr b = l; ; b = b.A!)
        {
            if (b.Kind == ExprKind.Var) return l;
            if (b.Kind != ExprKind.Member) break;
        }
        var (set, p) = Once(MakeAddr(l, l.Pos));
        first.Add(set);
        return MakeDeref(VarRef(p, l.Pos), l.Pos);
    }

    /// <summary>l op= r, for types that lowering does not do this for.</summary>
    private Expr AssignThrough(ExprKind op, Expr l, Expr r, int pos)
    {
        var first = new List<Expr>();
        r = Reusable(r, first);
        l = StableLvalue(l, first);
        return Sequence(first, MakeAssign(l, Cast(Binary(op, l, r, pos), l.Ty.Unq), pos));
    }

    private Expr IncDecThrough(Expr l, int step, bool post, int pos)
    {
        var first = new List<Expr>();
        l = StableLvalue(l, first);
        Expr one = IntLit(1, pos);
        ExprKind op = step > 0 ? ExprKind.Add : ExprKind.Sub;
        if (!post) return Sequence(first, MakeAssign(l, Binary(op, l, one, pos), pos));
        var (set, old) = Once(l);
        first.Add(set);
        first.Add(MakeAssign(l, Binary(op, VarRef(old, pos), one, pos), pos));
        return Sequence(first, VarRef(old, pos));
    }

    // ---- _Complex ----

    private static CType RealOf(CType t) => t.IsComplex ? t.Base! : t;

    private Expr CastComplex(Expr e, CType to)
    {
        CType from = e.Ty.Unq;
        int pos = e.Pos;
        if (!from.IsComplex)
        {
            if (!from.IsArith) throw Err(pos, $"cannot convert '{e.Ty}' to '{to}'");
            return MakeOf(to, pos, e, IntLit(0, pos));
        }
        if (!to.IsComplex)
        {
            if (to.Kind == TypeKind.Bool) return Cast(Truth(e), to);
            if (!to.IsArith) throw Err(pos, $"cannot convert '{e.Ty}' to '{to}'");
            return Cast(Part(e, 0), to);
        }
        if (CType.Same(from, to)) return e;
        var first = new List<Expr>();
        Expr v = Reusable(e, first);
        return Sequence(first, MakeOf(to, pos, Part(v, 0), Part(v, 1)));
    }

    private Expr ComplexBinary(ExprKind op, Expr a, Expr b, int pos)
    {
        bool ca = a.Ty.IsComplex, cb = b.Ty.IsComplex;
        if (!(ca || a.Ty.IsArith) || !(cb || b.Ty.IsArith) || op is not (ExprKind.Add or ExprKind.Sub or ExprKind.Mul or ExprKind.Div or ExprKind.Eq or ExprKind.Ne))
            throw Err(pos, $"invalid operands: '{a.Ty}' and '{b.Ty}'");
        CType t = CommonOf(ca ? RealOf(a.Ty) : Promoted(a), cb ? RealOf(b.Ty) : Promoted(b));
        var first = new List<Expr>();
        a = Reusable(Cast(a, ca ? t.Complex : t), first);
        b = Reusable(Cast(b, cb ? t.Complex : t), first);
        Expr ar = ca ? Part(a, 0) : a, ai = ca ? Part(a, 1) : FloatOrInt(0, t, pos), br = cb ? Part(b, 0) : b, bi = cb ? Part(b, 1) : FloatOrInt(0, t, pos);
        Expr Bin(ExprKind o, Expr x, Expr y) => Binary(o, x, y, pos);
        Expr r;
        switch (op)
        {
            case ExprKind.Eq: r = Bin(ExprKind.LogAnd, Bin(op, ar, br), Bin(op, ai, bi)); break;
            case ExprKind.Ne: r = Bin(ExprKind.LogOr, Bin(op, ar, br), Bin(op, ai, bi)); break;
            case ExprKind.Add: r = MakeOf(t.Complex, pos, Bin(op, ar, br), !cb ? ai : !ca ? bi : Bin(op, ai, bi)); break;
            case ExprKind.Sub: r = MakeOf(t.Complex, pos, Bin(op, ar, br), !cb ? ai : !ca ? Negated(bi, pos) : Bin(op, ai, bi)); break;
            case ExprKind.Mul when !ca || !cb: r = MakeOf(t.Complex, pos, Bin(op, ar, br), ca ? Bin(op, ai, br) : Bin(op, ar, bi)); break;
            case ExprKind.Div when !cb: r = MakeOf(t.Complex, pos, Bin(op, ar, br), Bin(op, ai, br)); break;
            default:
                if (!t.IsFloat) { r = op == ExprKind.Mul ? IntComplexMul() : IntComplexDiv(); break; }
                r = ComplexRuntime(op == ExprKind.Mul ? "cmul" : "cdiv", t, pos, ca ? a : Cast(a, t.Complex), b);
                if (IsConstMake(a) && IsConstMake(b)) r = FoldComplex() ?? r;
                break;
        }
        return Sequence(first, r);

        Expr IntComplexMul() => MakeOf(t.Complex, pos, Bin(ExprKind.Sub, Bin(ExprKind.Mul, ar, br), Bin(ExprKind.Mul, ai, bi)),
            Bin(ExprKind.Add, Bin(ExprKind.Mul, ar, bi), Bin(ExprKind.Mul, ai, br)));

        Expr IntComplexDiv()
        {
            // As GCC computes it: by the square of the divisor's absolute value.
            Expr d = Reusable(Bin(ExprKind.Add, Bin(ExprKind.Mul, br, br), Bin(ExprKind.Mul, bi, bi)), first);
            return MakeOf(t.Complex, pos, Bin(ExprKind.Div, Bin(ExprKind.Add, Bin(ExprKind.Mul, ar, br), Bin(ExprKind.Mul, ai, bi)), d),
                Bin(ExprKind.Div, Bin(ExprKind.Sub, Bin(ExprKind.Mul, ai, br), Bin(ExprKind.Mul, ar, bi)), d));
        }

        bool Any(FloatFormat.Test test)
        {
            foreach (Expr x in (ReadOnlySpan<Expr>)[ar, ai, br, bi]) if (Eval(x, out Const c) && test(c, t)) return true;
            return false;
        }

        Expr? FoldComplex()
        {
            // A NaN operand makes a NaN, unless an infinity is there to win.
            if (Any(FloatFormat.IsNaN) && !Any((in Const c, CType x) => !FloatFormat.IsNaN(c, x) && FloatFormat.Compare(FloatFormat.Largest(x), FloatFormat.IsNegative(c, x) ? FloatFormat.Negate(c, x) : c, x) < 0))
                return MakeOf(t.Complex, pos, Literal(FloatFormat.NaN(t, 0, true), t, pos), Literal(FloatFormat.NaN(t, 0, true), t, pos));
            Expr m = op == ExprKind.Mul ? IntComplexMul() : IntComplexDiv();
            return IsConstMake(m) && m.Items!.TrueForAll(i => Eval(i.Value, out Const c) && !FloatFormat.IsNaN(c, t) && FloatFormat.Compare(FloatFormat.Infinity(t), c, t) > 0) ? m : null;
        }
    }

    private static Expr FloatOrInt(long v, CType t, int pos) => t.IsFloat ? Literal(FloatFormat.FromInt(v, false, t), t, pos) : IntLit(v, pos, t);

    private Expr ComplexRuntime(string name, CType t, int pos, params ReadOnlySpan<Expr> args)
    {
        string suffix = t.Kind switch { TypeKind.Float => "f", TypeKind.Double => "", TypeKind.LDouble when t.IsX87 => "l", TypeKind.LDouble => "", TypeKind.Float128 => "f128", _ => "f" };
        // Halves compute in float; there is no division of its own for float.
        CType calc = t.IsHalf ? CType.Float : suffix.Length == 0 ? CType.Double : t;
        if (name == "cdiv" && suffix == "f") { calc = CType.Double; suffix = ""; }
        if (t.Kind == TypeKind.LDouble && suffix.Length == 0) calc = CType.Double;       // its parts may be 16 bytes apart
        var a = new Expr[args.Length];
        for (int k = 0; k < a.Length; k++) a[k] = Cast(args[k], calc.Complex);
        return Cast(As(RuntimeCall("__ftl_" + name + suffix, pos, a), calc.Complex), t.Complex);
    }

    /// <summary>The same bytes as another type.</summary>
    private static Expr As(Expr e, CType t) => new(ExprKind.Builtin, t.Unq, e.Pos) { Name = "as", Args = [e] };

    private Expr Conjugate(Expr e, int pos)
    {
        var first = new List<Expr>();
        e = Reusable(e, first);
        return Sequence(first, MakeOf(e.Ty.Unq, pos, Part(e, 0), Negated(Part(e, 1), pos)));
    }

    /// <summary>-e, for every type that has it.</summary>
    private Expr Negated(Expr e, int pos)
    {
        e = Promote(Rvalue(e));
        CType t = e.Ty.Unq;
        if (t.IsComplex)
        {
            var first = new List<Expr>();
            e = Reusable(e, first);
            return Sequence(first, MakeOf(t, pos, Negated(Part(e, 0), pos), Negated(Part(e, 1), pos)));
        }
        if (t.IsVector) return VectorUnary(ExprKind.Neg, e, pos);
        if (!t.IsArith) throw Err(pos, $"invalid operand '{e.Ty}'");
        if (t.Bits != 0) return Cast(Negated(Cast(e, CalcOf(t)), pos), t);
        return Fold(new Expr(ExprKind.Neg, t, pos) { A = e });
    }

    private Expr Complemented(Expr e, int pos)
    {
        e = Promote(Rvalue(e));
        CType t = e.Ty.Unq;
        if (t.IsComplex) return Conjugate(e, pos);
        if (t.IsVector) return VectorUnary(ExprKind.BitNot, e, pos);
        if (!t.IsInteger) throw Err(pos, $"invalid operand '{e.Ty}'");
        if (t.Bits != 0) return Cast(Complemented(Cast(e, CalcOf(t)), pos), t);
        return Fold(new Expr(ExprKind.BitNot, t, pos) { A = e });
    }

    /// <summary>__real__ and __imag__.</summary>
    private Expr RealOrImag(Expr e, bool imag, int pos)
    {
        if (e.Ty.IsComplex) return Part(e, imag ? 1 : 0);
        if (!e.Ty.IsArith) throw Err(pos, $"invalid operand '{e.Ty}'");
        if (!imag) return e;
        return Then(Cast(e, CType.Void), FloatOrInt(0, e.Ty.Unq, pos));
    }

    // ---- vectors ----

    private Expr Splat(Expr e, CType v, int pos)
    {
        e = Cast(e, v.Base!);
        if (IsNumber(e))
        {
            var parts = new Expr[v.Count];
            Array.Fill(parts, e);
            return MakeOf(v, pos, parts);
        }
        return Special("splat", v, pos, e);
    }

    /// <summary>The vector of signed integers that a comparison gives.</summary>
    private static CType MaskOf(CType v) => (v.Base!.Size switch { 1 => CType.SChar, 2 => CType.Short, 4 => CType.Int, 8 => CType.Long, _ => CType.Int128 }).VectorOf(v.Count);

    private Expr VectorBinary(ExprKind op, Expr a, Expr b, int pos)
    {
        CType t = (a.Ty.IsVector ? a.Ty : b.Ty).Unq;
        bool cmp = op is >= ExprKind.Eq and <= ExprKind.Ge, bitwise = op is ExprKind.BitAnd or ExprKind.BitOr or ExprKind.BitXor;
        if (!a.Ty.IsVector || !b.Ty.IsVector)
        {
            Expr s = a.Ty.IsVector ? b : a;
            if (!s.Ty.IsArith || (s.Ty.IsFloat && !t.Base!.IsFloat)) throw Err(pos, $"invalid operands: '{a.Ty}' and '{b.Ty}'");
            if (op is ExprKind.Shl or ExprKind.Shr && b == s) b = Splat(b, t, pos);
            else if (a == s) a = Splat(a, t, pos);
            else b = Splat(b, t, pos);
        }
        CType x = a.Ty.Unq, y = b.Ty.Unq;
        if (x.Count != y.Count || x.Base!.Size != y.Base!.Size || x.Base.IsFloat != y.Base.IsFloat) throw Err(pos, $"invalid operands: '{a.Ty}' and '{b.Ty}'");
        if ((bitwise || op is ExprKind.Rem or ExprKind.Shl or ExprKind.Shr) && !t.Base!.IsInteger) throw Err(pos, $"invalid operands: '{a.Ty}' and '{b.Ty}'");
        if (op is ExprKind.LogAnd or ExprKind.LogOr) throw Err(pos, $"invalid operands: '{a.Ty}' and '{b.Ty}'");
        CType r = cmp ? MaskOf(t) : x;
        if (IsConstMake(a) && IsConstMake(b))
        {
            var parts = new Expr[x.Count];
            for (int k = 0; k < parts.Length; k++)
            {
                parts[k] = Cast(Binary(op, Part(a, k), Part(b, k), pos), cmp ? CType.Long : x.Base);
                if (cmp) parts[k] = Negated(parts[k], pos);
            }
            Expr m = MakeOf(r, pos, parts);
            if (IsConstMake(m)) return m;
        }
        return new Expr(op, r, pos) { A = a, B = b };
    }

    private Expr VectorUnary(ExprKind op, Expr e, int pos)
    {
        CType t = e.Ty.Unq;
        if (op == ExprKind.BitNot && !t.Base!.IsInteger) throw Err(pos, $"invalid operand '{e.Ty}'");
        if (IsConstMake(e))
        {
            var parts = new Expr[t.Count];
            for (int k = 0; k < parts.Length; k++) parts[k] = op == ExprKind.Neg ? Negated(Part(e, k), pos) : Complemented(Part(e, k), pos);
            return MakeOf(t, pos, parts);
        }
        return new Expr(op, t, pos) { A = e };
    }

    private Expr CastVector(Expr e, CType to)
    {
        CType from = e.Ty.Unq;
        if (CType.Same(from, to)) return e;
        if (from.Size != to.Size || !(from.IsVector || from.IsArith) || !(to.IsVector || to.IsArith) || (!from.IsVector && !from.IsInteger) || (!to.IsVector && !to.IsInteger))
            throw Err(e.Pos, $"cannot convert '{e.Ty}' to '{to}'");
        if (IsConstMake(e) || (IsNumber(e) && to.IsVector))
        {
            // The same bytes, read as the other type's elements.
            Span<byte> b = new byte[to.Size];
            if (IsNumber(e)) { if (Eval(e, out Const n)) WriteScalar(b, from, n); }
            else foreach (InitItem i in e.Items!) if (Eval(i.Value, out Const n)) WriteScalar(b[(int)i.Offset..], i.Ty, n);
            CType el = to.IsVector ? to.Base! : to;
            if (!el.IsMemory && el.Bits == 0)
            {
                var parts = new Expr[to.Size / el.Size];
                for (int k = 0; k < parts.Length; k++)
                {
                    Const c = default;
                    Read(b[(k * (int)el.Size)..], el, ref c);
                    parts[k] = Literal(c, el, e.Pos);
                }
                if (to.IsVector ? parts.Length == to.Count && !el.IsFloat : true) return to.IsVector ? MakeOf(to, e.Pos, parts) : parts[0];
            }
        }
        return As(e, to);
    }

    /// <summary>A compound literal of numbers as a value.</summary>
    private Expr? ConstantLiteral(Expr e)
    {
        CType t = e.Ty.Unq;
        if (t.IsComplex) return e.Items is [{ Offset: 0, Value.Kind: ExprKind.Make } one] ? one.Value : null;
        CType b = t.Base!;
        var parts = new Expr[t.Count];
        Array.Fill(parts, Cast(IntLit(0, e.Pos), b));
        foreach (InitItem i in e.Items!)
        {
            if (!IsNumber(i.Value) || i.Offset % b.Size != 0) return null;
            parts[i.Offset / b.Size] = i.Value;
        }
        return MakeOf(t, e.Pos, parts);
    }

    /// <summary>v[i], an lvalue when v is one.</summary>
    private Expr VectorElement(Expr v, Expr i, int pos)
    {
        CType b = v.Ty.Base!.With(v.Ty.Q);
        i = Rvalue(i);
        if (!i.Ty.IsInteger) throw Err(pos, "the subscript of a vector must be an integer");
        if (i.Kind == ExprKind.Int && i.I >= 0 && i.I < v.Ty.Count && v.IsLvalue) return Part(v, i.I);
        var first = new List<Expr>();
        if (!v.IsLvalue) v = Reusable(v, first);
        if (!v.IsLvalue) { var (set, t) = Once(v); first.Add(set); v = VarRef(t, pos); }
        Expr p = new(ExprKind.Cast, b.Ptr, pos) { A = MakeAddr(v, pos) };
        Expr at = Binary(ExprKind.Add, p, i, pos);
        return MakeDeref(first.Count == 0 ? at : Sequence(first, at), pos);
    }

    /// <summary>c ? a : b by elements (C++, and Clang in C).</summary>
    private Expr VectorSelect(Expr c, Expr a, Expr b, int pos)
    {
        if (!a.Ty.IsVector && !b.Ty.IsVector)
        {
            CType s = Common(a, b);
            a = Splat(a, s.VectorOf(c.Ty.Count), pos);
            b = Splat(b, s.VectorOf(c.Ty.Count), pos);
        }
        else if (!a.Ty.IsVector) a = Splat(a, b.Ty.Unq, pos);
        else if (!b.Ty.IsVector) b = Splat(b, a.Ty.Unq, pos);
        if (!CType.Same(a.Ty, b.Ty) || a.Ty.Count != c.Ty.Count) throw Err(pos, $"type mismatch: '{a.Ty}' and '{b.Ty}'");
        return Special("vselect", a.Ty.Unq, pos, c, a, b);
    }

    /// <summary>__builtin_shuffle, __builtin_shufflevector and __builtin_convertvector.</summary>
    private Expr? VectorBuiltin(string n, int pos)
    {
        switch (n)
        {
            case "shuffle":
            {
                List<Expr> a = Args(2, pos, true);
                Expr mask = a[^1];
                if (a.Count > 3 || !a[0].Ty.IsVector || !mask.Ty.IsVector || !mask.Ty.Base!.IsInteger || mask.Ty.Count != a[0].Ty.Count || (a.Count == 3 && !CType.Same(a[0].Ty, a[1].Ty)))
                    throw Err(pos, "__builtin_shuffle needs vectors of one length and an integer mask");
                CType t = a[0].Ty.Unq;
                if (IsConstMake(mask) && a.TrueForAll(IsConstMake) || IsConstMake(mask))
                {
                    var first = new List<Expr>();
                    Expr x = Reusable(a[0], first), y = a.Count == 3 ? Reusable(a[1], first) : x;
                    var parts = new Expr[t.Count];
                    for (int k = 0; k < parts.Length; k++)
                    {
                        long i = Part(mask, k).I & (a.Count == 3 ? 2 * t.Count - 1 : t.Count - 1);
                        parts[k] = Part(i < t.Count ? x : y, i % t.Count);
                    }
                    return Sequence(first, MakeOf(t, pos, parts));
                }
                return Special("shuffle", t, pos, [.. a]);
            }
            case "shufflevector":
            {
                List<Expr> a = Args(3, pos, true);
                if (!a[0].Ty.IsVector || !a[1].Ty.IsVector || !CType.Same(a[0].Ty.Base!, a[1].Ty.Base!)) throw Err(pos, "__builtin_shufflevector needs two vectors of one element type");
                var first = new List<Expr>();
                Expr x = Reusable(a[0], first), y = Reusable(a[1], first);
                long n0 = x.Ty.Count, n1 = y.Ty.Count;
                var parts = new Expr[a.Count - 2];
                for (int k = 0; k < parts.Length; k++)
                {
                    long i = ConstIntOf(a[k + 2]);
                    if (i < -1 || i >= n0 + n1) throw Err(pos, "an index of __builtin_shufflevector is out of range");
                    parts[k] = i < 0 ? IntLit(0, pos) : i < n0 ? Part(x, i) : Part(y, i - n0);
                }
                if (!System.Numerics.BitOperations.IsPow2(parts.Length)) throw Err(pos, "the length of a vector must be a power of two");
                return Sequence(first, MakeOf(x.Ty.Base!.VectorOf(parts.Length), pos, parts));
            }
            case "convertvector":
            {
                Advance();
                Expect(Tok.LParen);
                Expr e = Assignment();
                Expect(Tok.Comma);
                CType t = TypeName(out _).Unq;
                Expect(Tok.RParen);
                if (!e.Ty.IsVector || !t.IsVector || t.Count != e.Ty.Count) throw Err(pos, "__builtin_convertvector needs vectors of one length");
                if (!IsConstMake(e)) return Special("convertvector", t, pos, e);
                var parts = new Expr[t.Count];
                for (int k = 0; k < parts.Length; k++) parts[k] = Part(e, k);
                return MakeOf(t, pos, parts);
            }
        }
        return null;
    }
}
