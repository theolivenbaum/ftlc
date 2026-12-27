using System.Numerics;

namespace Ftlc.Front;

/// <summary>A binary floating-point format, and exact arithmetic on constants in it (rounded once, to even).</summary>
public sealed class FloatFormat(int bits, int minBit, int maxExp)
{
    public readonly int Bits = bits, MinBit = minBit, MaxExp = maxExp;

    public static readonly FloatFormat Half = new(11, -24, 15), Brain = new(8, -133, 127), Single = new(24, -149, 127), Double = new(53, -1074, 1023),
        X87 = new(64, -16445, 16383), Quad = new(113, -16494, 16383);

    public static FloatFormat Of(CType t) => t.Kind switch
    {
        TypeKind.Float16 => Half, TypeKind.BFloat16 => Brain, TypeKind.Float => Single, TypeKind.Float128 => Quad,
        TypeKind.LDouble when t.IsLd80 => X87, _ => Double,
    };

    private enum Class { Finite, Inf, NaN }

    /// <summary>M * 2^E when finite.</summary>
    private readonly record struct Big(Class C, bool Neg, BigInteger M, int E);

    private static Big Decode(in Const c, CType t)
    {
        if (t.Kind == TypeKind.Float128)
        {
            UInt128 q = new((ulong)c.Hi, (ulong)c.I);
            int e = (int)(q >> 112) & 0x7FFF;
            UInt128 f = q & ((UInt128.One << 112) - 1);
            bool neg = c.Hi < 0;
            if (e == 0x7FFF) return new Big(f == 0 ? Class.Inf : Class.NaN, neg, 0, 0);
            return e == 0 ? new Big(Class.Finite, neg, f, -16494) : new Big(Class.Finite, neg, f | UInt128.One << 112, e - 16383 - 112);
        }
        if (t.IsLd80)
        {
            int e = c.L.Se & 0x7FFF;
            bool neg = (c.L.Se & 0x8000) != 0;
            if (e == 0x7FFF) return new Big(c.L.M << 1 == 0 ? Class.Inf : Class.NaN, neg, 0, 0);
            return new Big(Class.Finite, neg, c.L.M, Math.Max(e, 1) - 16383 - 63);
        }
        long b = BitConverter.DoubleToInt64Bits(c.F);
        int x = (int)(b >> 52) & 0x7FF;
        long m = b & 0xFFFFFFFFFFFFF;
        if (x == 0x7FF) return new Big(m == 0 ? Class.Inf : Class.NaN, b < 0, 0, 0);
        return x == 0 ? new Big(Class.Finite, b < 0, m, -1074) : new Big(Class.Finite, b < 0, m | 1L << 52, x - 1075);
    }

    /// <summary>The value nearest to num/den, in the representation that constants of <paramref name="t"/> have.</summary>
    public static Const Encode(CType t, bool neg, BigInteger num, BigInteger den)
    {
        FloatFormat f = Of(t);
        var (m, e) = Literals.RoundTo(num, den, f.Bits, f.MinBit);
        return Make(t, neg, m, e, e > f.MaxExp);
    }

    private static Const Make(CType t, bool neg, BigInteger m, int e, bool inf)
    {
        FloatFormat f = Of(t);
        var c = new Const();
        if (t.Kind == TypeKind.Float128)
        {
            UInt128 q = inf ? (UInt128)0x7FFF << 112 : m.IsZero ? 0 : (UInt128)m >> 112 == 0 ? (UInt128)m : ((UInt128)m & ((UInt128.One << 112) - 1)) | (UInt128)(e + 16383) << 112;
            if (neg) q |= UInt128.One << 127;
            c.I = (long)(ulong)q;
            c.Hi = (long)(ulong)(q >> 64);
        }
        else if (t.IsLd80)
        {
            c.L = inf ? new Ld80(1UL << 63, 0x7FFF) : m.IsZero ? default : new Ld80((ulong)m, (ushort)((ulong)m >> 63 == 0 ? 0 : e + 16383));
            if (neg) c.L = c.L.Negate();
        }
        else
        {
            c.F = inf ? double.PositiveInfinity : Math.ScaleB((double)m, e - (f.Bits - 1));
            if (neg) c.F = -c.F;
        }
        return c;
    }

