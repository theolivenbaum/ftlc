using System.Buffers.Binary;
using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>A constant's value: a number, or an address (a symbol plus <see cref="I"/>).</summary>
public struct Const
{
    public long I, Hi;
    public double F;
    public Ld80 L;
    public Var? Base;
    public Func? Fn;
    public LabelDef? Label, Minus;  // Minus: the label whose address is subtracted
    public CObj? O;                 // C++: an object of the constant evaluator
    public readonly bool IsAddress => Base != null || Fn != null || Label != null || O != null;
}

// Typed trees from operands: conversions, folding of integers and floats, checks.
public sealed partial class Parser
{
    private static long Wrap(long v, CType t) => t.Bits is > 0 and < 64 ? t.IsUnsigned ? v & ((1L << t.Bits) - 1) : v << (64 - t.Bits) >> (64 - t.Bits) : t.Kind switch
    {
        TypeKind.Bool => v != 0 ? 1 : 0,
        TypeKind.Char when !Target.Current.CharSigned => (byte)v,
        TypeKind.Char or TypeKind.SChar => (sbyte)v,
        TypeKind.UChar or TypeKind.Char8 => (byte)v,
        TypeKind.Short => (short)v,
        TypeKind.UShort or TypeKind.Char16 => (ushort)v,
        TypeKind.WChar when t.Size == 2 => t.IsUnsigned ? (ushort)v : (short)v,
        TypeKind.Int or TypeKind.WChar => (int)v,
        TypeKind.UInt or TypeKind.Char32 => (uint)v,
        TypeKind.Ptr when Target.Current.PtrSize == 4 => (uint)v,
        _ => v,
    };

    private static Expr IntLit(long v, int pos, CType? t = null) => new(ExprKind.Int, t ?? CType.Int, pos) { I = v };

    private static Expr FloatLit(double v, CType t, int pos) =>
        t.IsMemory || t.IsHalf ? Literal(FloatFormat.Convert(new Const { F = v }, CType.Double, t), t, pos) : new(ExprKind.Float, t, pos) { F = v };

    private Expr VarRef(Var v, int pos)
    {
        if (v.Global) UseVar(v);
        return new Expr(ExprKind.Var, v.Ty, pos) { V = v };
    }

    /// <summary>Marks what a variable's initializer refers to as needed.</summary>
    private void UseVar(Var v)
    {
        if (v.Used || _unevaluated > 0 || (_runtime && _fn == null)) return;
        v.Used = true;
        foreach (Reloc r in v.Relocs)
        {
            if (r.Fn != null) Refer(r.Fn);
            if (r.Target != null) UseVar(r.Target);
        }
        if (v.Fallback != null) UseVar(v.Fallback);
        if (v.AliasTo != null) UseVar(v.AliasTo);
    }

    private Expr FuncPtr(Func f, int pos)
    {
        if (_unevaluated == 0 && !(_runtime && _fn == null)) Refer(f);
        return new Expr(ExprKind.FuncRef, f.Ty.Ptr, pos) { Fn = f };
    }

    private Var NewTemp(CType t, int pos)
    {
        var v = new Var { Name = ".tmp" + ++_anon, Ty = t.Unq, Pos = pos };
        _fn?.Locals.Add(v);
        return v;
    }

    /// <summary>Arrays and functions become pointers.</summary>
    private Expr Rvalue(Expr e)
    {
        if (e.Ty.Kind == TypeKind.Array) return new Expr(ExprKind.Decay, e.Ty.Base!.Ptr, e.Pos) { A = e };
        if ((e.Ty.Q & Quals.Const) != 0 && e.IsLvalue && ConstexprValue(e) is { } known) return known;
        if (e.Kind == ExprKind.Var && e.V!.StackPointer) return Cast(Asm(AsmKind.FrameAddr, 1, e.Pos), e.Ty.Unq);
        if (e.Ty.Q != 0 && IsLockedAtomic(e)) return AtomicRead(e);
        if (e is { Kind: ExprKind.CompoundLit, Ty: { IsVector: true } or { IsComplex: true } }) return ConstantLiteral(e) ?? e;
        if (e.Ty.Kind == TypeKind.Func) return e.Kind == ExprKind.Deref ? e.A! : FuncPtr(e.Fn!, e.Pos);
        return e;
    }

    private static CType Promoted(Expr e)
    {
        CType t = e.Ty.Unq;
        if (t.Bits != 0) return t;
        // The value of an assignment to a bit-field, or of a comma, is still as narrow as the field.
        Expr v = e;
        while (v.Kind is ExprKind.Comma or ExprKind.Assign or ExprKind.AssignOp or ExprKind.IncDec) v = v.Kind == ExprKind.Comma ? v.B! : v.A!;
        if (v is { Kind: ExprKind.Member, Fld.BitWidth: > 0 and var w })
        {
            if (w < 32) return CType.Int;
            if (w == 32) return t.IsUnsigned ? CType.UInt : CType.Int;
        }
        return t.IsInteger && t.Size < 4 ? CType.Int : t.Enum != null || t.Kind is TypeKind.WChar or TypeKind.Char32 ? Plain(t) : t;
    }

    private static CType Plain(CType t) => t.Kind switch
    {
        TypeKind.UInt or TypeKind.Char32 => CType.UInt, TypeKind.Int or TypeKind.WChar => CType.Int, TypeKind.Long => CType.Long, TypeKind.ULong => CType.ULong, _ => t,
    };

    private Expr Promote(Expr e) => e.Ty.IsInteger ? Cast(e, Promoted(e)) : e;

    /// <summary>The conversion rank, by width first: that of a _BitInt is below every other type of its width.</summary>
    private static int Rank(CType t) => t.Bits != 0 ? t.Bits * 8 : (int)t.Size * 64 + t.Kind switch
    {
        TypeKind.LLong or TypeKind.ULLong => 3, TypeKind.Long or TypeKind.ULong => 2, _ => 1,
    };

    private static CType Common(Expr a, Expr b) => CommonOf(Promoted(a), Promoted(b));

