namespace Ftlc.IR;

/// <summary>Arithmetic of <c>float</c> values that C does in <c>double</c> (src/ir/narrow.cpp): in <c>float</c>, where the result is
/// the same, which is where nothing but the last conversion rounds, or where one operation rounds twice: 53 bits are enough
/// for that to be the same as rounding once (2 * 24 + 2).</summary>
public sealed partial class Simplify
{
    /// <summary>A float as a double, or a constant that is one.</summary>
    internal static bool IsFloat(Inst x) => x.Ty == Ty.F64 && (x.Op == Op.FExt || x.Op == Op.FConst && Fl(x) is var v && (double)(float)v == v);

    /// <summary>At least one is not a constant.</summary>
    private static bool Floats(Inst a, Inst b) => IsFloat(a) && IsFloat(b) && (a.Op == Op.FExt || b.Op == Op.FExt);

    private Inst Single(Inst x) => x.Op == Op.FExt ? x.A! : FC(Ty.F32, Fl(x));

    /// <summary>What does not round: done before the conversion to double.</summary>
    private Inst Outwards(Inst i)
    {
        if (i.Volatile || i.Ty != Ty.F64 || !(i.B == null ? i.A!.Op == Op.FExt : Floats(i.A!, i.B))) return i;
        Inst n = New(i.Op, Ty.F32, Single(i.A!), i.B == null ? null : Single(i.B), i.Imm);
        return Become(i, Op.FExt, n);
    }

    /// <summary>The conversion to float of a result.</summary>
    private Inst Shorter(Inst i, Inst a)
    {
        if (i.Volatile || a.Volatile || a.Ty != Ty.F64) return i;
        switch (a.Op)
        {
            case Op.FAdd or Op.FSub or Op.FMul or Op.FDiv when Floats(a.A!, a.B!): return Become(i, a.Op, Single(a.A!), Single(a.B!));
            case Op.FSqrt when a.A!.Op == Op.FExt: return Become(i, Op.FSqrt, a.A.A);
            case Op.SIToF or Op.UIToF when a.A!.Ty == Ty.I32: return Become(i, a.Op, a.A);
            default: return i;
        }
    }

    /// <summary>The sign, by way of the bits.</summary>
    private Inst Signs(Inst i, Inst a)
    {
        long top = i.Ty == Ty.F64 ? long.MinValue : int.MinValue;
        Inst? Of(Inst x) => x.Op == Op.FBits && x.A!.Ty == i.Ty ? x.A : null;
        if (a.B is { IsConst: true } c)
        {
            if (a.Op == Op.And && c.Imm == ~top && Of(a.A!) is { } x) return Become(i, Op.FAbs, x);
            if (a.Op == Op.Xor && c.Imm == top && Of(a.A!) is { } y) return Become(i, Op.FNeg, y);
        }
        else if (a.Op == Op.Or && a.A is { Op: Op.And, B.IsConst: true } p && a.B is { Op: Op.And, B.IsConst: true } q)
        {
            if (p.B!.Imm == top) (p, q) = (q, p);
            if (p.B!.Imm == ~top && q.B!.Imm == top && Of(p.A!) is { } size && Of(q.A!) is { } sign) return Become(i, Op.FCopysign, size, sign);
        }
        return i;
    }

    private Inst? Power(Inst i)
    {
        Inst x = i.Args![0];
        if (_f.Rounding || i.A != null) return null;
        switch (Fl(i.Args[1]))
        {
            case 0: return FC(i.Ty, 1);
            case 1: return x;
            case 2: return New(Op.FMul, i.Ty, x, x);
            case -1: return New(Op.FDiv, i.Ty, FC(i.Ty, 1), x);
            default: return null;
        }
    }
}