    public static bool IsNaN(in Const c, CType t) => Decode(c, t).C == Class.NaN;
    private static bool IsQuiet(in Const c, CType t) =>
        t.Kind == TypeKind.Float128 ? (c.Hi >> 47 & 1) != 0 : t.IsLd80 ? (c.L.M >> 62 & 1) != 0 : (BitConverter.DoubleToInt64Bits(c.F) >> 51 & 1) != 0;
    public static bool IsNegative(in Const c, CType t) => Compare(c, FromInt(0, false, t), t) == -1;
    public delegate bool Test(in Const c, CType t);
    public static bool IsZero(in Const c, CType t) => Decode(c, t) is { C: Class.Finite, M.IsZero: true };
    public static Const Infinity(CType t, bool neg = false) => Make(t, neg, 0, 0, true);
    public static Const One(CType t) => Encode(t, false, 1, 1);
    /// <summary>The largest finite value; the smallest normal one.</summary>
    public static Const Largest(CType t) => Make(t, false, (BigInteger.One << Of(t).Bits) - 1, Of(t).MaxExp, false);
    public static Const Smallest(CType t) => Make(t, false, BigInteger.One << (Of(t).Bits - 1), 1 - Of(t).MaxExp, false);

    /// <summary>A NaN with its payload's low bits.</summary>
    public static Const NaN(CType t, ulong payload, bool quiet)
    {
        var c = new Const();
        FloatFormat f = Of(t);
        if (t.Kind == TypeKind.Float128)
        {
            c.I = (long)payload;
            c.Hi = 0x7FFFL << 48 | (quiet ? 1L << 47 : payload == 0 ? 1L << 46 : 0);
        }
        else if (t.IsLd80)
            c.L = new Ld80(1UL << 63 | (quiet ? 1UL << 62 : 0) | (payload & (1UL << 62) - 1) | (!quiet && payload == 0 ? 1UL << 61 : 0), 0x7FFF);
        else
        {
            // A constant is a double: the fraction's bits on top.
            int fraction = f.Bits - 1;
            ulong m = payload & ((1UL << (fraction - 1)) - 1);
            m |= quiet ? 1UL << (fraction - 1) : m == 0 ? 1UL << (fraction - 2) : 0;
            c.F = BitConverter.UInt64BitsToDouble(0x7FFUL << 52 | m << (52 - fraction));
        }
        return c;
    }

    private static BigInteger Shifted(BigInteger m, int e) => e >= 0 ? m << e : m;

    /// <summary>a op b, for + - * /; false when the result is a NaN (its sign is the machine's).</summary>
    public static bool Arith(ExprKind op, in Const a, in Const b, CType t, out Const r)
    {
        Big x = Decode(a, t), y = Decode(b, t);
        r = default;
        if (x.C == Class.NaN || y.C == Class.NaN)
        {
            // The first quiet one goes on; what a signaling one does is for run time.
            if ((x.C == Class.NaN && !IsQuiet(a, t)) || (y.C == Class.NaN && !IsQuiet(b, t))) return false;
            r = x.C == Class.NaN ? a : b;
            return true;
        }
        if (op == ExprKind.Sub) { y = y with { Neg = !y.Neg }; op = ExprKind.Add; }
        bool neg = x.Neg != y.Neg;
        if (op == ExprKind.Add)
        {
            if (x.C == Class.Inf || y.C == Class.Inf)
            {
                if (x.C == y.C && neg) return false;
                r = Infinity(t, x.C == Class.Inf ? x.Neg : y.Neg);
                return true;
            }
            int e = Math.Min(x.E, y.E);
            BigInteger s = (x.Neg ? -x.M : x.M) << (x.E - e), u = (y.Neg ? -y.M : y.M) << (y.E - e);
            BigInteger v = s + u;
            bool n = v.IsZero ? x.Neg && y.Neg : v.Sign < 0;
            v = BigInteger.Abs(v);
            r = Encode(t, n, Shifted(v, e), e >= 0 ? 1 : BigInteger.One << -e);
            return true;
        }
        bool xz = x.C == Class.Finite && x.M.IsZero, yz = y.C == Class.Finite && y.M.IsZero;
        if (op == ExprKind.Mul)
        {
            if (x.C == Class.Inf || y.C == Class.Inf)
            {
                if (xz || yz) return false;
                r = Infinity(t, neg);
                return true;
            }
            int e = x.E + y.E;
            r = Encode(t, neg, Shifted(x.M * y.M, e), e >= 0 ? 1 : BigInteger.One << -e);
            return true;
        }
        if (op != ExprKind.Div || (x.C == Class.Inf && y.C == Class.Inf) || (xz && yz)) return false;
        if (x.C == Class.Inf || yz) { r = Infinity(t, neg); return true; }
        if (y.C == Class.Inf) { r = Make(t, neg, 0, 0, false); return true; }
        int d = x.E - y.E;
        r = Encode(t, neg, Shifted(x.M, d), d >= 0 ? y.M : y.M << -d);
        return true;
    }