    private static CType CommonOf(CType x, CType y)
    {
        if (x.IsFloat || y.IsFloat) return CommonFloat(x, y);
        if (CType.Same(x, y)) return x;
        int rx = Rank(x), ry = Rank(y);
        if (x.IsUnsigned == y.IsUnsigned) return rx >= ry ? x : y;
        var (u, s, ru, rs) = x.IsUnsigned ? (x, y, rx, ry) : (y, x, ry, rx);
        if (ru >= rs) return u;
        if (Width(s) > Width(u)) return s;
        if (s.Bits != 0) return CType.BitInt(s.Bits, true);
        return s.Kind switch { TypeKind.Int128 => CType.UInt128, TypeKind.LLong => CType.ULLong, TypeKind.Long => CType.ULong, _ => CType.UInt };
    }

    private static int Width(CType t) => t.Bits != 0 ? t.Bits : (int)t.Size * 8;

    private Expr Cast(Expr e, CType to, bool explicitCast = false)
    {
        to = to.Unq;
        CType from = e.Ty.Unq;
        if (to.Kind == TypeKind.Void) return e.Ty.Kind == TypeKind.Void ? e : new Expr(ExprKind.Cast, to, e.Pos) { A = e };
        if (from.IsVector || to.IsVector) return CastVector(e, to);
        if (from.IsComplex || to.IsComplex) return CastComplex(e, to);
        if (from.Kind == to.Kind && !from.IsPtr && from.Kind != TypeKind.Struct && from.Bits == to.Bits && from.Variant == to.Variant
            && !(e.Kind == ExprKind.Member && e.Fld!.BitWidth > 0))
        {
            if (from.IsHalf && !IsRounded(e)) return new Expr(ExprKind.Cast, to, e.Pos) { A = e };
            if (ReferenceEquals(from, to) || !explicitCast) return e;
        }
        if (to.Kind == TypeKind.Struct || from.Kind == TypeKind.Struct)
        {
            if (CType.Same(from, to)) return e;
            throw Err(e.Pos, $"cannot convert '{e.Ty}' to '{to}'");
        }
        if (!from.IsScalar || !to.IsScalar) throw Err(e.Pos, $"cannot convert '{e.Ty}' to '{to}'");
        if ((from.IsPtr && to.IsFloat) || (to.IsPtr && from.IsFloat)) throw Err(e.Pos, $"cannot convert '{e.Ty}' to '{to}'");
        if (e.Kind == ExprKind.Int && !from.Is128)
        {
            if ((to.IsInteger && !to.Is128) || to.IsPtr) return new Expr(ExprKind.Int, to, e.Pos) { I = Wrap(e.I, to) };
            if (Rounding && to.IsFloat && !to.IsMemory && Int128.Abs(from.IsUnsigned ? (ulong)e.I : e.I) > (to.Kind == TypeKind.Double ? 1L << 53 : 1 << 24) && Modal) return new Expr(ExprKind.Cast, to, e.Pos) { A = e };
            if (to.Kind is TypeKind.Double or TypeKind.LDouble && !to.IsX87) return FloatLit(from.IsUnsigned ? (ulong)e.I : e.I, to, e.Pos);
            if (to.Kind == TypeKind.Float) return FloatLit(from.IsUnsigned ? (float)(ulong)e.I : (float)e.I, to, e.Pos);
        }
        return to.IsPtr || (Rounding && e.Kind == ExprKind.Float && to.Kind == TypeKind.Float && (float)e.F != e.F && Modal) ? new Expr(ExprKind.Cast, to, e.Pos) { A = e } : Fold(new Expr(ExprKind.Cast, to, e.Pos) { A = e });
    }

    /// <summary>A condition: an int that is 0 or 1.</summary>
    private Expr Truth(Expr e)
    {
        e = Rvalue(e);
        if (e.Ty.IsComplex) return ComplexBinary(ExprKind.Ne, e, IntLit(0, e.Pos), e.Pos);
        if (!e.Ty.IsScalar) throw Err(e.Pos, $"value of type '{e.Ty}' is not contextually convertible to 'bool'");
        switch (e.Kind)
        {
            case ExprKind.Int: return IntLit(e.I != 0 ? 1 : 0, e.Pos);
            case ExprKind.Float: return IntLit(e.F != 0 ? 1 : 0, e.Pos);
            case ExprKind.LdConst or ExprKind.Quad: return IntLit(e.L.M != 0 || (e.Kind == ExprKind.Quad && e.Quad << (e.Ty.IsFloat ? 1 : 0) != 0) ? 1 : 0, e.Pos);
            case >= ExprKind.Eq and <= ExprKind.LogOr or ExprKind.LogNot: return e;
            case ExprKind.FuncRef when !e.Fn!.Weak: return IntLit(1, e.Pos);
        }
        if (e.Ty.Is128) return new Expr(ExprKind.Ne, CType.Int, e.Pos) { A = e, B = Cast(IntLit(0, e.Pos), e.Ty) };
        CType t = CalcOf(e.Ty.IsInteger ? Promoted(e) : e.Ty.Unq);
        return new Expr(ExprKind.Ne, CType.Int, e.Pos) { A = Cast(e, t), B = Cast(IntLit(0, e.Pos), t) };
    }

    private Expr Not(Expr e)
    {
        e = Truth(e);
        return e.Kind == ExprKind.Int ? IntLit(e.I ^ 1, e.Pos) : new Expr(ExprKind.LogNot, CType.Int, e.Pos) { A = e };
    }

    /// <summary>The size of a type as a value: a constant unless the type is variably modified.</summary>
    private Expr SizeOf(CType t, int pos)
    {
        if (t.Kind is TypeKind.Void or TypeKind.Func) return IntLit(1, pos, CType.ULong);
        if (!t.IsVla) return t.IsComplete ? IntLit(t.Size, pos, CType.ULong) : throw Err(pos, $"invalid application of 'sizeof' to incomplete type '{t}'");
        Expr n = t.VlaCount != null ? Cast(VarRef(t.VlaCount, pos), CType.ULong) : IntLit(t.Count, pos, CType.ULong);
        return Binary(ExprKind.Mul, n, SizeOf(t.Base!, pos), pos);
    }

    private Expr Scaled(Expr index, CType elem, int pos)
    {
        Expr i = Cast(Promote(index), CType.Long);
        Expr s = Cast(SizeOf(elem, pos), CType.Long);
        return s is { Kind: ExprKind.Int, I: 1 } ? i : Binary(ExprKind.Mul, i, s, pos);
    }

    private static bool IsNull(Expr e)
    {
        while (e is { Kind: ExprKind.Cast, Ty: { Kind: TypeKind.Ptr, Base: { Kind: TypeKind.Void, Q: Quals.None } } }) e = e.A!;
        return e is { Kind: ExprKind.Int, I: 0 } && (e.Ty.IsInteger || e.Ty.Base!.Kind == TypeKind.Void);
    }

    private Expr Binary(ExprKind op, Expr a, Expr b, int pos)
    {
        if (op is ExprKind.LogAnd or ExprKind.LogOr)
        {
            a = Truth(a);
            b = Truth(b);
            if (a.Kind == ExprKind.Int) return (a.I != 0) == (op == ExprKind.LogAnd) ? b : a;
            return new Expr(op, CType.Int, pos) { A = a, B = b };
        }
        a = Rvalue(a);
        b = Rvalue(b);
        if (a.Ty.IsVector || b.Ty.IsVector) return VectorBinary(op, a, b, pos);
        if (a.Ty.IsComplex || b.Ty.IsComplex) return ComplexBinary(op, a, b, pos);
        bool pa = a.Ty.IsPtr, pb = b.Ty.IsPtr, cmp = op is >= ExprKind.Eq and <= ExprKind.Ge;
        if (!a.Ty.IsScalar || !b.Ty.IsScalar) throw Err(pos, $"invalid operands '{a.Ty}' and '{b.Ty}' to binary '{Spelling(op)}'");
        if (pa || pb)
        {
            if (cmp)
            {
                if (pa && pb)
                {
                }
                else if (!(pa ? b : a).Ty.IsInteger) throw Err(pos, $"invalid operands '{a.Ty}' and '{b.Ty}' to binary '{Spelling(op)}'");
                else if (_warn && !IsNull(pa ? b : a)) Engine!.PlainWarning(new Support.Diagnostic(pos, $"comparison between pointer and integer ('{a.Ty}' and '{b.Ty}')"));
                if (!pa) a = Cast(a, b.Ty);
                if (!pb) b = Cast(b, a.Ty);
                if (a.Kind == ExprKind.Int && b.Kind == ExprKind.Int) return IntLit(Compare(op, (ulong)a.I, (ulong)b.I) ? 1 : 0, pos);
                return new Expr(op, CType.Int, pos) { A = a, B = b };
            }
            if (op == ExprKind.Add && pa != pb)
            {
                if (pb) (a, b) = (b, a);
                if (!b.Ty.IsInteger) throw Err(pos, $"invalid operands '{a.Ty}' and '{b.Ty}' to binary '{Spelling(op)}'");
                Expr off = Scaled(b, a.Ty.Base!, pos);
                if (off is { Kind: ExprKind.Int, I: 0 }) return a.IsLvalue ? new Expr(ExprKind.Cast, a.Ty.Unq, pos) { A = a } : a;
                if (a.Kind == ExprKind.Int && off.Kind == ExprKind.Int) return IntLit(a.I + off.I, pos, a.Ty.Unq);
                return new Expr(ExprKind.Add, a.Ty.Unq, pos) { A = a, B = off };
            }
            if (op == ExprKind.Sub && pa && !pb && b.Ty.IsInteger)
            {
                Expr off = Scaled(b, a.Ty.Base!, pos);
                if (off.Kind == ExprKind.Int) return new Expr(ExprKind.Add, a.Ty.Unq, pos) { A = a, B = IntLit(unchecked(-off.I), pos, CType.Long) };
                return new Expr(ExprKind.Sub, a.Ty.Unq, pos) { A = a, B = off };
            }
            if (op == ExprKind.Sub && pa && pb)
            {
                if (!_runtime && !CType.Same(a.Ty.Base!.Unq, b.Ty.Base!.Unq)) throw Err(pos, $"invalid operands '{a.Ty}' and '{b.Ty}' to binary '{Spelling(op)}'");
                Expr d = Binary(ExprKind.Sub, Cast(a, CType.Long), Cast(b, CType.Long), pos);
                Expr s = Cast(SizeOf(a.Ty.Base!, pos), CType.Long);
                return s is { Kind: ExprKind.Int, I: 1 } ? d : Binary(ExprKind.Div, d, s, pos);
            }
            throw Err(pos, $"invalid operands '{a.Ty}' and '{b.Ty}' to binary '{Spelling(op)}'");
        }
        CType t;
        bool shift = op is ExprKind.Shl or ExprKind.Shr;
        if (op is ExprKind.Rem or ExprKind.BitAnd or ExprKind.BitOr or ExprKind.BitXor || shift)
            if (!a.Ty.IsInteger || !b.Ty.IsInteger) throw Err(pos, $"invalid operands '{a.Ty}' and '{b.Ty}' to binary '{Spelling(op)}'");
        if (shift)
        {
            t = Promoted(a);
            a = Cast(a, t);
            b = Cast(Promote(b), CType.Int);
        }
        else
        {
            t = Common(a, b);
            a = Cast(a, t);
            b = Cast(b, t);
        }
        if (t.Bits != 0)
        {
            CType c = CalcOf(t);
            Expr x = Fold(new Expr(op, cmp ? CType.Int : c, pos) { A = Cast(a, c), B = shift ? b : Cast(b, c) });
            return cmp ? x : Cast(x, t);
        }
        CType rt = cmp ? CType.Int : t;
        if (a.Kind == ExprKind.Int && b.Kind == ExprKind.Int && FoldInt(op, a.I, b.I, t, out long v) && !(Checks != 0 && !_runtime && Overflows(op, a.I, b.I, t))) return IntLit(v, pos, rt);
        if (a.Kind == ExprKind.Float && b.Kind == ExprKind.Float)
        {
            if (cmp) return IntLit(op switch
            {
                ExprKind.Eq => a.F == b.F, ExprKind.Ne => a.F != b.F, ExprKind.Lt => a.F < b.F, ExprKind.Le => a.F <= b.F,
                ExprKind.Gt => a.F > b.F, _ => a.F >= b.F,
            } ? 1 : 0, pos);
            double r = op switch { ExprKind.Add => a.F + b.F, ExprKind.Sub => a.F - b.F, ExprKind.Mul => a.F * b.F, _ => a.F / b.F };
            // An invalid operation keeps the machine's sign of the NaN.
            if (!double.IsNaN(r) && !Inexact(op, a.F, b.F, r, t)) return new Expr(ExprKind.Float, t, pos) { F = t.Kind == TypeKind.Float || t.IsHalf ? (float)r : r };
            if (double.IsNaN(r)) return Fold(new Expr(op, rt, pos) { A = a, B = b });
        }
        return t.IsMemory ? Fold(new Expr(op, rt, pos) { A = a, B = b }) : new Expr(op, rt, pos) { A = a, B = b };
    }