    /// <summary>-1, 0 or 1; 2 when unordered.</summary>
    public static int Compare(in Const a, in Const b, CType t)
    {
        Big x = Decode(a, t), y = Decode(b, t);
        if (x.C == Class.NaN || y.C == Class.NaN) return 2;
        if (x.C == Class.Inf || y.C == Class.Inf)
        {
            int i = x.C == Class.Inf ? x.Neg ? -1 : 1 : 0, j = y.C == Class.Inf ? y.Neg ? -1 : 1 : 0;
            return i.CompareTo(j);
        }
        int e = Math.Min(x.E, y.E);
        return ((x.Neg ? -x.M : x.M) << (x.E - e)).CompareTo((y.Neg ? -y.M : y.M) << (y.E - e));
    }

    public static Const Negate(in Const c, CType t)
    {
        Const r = c;
        if (t.Kind == TypeKind.Float128) r.Hi ^= long.MinValue;
        else if (t.IsLd80) r.L = c.L.Negate();
        else r.F = -c.F;
        return r;
    }

    public static Const Convert(in Const c, CType from, CType to)
    {
        if (from.Kind == to.Kind) return c;
        Big x = Decode(c, from);
        if (x.C == Class.NaN)
        {
            // The top bits of the fraction stay.
            Const r = NaN(to, 0, true);
            return x.Neg ? Negate(r, to) : r;
        }
        return x.C == Class.Inf ? Infinity(to, x.Neg) : Encode(to, x.Neg, Shifted(x.M, x.E), x.E >= 0 ? 1 : BigInteger.One << -x.E);
    }

    public static Const FromInt(Int128 v, bool unsigned, CType t)
    {
        BigInteger b = unsigned ? (UInt128)v : v;
        return Encode(t, b.Sign < 0, BigInteger.Abs(b), 1);
    }

    /// <summary>Towards zero; false when it is not in the range of <paramref name="t"/>.</summary>
    public static bool ToInt(in Const c, CType from, CType t, out Int128 v)
    {
        v = 0;
        Big x = Decode(c, from);
        if (x.C != Class.Finite) return false;
        BigInteger m = x.E >= 0 ? x.E > 200 ? BigInteger.One << 200 : x.M << x.E : x.M >> -x.E;
        if (x.Neg) m = -m;
        int bits = t.Bits != 0 ? t.Bits : (int)t.Size * 8;
        BigInteger hi = BigInteger.One << (t.IsUnsigned ? bits : bits - 1), lo = t.IsUnsigned ? 0 : -hi;
        if (m < lo || m >= hi) return false;
        v = t.IsUnsigned ? (Int128)(UInt128)m : (Int128)m;
        return true;
    }

    /// <summary>The bytes of a constant whose format is at most 64 bits wide.</summary>
    public static long Bits64(double d, CType t)
    {
        long b = BitConverter.DoubleToInt64Bits(d);
        if (Of(t) is { Bits: 53 }) return b;
        long sign = b >> 63 & 1;
        if (double.IsNaN(d))
        {
            int fb = Of(t).Bits - 1;
            return t.Kind switch
            {
                TypeKind.Float => sign << 31 | 0xFFL << 23, TypeKind.Float16 => sign << 15 | 0x1FL << 10, _ => sign << 15 | 0xFFL << 7,
            } | (b & 0xFFFFFFFFFFFFF) >> (52 - fb);
        }
        if (t.Kind == TypeKind.Float) return (uint)BitConverter.SingleToInt32Bits((float)d);
        if (t.Kind == TypeKind.Float16) return BitConverter.HalfToUInt16Bits((Half)d);
        // From a float that already is a bfloat16; else rounded once.
        Const c = Convert(new Const { F = d }, CType.Double, t);
        return (uint)BitConverter.SingleToInt32Bits((float)c.F) >> 16;
    }
}