    private bool Modal => _fn != null && !_constant && !_runtime;

    /// <summary>-frounding-math: the result depends on the rounding mode, and the program may have set one.</summary>
    private bool Inexact(ExprKind op, double a, double b, double r, CType t) => Rounding && Modal
        && ((t.Kind != TypeKind.Double && (float)r != r) || IR.Simplify.Rounded(op switch { ExprKind.Add => IR.Op.FAdd, ExprKind.Sub => IR.Op.FSub, ExprKind.Mul => IR.Op.FMul, _ => IR.Op.FDiv }, a, b, r));

    private static bool Compare(ExprKind op, ulong a, ulong b) => op switch
    {
        ExprKind.Eq => a == b, ExprKind.Ne => a != b, ExprKind.Lt => a < b, ExprKind.Le => a <= b, ExprKind.Gt => a > b, _ => a >= b,
    };

    /// <summary>The program is to report it when it runs.</summary>
    private static bool Overflows(ExprKind op, long a, long b, CType t)
    {
        if (t.IsUnsigned || t.Size < 4 || t.Is128) return false;
        Int128 r = op switch { ExprKind.Add => (Int128)a + b, ExprKind.Sub => (Int128)a - b, ExprKind.Mul => (Int128)a * b, ExprKind.Shl => (Int128)a << (int)b, _ => 0 };
        return t.Size == 4 ? r > int.MaxValue || r < int.MinValue : r > long.MaxValue || r < long.MinValue;
    }

    private static bool FoldInt(ExprKind op, long a, long b, CType t, out long v)
    {
        bool u = t.IsUnsigned, w = t.Size == 8;
        v = 0;
        if (t.Is128) return false;
        switch (op)
        {
            case ExprKind.Add: v = a + b; break;
            case ExprKind.Sub: v = a - b; break;
            case ExprKind.Mul: v = a * b; break;
            case ExprKind.Div:
                if (b == 0 || (!u && b == -1 && a == (w ? long.MinValue : int.MinValue))) return false;
                v = u ? (long)((ulong)a / (ulong)b) : a / b;
                break;
            case ExprKind.Rem:
                if (b == 0 || (!u && b == -1 && a == (w ? long.MinValue : int.MinValue))) return false;
                v = u ? (long)((ulong)a % (ulong)b) : a % b;
                break;
            case ExprKind.Shl:
                if (b < 0 || b >= t.Size * 8) return false;
                v = a << (int)b;
                break;
            case ExprKind.Shr:
                if (b < 0 || b >= t.Size * 8) return false;
                v = u ? (long)((ulong)a >> (int)b) : a >> (int)b;
                break;
            case ExprKind.BitAnd: v = a & b; break;
            case ExprKind.BitOr: v = a | b; break;
            case ExprKind.BitXor: v = a ^ b; break;
            case ExprKind.Eq: v = a == b ? 1 : 0; return true;
            case ExprKind.Ne: v = a != b ? 1 : 0; return true;
            case ExprKind.Lt: v = (u ? (ulong)a < (ulong)b : a < b) ? 1 : 0; return true;
            case ExprKind.Le: v = (u ? (ulong)a <= (ulong)b : a <= b) ? 1 : 0; return true;
            case ExprKind.Gt: v = (u ? (ulong)a > (ulong)b : a > b) ? 1 : 0; return true;
            case ExprKind.Ge: v = (u ? (ulong)a >= (ulong)b : a >= b) ? 1 : 0; return true;
            default: return false;
        }
        v = Wrap(v, t);
        return true;
    }

    private Expr ConvertAssign(Expr e, CType to, int pos)
    {
        e = Rvalue(e);
        CType from = e.Ty.Unq, t = to.Unq;
        if (_warn && t.IsFloat && from.IsInteger && _divisions.Count > 0) IntDivision(e, t);
        if ((t.IsArith || t.IsComplex) && (from.IsArith || from.IsComplex)) return Cast(e, t);
        if (t.Kind == TypeKind.Bool && from.IsPtr) return Cast(e, t);
        if (t.IsPtr)
        {
            if (from.IsPtr)
            {
                CType a = t.Base!.Unq, b = from.Base!.Unq;
                if (_warn) PointerConversion(e, to);
                if (_runtime || a.Kind == TypeKind.Void || b.Kind == TypeKind.Void || CType.Same(a, b) || IsNull(e)
                    || (a.IsInteger && b.IsInteger && a.Size == b.Size && Rank(a) == Rank(b))
                    || (a.Kind == TypeKind.Array && b.Kind == TypeKind.Array && CType.Same(a.Base!.Unq, b.Base!.Unq))) return Cast(e, t);
                // As the original: a handler without parameters, an address of code as one of data.
                if (b.Kind == TypeKind.Func && (a.Kind != TypeKind.Func || (b.Params.Length == 0 && CType.Same(a.Base!, b.Base!)))) return Cast(e, t);
                if (PermitsPointer(e, to)) return Cast(e, t);
                throw Err(pos, $"incompatible pointer types: '{e.Ty}' to '{to}'");
            }
            if (from.IsInteger && (_runtime || IsNull(e))) return Cast(e, t);
            if (from.IsInteger) return IntPointer(e, to);
            throw Err(e.Pos, $"cannot convert '{e.Ty}' to '{to}'");
        }
        if (from.IsPtr && t.IsInteger) return _runtime ? Cast(e, t) : IntPointer(e, to);
        if (t.Kind == TypeKind.Struct && CType.Same(t, from)) return e;
        if (t.IsVector && from.IsVector && t.Size == from.Size) return Cast(e, t);
        if (NumberOf(t) is { } n && (from.IsArith || from.IsComplex)) return As(Cast(e, n), t);
        if (_runtime && (t.IsArith || t.IsComplex) && NumberOf(from) is { } m) return Cast(As(e, m), t);
        throw Err(pos, $"cannot convert '{e.Ty}' to '{to}'");
    }

    private Expr MakeAssign(Expr l, Expr r, int pos) => l.Ty.Q != 0 && IsLockedAtomic(l) ? AtomicWrite(l, r, pos) :
        new(ExprKind.Assign, l.Ty.Unq, pos) { A = l, B = AssignedTo(r, l.Ty, pos) };

    private Expr AssignedTo(Expr r, CType to, int pos)
    {
        if (to.Kind == TypeKind.Struct && !(r = Rvalue(r)).Ty.IsVector && !CType.Same(r.Ty.Unq, to.Unq)) throw Err(r.Pos, $"incompatible types when assigning to type '{to}' from type '{r.Ty}'");
        return ConvertAssign(r, to, pos);
    }

    private Expr MakeAssignOp(ExprKind op, Expr l, Expr r, int pos)
    {
        CheckAssignable(l);
        r = Rvalue(r);
        if (l.Ty.Q != 0 && IsLockedAtomic(l))
        {
            var (set, v) = Once(r);
            return Then(set, AtomicUpdate(l, old => Binary(op, old, VarRef(v, pos), pos), false, pos));
        }
        if (l.Ty.IsPtr)
        {
            if (op is not (ExprKind.Add or ExprKind.Sub) || !r.Ty.IsInteger) throw Err(pos, $"invalid operands '{l.Ty}' and '{r.Ty}' to binary '{Spelling(op)}'");
            return new Expr(ExprKind.AssignOp, l.Ty.Unq, pos) { Op = op, A = l, B = Scaled(r, l.Ty.Base!, pos), Calc = l.Ty.Unq };
        }
        if (l.Ty.IsVector || l.Ty.IsComplex || r.Ty.IsComplex) return AssignThrough(op, l, r, pos);
        if (!l.Ty.IsArith || !r.Ty.IsArith) throw Err(pos, $"invalid operands '{l.Ty}' and '{r.Ty}' to binary '{Spelling(op)}'");
        if (op is ExprKind.Rem or ExprKind.BitAnd or ExprKind.BitOr or ExprKind.BitXor or ExprKind.Shl or ExprKind.Shr
            && (!l.Ty.IsInteger || !r.Ty.IsInteger)) throw Err(pos, $"invalid operands '{l.Ty}' and '{r.Ty}' to binary '{Spelling(op)}'");
        bool shift = op is ExprKind.Shl or ExprKind.Shr;
        CType calc = CalcOf(shift ? Promoted(l) : Common(l, r));
        return new Expr(ExprKind.AssignOp, l.Ty.Unq, pos)
        {
            Op = op, A = l, B = shift ? Cast(Promote(r), CType.Int) : Cast(r, calc), Calc = calc,
        };
    }

    private Expr IncDec(Expr l, int step, bool post, int pos)
    {
        CheckAssignable(l, step > 0 ? "increment" : "decrement");
        if (l.Ty.Q != 0 && IsLockedAtomic(l)) return AtomicUpdate(l, old => Binary(step > 0 ? ExprKind.Add : ExprKind.Sub, old, IntLit(1, pos), pos), post, pos);
        if (l.Ty.IsVector || l.Ty.IsComplex) return IncDecThrough(l, step, post, pos);
        if (!l.Ty.IsScalar) throw Err(pos, $"invalid operand '{l.Ty}'");
        if (l.Ty.IsPtr)
        {
            Expr s = SizeOf(l.Ty.Base!, pos);
            if (s.Kind != ExprKind.Int) return IncDecThrough(l, step, post, pos);
            return new Expr(ExprKind.IncDec, l.Ty.Unq, pos) { A = l, I = step * s.I, Post = post, Calc = l.Ty.Unq };
        }
        return new Expr(ExprKind.IncDec, l.Ty.Unq, pos) { A = l, I = step, Post = post, Calc = CalcOf(Common(l, IntLit(0, pos))) };
    }

    private Expr MakeDeref(Expr p, int pos)
    {
        p = Rvalue(p);
        if (!p.Ty.IsPtr) throw Err(pos, $"indirection requires a pointer operand ('{p.Ty}' invalid)");
        if (p.Kind == ExprKind.AddrOf && CType.Same(p.A!.Ty, p.Ty.Base!, true)) return p.A!;
        return new Expr(ExprKind.Deref, p.Ty.Base!, pos) { A = p };
    }

    private Expr MakeAddr(Expr e, int pos)
    {
        if (e.Ty.Kind == TypeKind.Func) return Rvalue(e);
        if (e is { Kind: ExprKind.Deref, A: { Kind: ExprKind.Add, Calc: not null } sum }) sum.Post = true;
        if (e.Kind == ExprKind.Deref) return e.A!.IsLvalue ? new Expr(ExprKind.Cast, e.Ty.Ptr, pos) { A = e.A } : e.A!;
        if (!e.IsLvalue && e.Ty.Kind != TypeKind.Struct) throw Err(pos, "cannot take the address of an rvalue");
        if (e is { Kind: ExprKind.Member, Fld.BitWidth: > 0 }) throw Err(pos, "cannot take the address of a bit-field");
        for (Expr b = e; ; b = b.A!)
        {
            if (b.V != null) b.V.AddrTaken = true;
            if (b.Kind != ExprKind.Member) break;
        }
        return new Expr(ExprKind.AddrOf, e.Ty.Ptr, pos) { A = e };
    }

    private Expr MakeMember(Expr s, int name, int pos)
    {
        // The array that the header of the intrinsics names a vector's elements by.
        if (s.Ty.IsVector && _names.Name(name) is "__ftl_v" or "__ftl_vy" or "__ftl_vz")
        {
            CType to = CType.ArrayOf(s.Ty.Base!.With(s.Ty.Q), s.Ty.Count).Ptr;
            if (s.IsLvalue) return MakeDeref(Cast(MakeAddr(s, pos), to, true), pos);
            var (set, v) = Once(s);
            return Then(set, Cast(MakeAddr(VarRef(v, pos), pos), to.Base!.Base!.Ptr, true));
        }
        if (s.Ty.Kind != TypeKind.Struct) throw Err(pos, $"request for member '{_names.Name(name)}' in an expression of non-struct/union type '{s.Ty}'");
        if (!s.Ty.Struct!.Complete) throw Err(pos, $"member access into incomplete type '{s.Ty}'");
        Field f = FindField(s.Ty, name) ?? throw NoMember(s.Ty, name, pos);
        return new Expr(ExprKind.Member, f.Ty.With(s.Ty.Q), pos) { A = s, Fld = f };
    }

    private Expr MakeCond(Expr c, Expr a, Expr b, int pos)
    {
        if (c.Ty.IsVector) return VectorSelect(c, Rvalue(a), Rvalue(b), pos);
        c = Truth(c);
        a = Rvalue(a);
        b = Rvalue(b);
        CType t;
        if (a.Ty.IsArith && b.Ty.IsArith) t = Common(a, b);
        else if ((a.Ty.IsComplex || b.Ty.IsComplex) && (a.Ty.IsComplex || a.Ty.IsArith) && (b.Ty.IsComplex || b.Ty.IsArith))
            t = CommonOf(a.Ty.IsComplex ? a.Ty.Base! : Promoted(a), b.Ty.IsComplex ? b.Ty.Base! : Promoted(b)).Complex;
        else if (a.Ty.Kind == TypeKind.Void || b.Ty.Kind == TypeKind.Void) t = CType.Void;
        else if (a.Ty.IsPtr && b.Ty.IsPtr)
        {
            CType x = a.Ty.Base!, y = b.Ty.Base!;
            Quals q = (x.Q | y.Q) & ~Quals.Restrict;
            if (IsNull(a) && !IsNull(b)) t = b.Ty.Unq;
            else if (IsNull(b)) t = a.Ty.Unq;
            else if (CType.Same(x.Unq, y.Unq)) t = (x.Kind == TypeKind.Array && x.Count < 0 && !x.IsVla ? y : x).With(q).Ptr;
            // The qualifiers of an array are its elements'.
            else if (x.Kind == TypeKind.Array && y.Kind == TypeKind.Array && !x.IsVla && !y.IsVla && CType.Same(x.Base!.Unq, y.Base!.Unq) && (x.Count == y.Count || x.Count < 0 || y.Count < 0))
                t = CType.ArrayOf(x.Base.With(x.Base.Q | y.Base.Q), Math.Max(x.Count, y.Count)).Ptr;
            else if (x.Kind == TypeKind.Func && y.Kind == TypeKind.Func) t = b.Ty.Unq;
            // Of unrelated types too, as GCC does it (with a warning).
            else t = CType.Void.With((q | ElementQuals(x) | ElementQuals(y)) & ~Quals.Restrict).Ptr;
        }
        else if (a.Ty.IsPtr && b.Ty.IsInteger) t = a.Ty.Unq;
        else if (b.Ty.IsPtr && a.Ty.IsInteger) t = b.Ty.Unq;
        else if (CType.Same(a.Ty, b.Ty)) t = a.Ty.Unq;
        else throw Err(pos, $"operands to '?:' have different types '{a.Ty}' and '{b.Ty}'");
        a = Cast(a, t);
        b = Cast(b, t);
        if (c.Kind == ExprKind.Int)
        {
            Expr r = c.I != 0 ? a : b;
            if (!r.IsLvalue || t.Kind == TypeKind.Struct) return r;
        }
        return new Expr(ExprKind.Cond, t, pos) { A = c, B = a, C = b };
    }

    // ---- constants ----

    private long ConstInt() => ConstIntOf(Rvalue(Conditional()));

    private long ConstIntOf(Expr e) => TryConstInt(e, out long v) ? v : throw Err(e.Pos, "expression is not an integer constant");

    private bool TryConstInt(Expr e, out long v)
    {
        v = 0;
        if (!e.Ty.IsInteger) return false;
        if (e.Kind == ExprKind.Int) { v = e.I; return true; }
        _strict = true;
        bool ok = Eval(e, out Const c) && !c.IsAddress;
        _strict = false;
        v = c.I;
        return ok;
    }

    private bool _strict;   // no values of const variables

    private static Quals ElementQuals(CType t)
    {
        while (t.Kind == TypeKind.Array) t = t.Base!;
        return t.Q;
    }

    /// <summary>The width of a bit-field, which GCC also takes from a const variable.</summary>
    private long BitWidth(Expr e)
    {
        if (TryConstInt(e, out long v)) return v;
        bool outer = _static;
        _static = true;
        bool ok = e.Ty.IsInteger && Eval(e, out Const c) && !c.IsAddress && (v = c.I) == c.I;
        _static = outer;
        return ok ? v : throw Err(e.Pos, "expression is not an integer constant");
    }

    /// <summary>The address an lvalue denotes, when it is a link-time constant.</summary>
    private bool EvalAddr(Expr e, out Const c)
    {
        c = default;
        switch (e.Kind)
        {
            case ExprKind.Var or ExprKind.Str or ExprKind.CompoundLit:
                if (!e.V!.Global || e.V.Tls) return false;
                c.Base = e.V;
                return true;
            case ExprKind.Member:
                if (!EvalAddr(e.A!, out c)) return false;
                c.I += e.Fld!.Offset;
                return true;
            case ExprKind.Deref: return Eval(e.A!, out c);
            default: return false;
        }
    }

    private bool Eval(Expr e, out Const c)
    {
        c = default;
        CType t = e.Ty.Unq;
        switch (e.Kind)
        {
            case ExprKind.Int: c.I = e.I; c.Hi = t.IsUnsigned ? 0 : e.I >> 63; return true;
            case ExprKind.Float: c.F = e.F; return true;
            case ExprKind.LdConst: c.L = e.L; return true;
            case ExprKind.Quad: c.I = e.I; c.Hi = (long)e.L.M; return true;
            case ExprKind.FuncRef: c.Fn = e.Fn; return true;
            case ExprKind.LabelAddr: c.Label = e.Label; return true;
            case ExprKind.Decay or ExprKind.AddrOf: return EvalAddr(e.A!, out c);
            case ExprKind.Var when _static && e.V is { Global: false, Init: { } init } && (e.Ty.Q & (Quals.Const | Quals.Volatile)) == Quals.Const: return Eval(init, out c);
            case ExprKind.CompoundLit:
                if (_strict || t.IsMemory || !t.IsScalar || e.V is not { Data: { } bytes } made) return false;
                if (made.Relocs.Count == 0) return Read(bytes, t, ref c);
                Reloc r0 = made.Relocs[0];
                c = new Const { Base = r0.Target, Fn = r0.Fn, I = r0.Addend, Label = r0.Label, Minus = r0.Minus };
                return true;
            case ExprKind.Var:
                return !_strict && e.V is { Global: true, Data: { } d, Relocs.Count: 0 } && (e.Ty.Q & (Quals.Const | Quals.Volatile)) == Quals.Const && t.IsScalar
                    && !t.IsMemory && Read(d, t, ref c);
            case ExprKind.Member or ExprKind.Deref:
            {
                if (_strict || t.IsMemory || e.Fld is { BitWidth: > 0 } || !EvalAddr(e, out Const a) || a.Base is not { Data: { } b, Relocs.Count: 0 } g
                    || !g.IsString && !(g.Ty.Kind == TypeKind.Array ? g.Ty.Base! : g.Ty).Q.HasFlag(Quals.Const) || a.I < 0 || a.I + t.Size > b.Length) return false;
                return Read(b.AsSpan((int)a.I), t, ref c);
            }
            case ExprKind.Cond:
                return Eval(e.A!, out Const q) && !q.IsAddress && Eval(q.I != 0 ? e.B! : e.C!, out c);
            case ExprKind.Comma: return false;
            case ExprKind.Neg:
                if (!Eval(e.A!, out c) || c.IsAddress) return false;
                if (t.IsFloat) c = FloatFormat.Negate(c, t);
                else Set(ref c, -Get(c), t);
                return true;
            case ExprKind.BitNot:
                if (!Eval(e.A!, out c) || c.IsAddress) return false;
                Set(ref c, ~Get(c), t);
                return true;
            case ExprKind.LogNot:
                if (!Eval(e.A!, out c) || c.IsAddress) return false;
                c.I ^= 1;
                return true;
            case ExprKind.LogAnd or ExprKind.LogOr:
            {
                if (!Eval(e.A!, out c)) return false;
                bool av = c.IsAddress || c.I != 0;
                if (av == (e.Kind == ExprKind.LogOr)) { c = new Const { I = av ? 1 : 0 }; return true; }
                return Eval(e.B!, out c);
            }
            case ExprKind.Cast: return EvalCast(e, t, out c);
            case ExprKind.StmtExpr: return false;
            case ExprKind.Call: return EvalCall(e, t, out c);
            case ExprKind.Builtin when e is { Name: "as", Args: [{ Kind: ExprKind.Call } call] }: return EvalCall(call, t, out c);
        }
        if (e.Kind is < ExprKind.Add or > ExprKind.Ge) return false;
        return Eval(e.A!, out Const x) && Eval(e.B!, out Const y) && EvalBinary(e.Kind, x, y, e.A!.Ty.Unq, out c);
    }

    private bool EvalBinary(ExprKind kind, in Const x, in Const y, CType ot, out Const c)
    {
        c = default;
        if (x.IsAddress || y.IsAddress)
        {
            if (kind == ExprKind.Add && !(x.IsAddress && y.IsAddress)) { c = x.IsAddress ? x : y; c.I = x.I + y.I; return true; }
            if (kind == ExprKind.Sub && !y.IsAddress) { c = x; c.I = x.I - y.I; return true; }
            if (x.Base == y.Base && x.Fn == y.Fn && x.Label == y.Label && x.Minus == y.Minus && x.O == y.O)
            {
                if (kind == ExprKind.Sub) { c.I = x.I - y.I; return true; }
                if (kind is >= ExprKind.Eq and <= ExprKind.Ge) { c.I = Compare(kind, (ulong)x.I, (ulong)y.I) ? 1 : 0; return true; }
            }
            if (kind is ExprKind.Eq or ExprKind.Ne && (x.IsAddress != y.IsAddress) && (x.IsAddress ? y.I : x.I) == 0) { c.I = kind == ExprKind.Ne ? 1 : 0; return true; }
            if (_static && kind is >= ExprKind.Eq and <= ExprKind.Ge && x.IsAddress != y.IsAddress && (x.IsAddress ? y.I : x.I) == 0)
            {
                c.I = Compare(kind, x.IsAddress ? 1u : 0, y.IsAddress ? 1u : 0) ? 1 : 0;
                return true;
            }
            // Two objects have two addresses.
            if (kind is ExprKind.Eq or ExprKind.Ne && x is { Base: { Weak: false, AliasName: null } o1, Minus: null } && y is { Base: { Weak: false, AliasName: null } o2, Minus: null } && o1 != o2 && (_static || (o1.Defined || o1.Static) && (o2.Defined || o2.Static))
                && x.I >= 0 && y.I >= 0 && x.I < o1.Ty.Size && y.I < o2.Ty.Size && !o1.IsString && !o2.IsString) { c.I = kind == ExprKind.Ne ? 1 : 0; return true; }
            return kind is ExprKind.Add or ExprKind.Sub && LabelSum(x, kind == ExprKind.Add ? y : y with { I = -y.I, Label = y.Minus, Minus = y.Label }, out c);
        }
        if (ot.IsMemory && ot.IsFloat)
        {
            if (kind is < ExprKind.Eq) return FloatFormat.Arith(kind, x, y, ot, out c);
            int o2 = FloatFormat.Compare(x, y, ot);
            c.I = kind switch
            {
                ExprKind.Eq => o2 == 0, ExprKind.Ne => o2 != 0, ExprKind.Lt => o2 == -1, ExprKind.Le => o2 is -1 or 0, ExprKind.Gt => o2 == 1, _ => o2 is 0 or 1,
            } ? 1 : 0;
            return true;
        }
        if (ot.IsFloat)
        {
            double r = 0;
            switch (kind)
            {
                case ExprKind.Add: r = x.F + y.F; break;
                case ExprKind.Sub: r = x.F - y.F; break;
                case ExprKind.Mul: r = x.F * y.F; break;
                case ExprKind.Div: r = x.F / y.F; break;
                case ExprKind.Eq: c.I = x.F == y.F ? 1 : 0; return true;
                case ExprKind.Ne: c.I = x.F != y.F ? 1 : 0; return true;
                case ExprKind.Lt: c.I = x.F < y.F ? 1 : 0; return true;
                case ExprKind.Le: c.I = x.F <= y.F ? 1 : 0; return true;
                case ExprKind.Gt: c.I = x.F > y.F ? 1 : 0; return true;
                case ExprKind.Ge: c.I = x.F >= y.F ? 1 : 0; return true;
                default: return false;
            }
            c.F = ot.Kind == TypeKind.Float || ot.IsHalf ? (float)r : r;
            return true;
        }
        if (!ot.Is128)
        {
            if (!FoldInt(kind, x.I, y.I, ot.IsPtr ? CType.ULong : ot, out long v)) return false;
            c.I = v;
            return true;
        }
        Int128 p = Get(x), s = Get(y);
        bool u = ot.IsUnsigned;
        switch (kind)
        {
            case ExprKind.Add: Set(ref c, p + s, ot); return true;
            case ExprKind.Sub: Set(ref c, p - s, ot); return true;
            case ExprKind.Mul: Set(ref c, p * s, ot); return true;
            case ExprKind.Div: if (s == 0) return false; Set(ref c, u ? (Int128)((UInt128)p / (UInt128)s) : p / s, ot); return true;
            case ExprKind.Rem: if (s == 0) return false; Set(ref c, u ? (Int128)((UInt128)p % (UInt128)s) : p % s, ot); return true;
            case ExprKind.Shl: Set(ref c, p << (int)y.I, ot); return true;
            case ExprKind.Shr: Set(ref c, u ? (Int128)((UInt128)p >> (int)y.I) : p >> (int)y.I, ot); return true;
            case ExprKind.BitAnd: Set(ref c, p & s, ot); return true;
            case ExprKind.BitOr: Set(ref c, p | s, ot); return true;
            case ExprKind.BitXor: Set(ref c, p ^ s, ot); return true;
        }
        int o = u ? ((UInt128)p).CompareTo((UInt128)s) : p.CompareTo(s);
        c.I = kind switch
        {
            ExprKind.Eq => o == 0, ExprKind.Ne => o != 0, ExprKind.Lt => o < 0, ExprKind.Le => o <= 0, ExprKind.Gt => o > 0, _ => o >= 0,
        } ? 1 : 0;
        return true;
    }

    /// <summary>Of sums of labels' addresses what is left is a number, a label or the difference of two.</summary>
    private static bool LabelSum(Const x, Const y, out Const c)
    {
        c = new Const { I = x.I + y.I };
        if (x.Base != null || y.Base != null || x.Fn != null || y.Fn != null || x.O != y.O) return false;
        if (x.Label == y.Minus) x.Label = y.Minus = null;
        if (y.Label == x.Minus) y.Label = x.Minus = null;
        if ((x.Label != null && y.Label != null) || (x.Minus != null && y.Minus != null)) return false;
        (c.Label, c.Minus) = (x.Label ?? y.Label, x.Minus ?? y.Minus);
        return c.Label != null || c.Minus == null;
    }

    private static Int128 Get(in Const c) => new((ulong)c.Hi, (ulong)c.I);

    private static void Set(ref Const c, Int128 v, CType t)
    {
        if (t.Is128 && t.Bits is > 0 and < 128) v = t.IsUnsigned ? v & (Int128)((UInt128.One << t.Bits) - 1) : v << (128 - t.Bits) >> (128 - t.Bits);
        c.I = Wrap((long)(ulong)(UInt128)v, t);
        c.Hi = t.Is128 ? (long)(ulong)((UInt128)v >> 64) : t.IsUnsigned ? 0 : c.I >> 63;
    }

    private static bool Read(ReadOnlySpan<byte> d, CType t, ref Const c)
    {
        if (t.Kind == TypeKind.Float) c.F = BinaryPrimitives.ReadSingleLittleEndian(d);
        else if (t.Kind == TypeKind.Double || t is { Kind: TypeKind.LDouble, IsX87: false }) c.F = BinaryPrimitives.ReadDoubleLittleEndian(d);
        else if (t.Kind == TypeKind.Float16) c.F = (double)BinaryPrimitives.ReadHalfLittleEndian(d);
        else if (t.Kind == TypeKind.BFloat16) c.F = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadUInt16LittleEndian(d) << 16);
        else
        {
            Span<byte> b = stackalloc byte[8];
            b.Clear();
            d[..(int)t.Size].CopyTo(b);
            c.I = Wrap(BinaryPrimitives.ReadInt64LittleEndian(b), t);
            c.Hi = t.IsUnsigned ? 0 : c.I >> 63;
        }
        return true;
    }

    private bool EvalCast(Expr e, CType t, out Const c)
    {
        c = default;
        return Eval(e.A!, out Const a) && ConvertConst(a, e.A!.Ty.Unq, t, out c);
    }

    private bool ConvertConst(Const a, CType f, CType t, out Const c)
    {
        c = default;
        if (a.IsAddress)
        {
            c = a;
            if (t.Kind == TypeKind.Bool) { c = new Const { I = 1 }; return true; }
            return t.IsPtr || (t.IsInteger && (t.Size == 8 || (t.Size == 4 && a.Minus != null)));
        }
        if (f.IsFloat)
        {
            if (t.IsFloat) c = f.Kind == t.Kind && !f.IsHalf ? a : t.Kind == TypeKind.Double && !f.IsMemory ? a
                : FloatFormat.Convert(a, f.IsHalf ? CType.Float : f, t);
            else if (t.Kind == TypeKind.Bool) c.I = FloatFormat.IsZero(a, f) ? 0 : 1;
            else
            {
                if (!FloatFormat.ToInt(a, f, t, out Int128 n))
                {
                    if (!_static) return false;
                    // Out of range: undefined; GCC and Clang take the nearest value.
                    int w = Width(t);
                    n = FloatFormat.IsNaN(a, f) ? 0 : FloatFormat.IsNegative(a, f) ? t.IsUnsigned ? 0 : -(Int128.One << w - 1) : (Int128)((UInt128.One << (t.IsUnsigned ? w : w - 1)) - 1);
                }
                Set(ref c, n, t);
            }
            return true;
        }
        Int128 v = Get(a);
        if (t.IsFloat) c = FloatFormat.FromInt(v, f.IsUnsigned, t);
        else if (t.Kind == TypeKind.Bool) c.I = v != 0 ? 1 : 0;
        else Set(ref c, v, t);
        return true;
    }
}
