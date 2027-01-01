using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>Local rewrites: constant folding, identities, canonical forms (constants on the right, addends in loads).</summary>
public sealed partial class Simplify(Function f)
{
    private readonly Function _f = f;
    private readonly List<Inst> _out = [];
    private Block _b = null!;
    private bool _changed;

    /// <summary>Expands division by constants as well; late, since GVN sees more in the plain form.</summary>
    public bool Late;

    public static bool Run(Function f, bool late = false)
    {
        var s = new Simplify(f) { Late = late };
        bool any = false;
        for (int round = 0; round < 6; round++)
        {
            if (!s.Once()) break;
            any = true;
        }
        return any;
    }

    /// <summary>r is not what x op y is exactly.</summary>
    public static bool Rounded(Op op, double x, double y, double r)
    {
        if (!double.IsFinite(r)) return double.IsFinite(x) && double.IsFinite(y) && !(op == Op.FDiv && y == 0);
        if (r != 0 && Math.Abs(r) < 1e-290) return true;       // the test itself would not be exact
        switch (op)
        {
            case Op.FMul: return Math.FusedMultiplyAdd(x, y, -r) != 0;
            case Op.FDiv: return Math.FusedMultiplyAdd(r, y, -x) != 0;
            default:
                if (op == Op.FSub) y = -y;
                double z = r - x;
                return x - (r - z) + (y - z) != 0;
        }
    }

    private bool Once()
    {
        _changed = false;
        foreach (Block b in _f.Blocks)
        {
            _b = b;
            _out.Clear();
            foreach (Inst i in b.Insts)
            {
                i.ResolveOps();
                if (i.Op == Op.Phi)
                {
                    if (TrivialPhi(i) is { } v) { i.Fwd = v; _changed = true; } else _out.Add(i);
                    continue;
                }
                Inst r = Visit(i);
                if (r != i) { i.Fwd = r; _changed = true; }
                else _out.Add(i);
            }
            // Most blocks stay as they are.
            ReadOnlySpan<Inst> now = CollectionsMarshal.AsSpan(_out), was = CollectionsMarshal.AsSpan(b.Insts);
            if (Function.Same(now, was)) continue;
            CollectionsMarshal.SetCount(b.Insts, now.Length);
            now.CopyTo(CollectionsMarshal.AsSpan(b.Insts));
        }
        if (_changed)
        {
            _f.ResolveAll();
            _f.Rebuild();
        }
        return _changed;
    }

    private static Inst? TrivialPhi(Inst p)
    {
        Inst? one = null;
        foreach (Inst a0 in p.Args!)
        {
            Inst a = a0.Resolve();
            if (a == p || a == one) continue;
            if (one != null) return null;
            one = a;
        }
        return one;
    }

    private Inst New(Op op, Ty ty, Inst? a = null, Inst? b = null, long imm = 0)
    {
        var i = new Inst(op, ty) { A = a, B = b, Imm = imm, Block = _b };
        Inst r = Visit(i);
        if (r == i) _out.Add(i);
        return r;
    }

    private Inst C(Ty t, long v)
    {
        var i = new Inst(Op.Const, t) { Imm = t == Ty.I32 ? (int)v : v, Block = _b };
        _out.Add(i);
        return i;
    }

    private Inst FC(Ty t, double v)
    {
        var i = new Inst(Op.FConst, t) { Imm = t == Ty.F32 ? BitConverter.SingleToInt32Bits((float)v) : BitConverter.DoubleToInt64Bits(v), Block = _b };
        _out.Add(i);
        return i;
    }

    private Inst Become(Inst i, Op op, Inst? a, Inst? b = null, long imm = 0, bool nsw = false)
    {
        (i.Op, i.A, i.B, i.C, i.Imm, i.Nsw) = (op, a, b, null, imm, nsw);
        _changed = true;
        return Visit(i);
    }

    private static double Fl(Inst i) => i.Ty == Ty.F32 ? BitConverter.Int32BitsToSingle((int)i.Imm) : BitConverter.Int64BitsToDouble(i.Imm);

    private static bool Commutes(Op o) => o is Op.Add or Op.Mul or Op.And or Op.Or or Op.Xor or Op.Eq or Op.Ne or Op.MulHS or Op.MulHU;

    public static Op Mirror(Op o) => o switch
    {
        Op.Slt => Op.Sgt, Op.Sle => Op.Sge, Op.Sgt => Op.Slt, Op.Sge => Op.Sle, Op.Ult => Op.Ugt, Op.Ule => Op.Uge, Op.Ugt => Op.Ult, Op.Uge => Op.Ule, _ => o,
    };

    public static Op Invert(Op o) => o switch
    {
        Op.Eq => Op.Ne, Op.Ne => Op.Eq, Op.Slt => Op.Sge, Op.Sge => Op.Slt, Op.Sle => Op.Sgt, Op.Sgt => Op.Sle,
        Op.Ult => Op.Uge, Op.Uge => Op.Ult, Op.Ule => Op.Ugt, Op.Ugt => Op.Ule, Op.FEq => Op.FNe, Op.FNe => Op.FEq, _ => o,
    };

    /// <summary>An upper bound of an I32 value read as unsigned, from how it was made.</summary>
    public static uint Max(Inst i, int depth = 0) => i.Op switch
    {
        Op.Const when i.Ty == Ty.I32 => (uint)i.Imm,
        Op.ZExt8 => 0xFF,
        Op.ZExt16 => 0xFFFF,
        Op.Load when !i.Signed => i.Mem switch { Mem.I8 => 0xFF, Mem.I16 => 0xFFFF, _ => uint.MaxValue },
        >= Op.Eq and <= Op.Uge or >= Op.FEq and <= Op.FLe => 1,
        Op.And when i.Ty == Ty.I32 && depth < 4 => Math.Min(Max(i.A!, depth + 1), Max(i.B!, depth + 1)),
        Op.Or or Op.Xor when i.Ty == Ty.I32 && depth < 4 => Fill(Max(i.A!, depth + 1) | Max(i.B!, depth + 1)),
        Op.Shr when i.Ty == Ty.I32 && i.B!.IsConst => uint.MaxValue >> (int)(i.B.Imm & 31),
        Op.Select when i.Ty == Ty.I32 && depth < 4 => Math.Max(Max(i.B!, depth + 1), Max(i.C!, depth + 1)),
        Op.Arg when i.Extended && !i.Signed => i.Mem == Mem.I8 ? 0xFFu : 0xFFFF,
        Op.Phi when i.Ty == Ty.I32 && depth < 3 => Joined(i, depth + 1),
        _ => uint.MaxValue,
    };

    /// <summary>The bound of all that phis which lead to each other are given from outside.</summary>
    private static uint Joined(Inst phi, int depth)
    {
        const int Limit = 12;
        List<Inst> all = _phis ??= [];
        int from = all.Count;
        if (from > 4 * Limit) return uint.MaxValue;
        all.Add(phi);
        uint max = 0;
        bool bits = false;
        for (int k = from; k < all.Count && max <= 0xFFFF; k++)
        {
            // What a loop gathers bit by bit is no wider than its parts.
            Inst at = all[k];
            int count = at.Op == Op.Phi ? at.Args!.Length : 2;
            bits |= at.Op != Op.Phi;
            for (int n = 0; n < count; n++)
            {
                Inst a = (at.Op == Op.Phi ? at.Args![n] : n == 0 ? at.A! : at.B!).Resolve();
                if (a.Op is not (Op.Phi or Op.Or or Op.Xor)) max = Math.Max(max, Max(a, depth));
                else if (all.IndexOf(a, from) < 0)
                {
                    if (all.Count - from == Limit) max = uint.MaxValue; else all.Add(a);
                }
                if (max > 0xFFFF) break;        // (Not worth the search; the rest was not looked at.)
            }
        }
        all.RemoveRange(from, all.Count - from);
        return max > 0xFFFF ? uint.MaxValue : bits ? Fill(max) : max;
    }

    [ThreadStatic] private static List<Inst>? _phis;

    /// <summary>Bits that are zero for sure.</summary>
    private static ulong Zeros(Inst i, int depth = 0) => i.Op switch
    {
        Op.Const => ~(ulong)i.Imm,
        Op.And when depth < 4 => Zeros(i.A!, depth + 1) | Zeros(i.B!, depth + 1),
        Op.Or or Op.Xor when depth < 4 => Zeros(i.A!, depth + 1) & Zeros(i.B!, depth + 1),
        Op.Shl when i.B!.IsConst => (1ul << (int)(i.B.Imm & (i.Ty == Ty.I64 ? 63 : 31))) - 1,
        _ => i.Ty == Ty.I32 ? ~(ulong)Fill(Max(i)) : 0,       // (a bound, not a mask: 6 can be 1)
    };

    /// <summary>A value that agrees with this one in some bits, and takes less to compute.</summary>
    private Inst Demand(Inst v, ulong bits, int depth = 0)
    {
        if (depth > 6) return v;
        switch (v.Op)
        {
            case Op.Xor or Op.Or:
                if ((bits & ~Zeros(v.B!)) == 0) return Demand(v.A!, bits, depth + 1);
                if ((bits & ~Zeros(v.A!)) == 0) return Demand(v.B!, bits, depth + 1);
                return v;
            case Op.And when v.B!.IsConst && (bits & ~(ulong)v.B.Imm) == 0: return Demand(v.A!, bits, depth + 1);
            case Op.Shr when v.B!.IsConst && v.B.Imm is > 0 and var n && n < (v.Ty == Ty.I64 ? 64 : 32):
            {
                ulong want = bits << (int)n;
                if (v.Ty == Ty.I32) want &= uint.MaxValue;
                Inst x = Demand(v.A!, want, depth + 1);
                return x == v.A ? v : New(Op.Shr, v.Ty, x, v.B);
            }
            default: return v;
        }
    }

    private static uint Fill(uint v) => v == 0 ? 0 : uint.MaxValue >> BitOperations.LeadingZeroCount(v);

    /// <summary>Whether an I32 value is already the sign extension of its low <paramref name="bits"/> bits.</summary>
    private static bool FitsSigned(Inst i, int bits) =>
        i.Op switch
        {
            Op.Const => i.Imm >= -(1L << (bits - 1)) && i.Imm < 1L << (bits - 1),
            Op.SExt8 => bits >= 8,
            Op.SExt16 => bits >= 16,
            Op.Load when i.Signed => i.Mem == Mem.I8 ? bits >= 8 : i.Mem == Mem.I16 && bits >= 16,
            Op.Arg when i.Extended && i.Signed => bits >= (i.Mem == Mem.I8 ? 8 : 16),
            _ => Max(i) < 1u << (bits - 1),
        };

    public static long? FoldInt(Op op, Ty t, long a, long b)
    {
        bool w = t == Ty.I64;
        long r;
        switch (op)
        {
            case Op.Add: r = a + b; break;
            case Op.Sub: r = a - b; break;
            case Op.Mul: r = a * b; break;
            case Op.And: r = a & b; break;
            case Op.Or: r = a | b; break;
            case Op.Xor: r = a ^ b; break;
            case Op.Shl: r = w ? a << (int)b : (int)a << (int)b; break;
            case Op.Sar: r = w ? a >> (int)b : (int)a >> (int)b; break;
            case Op.Shr: r = w ? (long)((ulong)a >> (int)b) : (int)((uint)a >> (int)b); break;
            case Op.Rotl: r = w ? (long)BitOperations.RotateLeft((ulong)a, (int)b) : (int)BitOperations.RotateLeft((uint)a, (int)b); break;
            case Op.SDiv or Op.SRem:
                if (b == 0 || (b == -1 && a == (w ? long.MinValue : int.MinValue))) return null;
                r = op == Op.SDiv ? a / b : a % b;
                break;
            case Op.UDiv or Op.URem:
                if (b == 0) return null;
                r = w ? (long)(op == Op.UDiv ? (ulong)a / (ulong)b : (ulong)a % (ulong)b) : (int)(op == Op.UDiv ? (uint)a / (uint)b : (uint)a % (uint)b);
                break;
            case Op.MulHS: r = (long)Math.BigMul(a, b, out _); break;
            case Op.MulHU: r = (long)Math.BigMul((ulong)a, (ulong)b, out _); break;
            case Op.Eq: return a == b ? 1 : 0;
            case Op.Ne: return a != b ? 1 : 0;
            case Op.Slt: return a < b ? 1 : 0;
            case Op.Sle: return a <= b ? 1 : 0;
            case Op.Sgt: return a > b ? 1 : 0;
            case Op.Sge: return a >= b ? 1 : 0;
            // Sign extension keeps the unsigned order of 32-bit values.
            case Op.Ult: return (ulong)a < (ulong)b ? 1 : 0;
            case Op.Ule: return (ulong)a <= (ulong)b ? 1 : 0;
            case Op.Ugt: return (ulong)a > (ulong)b ? 1 : 0;
            case Op.Uge: return (ulong)a >= (ulong)b ? 1 : 0;
            default: return null;
        }
        return w ? r : (int)r;
    }

    private Inst Visit(Inst i)
    {
        Inst? a = i.A, b = i.B;
        Ty t = i.Ty;
        if (i.Op is >= Op.Add and <= Op.MulHU or >= Op.Eq and <= Op.Uge)
        {
            if (a!.IsConst && b!.IsConst && FoldInt(i.Op, a.Ty, a.Imm, b.Imm) is { } v) return C(t, v);
            if (a.IsConst && !b!.IsConst)
            {
                if (Commutes(i.Op)) { (i.A, i.B) = (b, a); (a, b) = (b, a); }
                else if (i.IsCmp) { i.Op = Mirror(i.Op); (i.A, i.B) = (b, a); (a, b) = (b, a); }
            }
        }
        switch (i.Op)
        {
            case Op.Add: return Add(i, a!, b!);
            case Op.Sub:
                if (b!.IsConst) return Become(i, Op.Add, a, C(t, unchecked(-b.Imm)), 0, i.Nsw && b.Imm != (t == Ty.I64 ? long.MinValue : int.MinValue));
                if (a == b) return C(t, 0);
                if (a is { IsConst: true, Imm: 0 }) return Become(i, Op.Neg, b);
                if (a!.Op == Op.Add && a.A == b) return a.B!;
                if (a.Op == Op.Add && a.B == b) return a.A!;
                if (a is { Op: Op.Add, B.IsConst: true } && b is { Op: Op.Add, B.IsConst: true } && a.A == b.A) return C(t, a.B!.Imm - b.B!.Imm);
                if (b.Op == Op.Neg) return Become(i, Op.Add, a, b.A);
                return i;
            case Op.Mul:
                if (b!.IsConst)
                {
                    if (b.Imm == 0) return b;
                    if (b.Imm == 1) return a!;
                    if (b.Imm == -1) return Become(i, Op.Neg, a);
                    ulong m = t == Ty.I32 ? (uint)b.Imm : (ulong)b.Imm;
                    if (BitOperations.IsPow2(m)) return Become(i, Op.Shl, a, C(Ty.I32, BitOperations.Log2(m)), 0, i.Nsw && b.Imm > 0);
                    if (a is { Op: Op.Mul, B.IsConst: true }) return Become(i, Op.Mul, a.A, C(t, a.B!.Imm * b.Imm), 0, i.Nsw && a.Nsw && In(t, (Int128)a.B.Imm * b.Imm));
                    if (a is { Op: Op.Shl, B.IsConst: true } && a.B!.Imm is >= 0 and < 32) return Become(i, Op.Mul, a.A, C(t, b.Imm << (int)a.B.Imm), 0, i.Nsw && a.Nsw && In(t, (Int128)b.Imm << (int)a.B.Imm));
                }
                return i;
            case Op.And:
                if (a == b) return a!;
                if (b!.IsConst)
                {
                    if (b.Imm == 0) return b;
                    if (b.Imm == -1) return a!;
                    if (a is { Op: Op.And, B.IsConst: true }) return Become(i, Op.And, a.A, C(t, a.B!.Imm & b.Imm));
                    if (Demand(a!, t == Ty.I32 ? (uint)b.Imm : (ulong)b.Imm) is var less && less != a) return Become(i, Op.And, less, b);
                    if (t == Ty.I32 && b.Imm >= 0 && Fill(Max(a!)) is var m && (m & ~(uint)b.Imm) == 0) return a!;
                    if (t == Ty.I32 && b.Imm == 0xFF) return Become(i, Op.ZExt8, a);
                    if (t == Ty.I32 && b.Imm == 0xFFFF) return Become(i, Op.ZExt16, a);
                    if (t == Ty.I64 && b.Imm == 0xFFFFFFFF) return Become(i, Op.ZExt, New(Op.Trunc, Ty.I32, a));
                    if (t == Ty.I32 && a!.Op is Op.SExt8 or Op.ZExt8 && (b.Imm & ~0xFFL) == 0) return Become(i, Op.And, a.A, b);
                    if (t == Ty.I32 && a!.Op is Op.SExt16 or Op.ZExt16 && (b.Imm & ~0xFFFFL) == 0) return Become(i, Op.And, a.A, b);
                }
                return i;
            case Op.Or:
                if (a == b) return a!;
                if (b!.IsConst)
                {
                    if (b.Imm == 0) return a!;
                    if (b.Imm == -1) return b;
                    if (a is { Op: Op.Or, B.IsConst: true }) return Become(i, Op.Or, a.A, C(t, a.B!.Imm | b.Imm));
                }
                return Rotate(i, a!, b);
            case Op.Xor:
                if (a == b) return C(t, 0);
                if (b!.IsConst)
                {
                    if (b.Imm == 0) return a!;
                    if (b.Imm == -1) return Become(i, Op.Not, a);
                    if (a is { Op: Op.Xor, B.IsConst: true }) return Become(i, Op.Xor, a.A, C(t, a.B!.Imm ^ b.Imm));
                    if (b.Imm == 1 && t == Ty.I32 && a!.IsCmp) return Become(i, Invert(a.Op), a.A, a.B);
                }
                return i;
            case Op.Not:
                if (a!.IsConst) return C(t, ~a.Imm);
                if (a.Op == Op.Not) return a.A!;
                return i;
            case Op.Neg:
                if (a!.IsConst) return C(t, unchecked(-a.Imm));
                if (a.Op == Op.Neg) return a.A!;
                if (a.Op == Op.Sub) return Become(i, Op.Sub, a.B, a.A);
                return i;
            case Op.Shl or Op.Sar or Op.Shr or Op.Rotl:
            {
                if (b!.IsConst)
                {
                    int bits = t == Ty.I64 ? 64 : 32, n = (int)b.Imm & (bits - 1);
                    if (n == 0) return a!;
                    if (b.Imm != n) { i.B = b = C(Ty.I32, n); _changed = true; }
                    if (a!.Op == i.Op && a.B!.IsConst && i.Op != Op.Rotl)
                    {
                        int s = (int)(a.B.Imm & (bits - 1)) + n;
                        if (s >= bits) { if (i.Op != Op.Sar) return C(t, 0); s = bits - 1; }
                        return Become(i, i.Op, a.A, C(Ty.I32, s));
                    }
                    // (x << n) >> n is an extension.
                    if (t == Ty.I32 && a is { Op: Op.Shl, B.IsConst: true } && a.B!.Imm == n && n is 24 or 16)
                    {
                        if (i.Op == Op.Sar) return Become(i, n == 24 ? Op.SExt8 : Op.SExt16, a.A);
                        if (i.Op == Op.Shr) return Become(i, n == 24 ? Op.ZExt8 : Op.ZExt16, a.A);
                    }
                    if (i.Op == Op.Shr && a is { Op: Op.Shl, B.IsConst: true } && a.B!.Imm == n)
                        return Become(i, Op.And, a.A, C(t, t == Ty.I64 ? (long)(ulong.MaxValue >> n) : (int)(uint.MaxValue >> n)));
                }
                // The machine masks the count itself.
                else if (b is { Op: Op.And, B.IsConst: true } && (b.B!.Imm & (t == Ty.I64 ? 63 : 31)) == (t == Ty.I64 ? 63 : 31)) { i.B = b.A; _changed = true; }
                return i;
            }
            case Op.UDiv or Op.URem or Op.SDiv or Op.SRem: return Divide(i, a!, b!);
            case Op.SExt:
                if (a!.IsConst) return C(t, a.Imm);
                if (a.Op is Op.ZExt8 or Op.ZExt16 || (a.Op != Op.Const && Max(a) <= int.MaxValue)) return Become(i, Op.ZExt, a);
                return i;
            case Op.ZExt:
                return a!.IsConst ? C(t, (uint)a.Imm) : i;
            case Op.Trunc:
                if (a!.IsConst) return C(t, (int)a.Imm);
                if (a.Op is Op.SExt or Op.ZExt) return a.A!;
                if (a.Op is Op.Add or Op.Sub or Op.Mul or Op.And or Op.Or or Op.Xor && a.B is { } ab && a.A is { } aa
                    && (aa.Op is Op.SExt or Op.ZExt || aa.IsConst) && (ab.Op is Op.SExt or Op.ZExt || ab.IsConst))
                    return Become(i, a.Op, New(Op.Trunc, Ty.I32, aa), New(Op.Trunc, Ty.I32, ab));
                return i;
            case Op.SExt8:
                if (a!.IsConst) return C(t, (sbyte)a.Imm);
                if (FitsSigned(a, 8)) return a;
                if (a.Op is Op.ZExt8 or Op.ZExt16 or Op.SExt16) return Become(i, Op.SExt8, a.A);
                return i;
            case Op.ZExt8:
                if (a!.IsConst) return C(t, (byte)a.Imm);
                if (Max(a) <= 0xFF) return a;
                if (a.Op is Op.SExt8 or Op.ZExt16 or Op.SExt16) return Become(i, Op.ZExt8, a.A);
                return i;
            case Op.SExt16:
                if (a!.IsConst) return C(t, (short)a.Imm);
                if (FitsSigned(a, 16)) return a;
                if (a.Op is Op.ZExt16) return Become(i, Op.SExt16, a.A);
                return i;
            case Op.ZExt16:
                if (a!.IsConst) return C(t, (ushort)a.Imm);
                if (Max(a) <= 0xFFFF) return a;
                if (a.Op is Op.SExt16) return Become(i, Op.ZExt16, a.A);
                return i;
            case Op.Bswap:
                if (a!.IsConst) return C(t, t == Ty.I64 ? BinaryPrimitives.ReverseEndianness(a.Imm) : BinaryPrimitives.ReverseEndianness((int)a.Imm));
                return a.Op == Op.Bswap ? a.A! : i;
            case Op.Popcnt:
                return a!.IsConst ? C(t, BitOperations.PopCount(t == Ty.I64 ? (ulong)a.Imm : (uint)a.Imm)) : i;
            case Op.Clz: return a is { IsConst: true, Imm: not 0 } ? C(t, t == Ty.I64 ? BitOperations.LeadingZeroCount((ulong)a.Imm) : BitOperations.LeadingZeroCount((uint)a.Imm)) : i;
            case Op.Ctz: return a is { IsConst: true, Imm: not 0 } ? C(t, BitOperations.TrailingZeroCount(a.Imm)) : i;
            case >= Op.Eq and <= Op.Uge: return Compare(i, a!, b!);
            case Op.FEq or Op.FNe or Op.FLt or Op.FLe:
                if (a!.Op == Op.FConst && b!.Op == Op.FConst)
                {
                    double x = Fl(a), y = Fl(b);
                    return C(Ty.I32, i.Op switch { Op.FEq => x == y, Op.FNe => x != y, Op.FLt => x < y, _ => x <= y } ? 1 : 0);
                }
                // Never less than zero, whatever it is.
                if (i.Op == Op.FLt && a.Op == Op.FAbs && b!.Op == Op.FConst && Fl(b) == 0) return C(Ty.I32, 0);
                if (Floats(a, b!)) { (i.A, i.B) = (Single(a), Single(b!)); _changed = true; }
                return i;
            case Op.FAdd or Op.FSub or Op.FMul or Op.FDiv:
                if (b!.Op == Op.FConst)
                {
                    double y = Fl(b);
                    if (a!.Op == Op.FConst)
                    {
                        double x = Fl(a);
                        double r = i.Op switch { Op.FAdd => x + y, Op.FSub => x - y, Op.FMul => x * y, _ => x / y };
                        if (!double.IsNaN(r) && !(_f.Rounding && ((t == Ty.F32 && (float)r != r) || Rounded(i.Op, x, y, r)))) return FC(t, r);
                        return i;
                    }
                    if (y == 1 && i.Op is Op.FMul or Op.FDiv) return a;
                    if (y == 0 && (i.Op == Op.FSub ? !double.IsNegative(y) : i.Op == Op.FAdd && double.IsNegative(y))) return a;
                    // Division by a power of two is a multiplication, when the reciprocal is exact and normal.
                    if (i.Op == Op.FDiv && double.IsNormal(y) && (BitConverter.DoubleToInt64Bits(y) & 0xFFFFFFFFFFFFF) == 0 && Math.Abs(Math.ILogB(y)) < (t == Ty.F32 ? 100 : 1000))
                        return Become(i, Op.FMul, a, FC(t, 1 / y));
                }
                else if (a!.Op == Op.FConst && i.Op is Op.FAdd or Op.FMul) { (i.A, i.B) = (b, a); return Visit(i); }
                return i;
            case Op.FNeg:
                if (a!.Op == Op.FConst) return FC(t, -Fl(a));
                return a.Op == Op.FNeg ? a.A! : Outwards(i);
            case Op.FAbs:
                if (a!.Op == Op.FConst) return FC(t, Math.Abs(Fl(a)));
                if (a.Op == Op.FAbs) return a;
                if (a.Op == Op.FNeg) { i.A = a.A; _changed = true; }
                return Outwards(i);
            case Op.FSqrt when a!.Op == Op.FConst && Fl(a) is >= 0 and < double.PositiveInfinity and var q && !_f.Rounding: return FC(t, t == Ty.F32 ? MathF.Sqrt((float)q) : Math.Sqrt(q));
            case Op.FRound when a!.Op == Op.FConst && Fl(a) is var q && double.IsFinite(q) && !((i.Imm & 4) != 0 && _f.Rounding):
                return FC(t, (i.Imm & 4) != 0 ? Math.Round(q) : (i.Imm & 3) switch { 0 => Math.Round(q), 1 => Math.Floor(q), 2 => Math.Ceiling(q), _ => Math.Truncate(q) });
            case Op.FRound or Op.FMin or Op.FMax or Op.FCopysign: return Outwards(i);
            case Op.FExt: return a!.Op == Op.FConst && !double.IsNaN(Fl(a)) ? FC(t, Fl(a)) : i;
            case Op.FTrunc:
                if (a!.Op == Op.FConst && !double.IsNaN(Fl(a)) && !(_f.Rounding && (float)Fl(a) != Fl(a))) return FC(t, Fl(a));
                return a.Op == Op.FExt ? a.A! : Shorter(i, a);
            case Op.SIToF: return a!.IsConst && !(_f.Rounding && Int128.Abs(a.Imm) > (t == Ty.F32 ? 1 << 24 : 1L << 53)) ? (t == Ty.F32 ? FC(t, (float)a.Imm) : FC(t, a.Imm)) : i;
            case Op.UIToF: return a!.IsConst && !(_f.Rounding && (ulong)a.Imm > (t == Ty.F32 ? 1UL << 24 : 1UL << 53)) ? (t == Ty.F32 ? FC(t, (float)(ulong)a.Imm) : FC(t, (ulong)a.Imm)) : i;
            case Op.FToSI:
                if (a!.Op == Op.FConst && Fl(a) is var d && (t == Ty.I64 ? d >= -9.2e18 && d <= 9.2e18 : d > -2147483649.0 && d < 2147483648.0)) return C(t, (long)d);
                if (a.Op == Op.FExt && !i.Volatile) { i.A = a.A; _changed = true; }
                return i;
            case Op.FBits:
                if (a!.Op == Op.FConst) return C(t, a.Imm);
                return a.Op == Op.BitsF && a.A!.Ty == t ? a.A : i;
            case Op.BitsF:
                if (a!.IsConst) { var k = new Inst(Op.FConst, t) { Imm = a.Imm, Block = _b }; _out.Add(k); return k; }
                return a.Op == Op.FBits && a.A!.Ty == t ? a.A : Signs(i, a);
            case Op.Select:
            {
                if (a!.IsConst) return a.Imm != 0 ? i.B! : i.C!;
                if (i.B == i.C) return i.B!;
                if (a is { Op: Op.Ne, B: { IsConst: true, Imm: 0 } } && a.A!.Ty == Ty.I32) { i.A = a.A; _changed = true; return i; }
                if (a is { Op: Op.Eq, B: { IsConst: true, Imm: 0 } } && a.A!.Ty == Ty.I32) { (i.A, i.B, i.C) = (a.A, i.C, i.B); _changed = true; return i; }
                if (t == Ty.I32 && i.B is { IsConst: true, Imm: 1 } && i.C is { IsConst: true, Imm: 0 } && (a.IsCmp || a.IsFCmp)) return a;
                return i;
            }
            case Op.Load: return Load(i, a!);
            case Op.Store:
                if (a is { Op: Op.Add, B.IsConst: true } && Fits(i.Imm + a.B!.Imm)) { i.A = a.A; i.Imm += a.B.Imm; _changed = true; }
                Offset(i);
                // The low bits are all that is stored.
                if (i.Mem is Mem.I8 && b!.Op is Op.SExt8 or Op.ZExt8 or Op.SExt16 or Op.ZExt16) { i.B = b.A; _changed = true; }
                if (i.Mem is Mem.I16 && b!.Op is Op.SExt16 or Op.ZExt16) { i.B = b.A; _changed = true; }
                return i;
            case Op.CondBr: return Conditional(i, a!);
            case Op.Switch: return Switch(i, a!);
            case Op.Call when i.Fn is { Runtime: true, Name: "pow" or "powf" } && i.Args is [_, { Op: Op.FConst }] && Power(i) is { } power: return power;
            case Op.Call when i.Fn == null && a!.Op == Op.FuncAddr:
                i.Fn = a.Fn;
                i.A = null;
                _changed = true;
                return i;
            case Op.MemCopy when a == b: i.Op = Op.MemZero; i.B = null; i.Imm = 0; return i;
        }
        return i;
    }

    private static bool In(Ty t, Int128 v) => t == Ty.I32 ? v >= int.MinValue && v <= int.MaxValue : v >= long.MinValue && v <= long.MaxValue;

    private static bool Fits(long v) => v is >= int.MinValue / 2 and <= int.MaxValue / 2;

    private Inst Add(Inst i, Inst a, Inst b)
    {
        Ty t = i.Ty;
        if (b.IsConst)
        {
            if (b.Imm == 0) return a;
            if (a is { Op: Op.Add, B.IsConst: true }) return Become(i, Op.Add, a.A, C(t, a.B!.Imm + b.Imm), 0, i.Nsw && a.Nsw && In(t, (Int128)a.B.Imm + b.Imm));
            if (a.Op == Op.GlobalAddr && Fits(a.Imm + b.Imm) && a.Imm + b.Imm >= 0 && a.Imm + b.Imm <= a.Sym!.Ty.Size)
            {
                (i.Op, i.A, i.B, i.Imm, i.Sym) = (Op.GlobalAddr, null, null, a.Imm + b.Imm, a.Sym);
                _changed = true;
                return i;
            }
            return i;
        }
        // Constants move outward, where addresses take them.
        // Not in signed int arithmetic, which would lose that it does not overflow.
        if (a is { Op: Op.Add, B.IsConst: true } && !(t == Ty.I32 && i.Nsw && a.Nsw)) return Become(i, Op.Add, New(Op.Add, t, a.A, b), a.B);
        if (b is { Op: Op.Add, B.IsConst: true } && !(t == Ty.I32 && i.Nsw && b.Nsw)) return Become(i, Op.Add, New(Op.Add, t, a, b.A), b.B);
        if (b.Op == Op.Neg) return Become(i, Op.Sub, a, b.A);
        if (a.Op == Op.Neg) return Become(i, Op.Sub, b, a.A);
        if (a.Op == Op.Sub && a.B == b) return a.A!;
        if (b.Op == Op.Sub && b.B == a) return b.A!;
        return Rotate(i, a, b);
    }

    /// <summary>x &lt;&lt; n | x >> (w - n), also with + or ^ between.</summary>
    private Inst Rotate(Inst i, Inst a, Inst b)
    {
        int w = i.Ty == Ty.I64 ? 64 : 32;
        if (a.Op == Op.Shr && b.Op == Op.Shl) (a, b) = (b, a);
        if (a.Op == Op.Shl && b.Op == Op.Shr && a.A == b.A && a.B!.IsConst && b.B!.IsConst && a.B.Imm + b.B.Imm == w && a.B.Imm > 0)
            return Become(i, Op.Rotl, a.A, a.B);
        return i;
    }

    private Inst Compare(Inst i, Inst a, Inst b)
    {
        if (a == b) return C(Ty.I32, i.Op is Op.Eq or Op.Sle or Op.Sge or Op.Ule or Op.Uge ? 1 : 0);
        if (!b.IsConst)
        {
            // Both sides extended the same way: compared narrow.
            if (a.Op == b.Op && a.Op is Op.SExt || (a.Op == Op.ZExt && b.Op == Op.ZExt && i.Op is Op.Eq or Op.Ne or >= Op.Ult and <= Op.Uge))
            {
                (i.A, i.B) = (a.A, b.A);
                _changed = true;
            }
            return i;
        }
        long c = b.Imm;
        bool eq = i.Op is Op.Eq or Op.Ne;
        // No object is at address zero.
        if (eq && c == 0 && a is { Op: Op.GlobalAddr, Sym: { Defined: true, Weak: false } v } && a.Imm >= 0 && a.Imm <= v.Ty.Size) return C(Ty.I32, i.Op == Op.Ne ? 1 : 0);
        if (eq && c == 0 && (a.IsCmp || a.Op is Op.FEq or Op.FNe))
            return i.Op == Op.Ne ? a : Become(i, Invert(a.Op), a.A, a.B);
        if (i.Op == Op.Ne && c == 0 && a.IsFCmp) return a;
        if (i.Op == Op.Ne && c == 0 && a is { Ty: Ty.I32, Op: Op.Or or Op.Xor or Op.And or Op.Select or Op.Phi } && Max(a) <= 1) return a;
        if (eq && c is 1 && Max32(a) <= 1) return Become(i, i.Op == Op.Eq ? Op.Ne : Op.Eq, a, C(a.Ty, 0));
        if (a.Op is Op.SExt)
        {
            if (c is >= int.MinValue and <= int.MaxValue && i.Op is Op.Eq or Op.Ne or >= Op.Slt and <= Op.Sge) return Become(i, i.Op, a.A, C(Ty.I32, c));
        }
        if (a.Op == Op.ZExt)
        {
            if (c is >= 0 and <= uint.MaxValue)
            {
                Op o = i.Op switch { Op.Slt => Op.Ult, Op.Sle => Op.Ule, Op.Sgt => Op.Ugt, Op.Sge => Op.Uge, var x => x };
                return Become(i, o, a.A, C(Ty.I32, c));
            }
        }
        if (eq && a is { Op: Op.Add, B.IsConst: true }) return Become(i, i.Op, a.A, C(a.Ty, c - a.B!.Imm));
        if (eq && c == 0 && a.Op is Op.Sub or Op.Xor) return Become(i, i.Op, a.A, a.B);
        if (eq && a is { Op: Op.Xor, B.IsConst: true }) return Become(i, i.Op, a.A, C(a.Ty, c ^ a.B!.Imm));
        if (eq && c == 0 && a.Op is Op.Neg) return Become(i, i.Op, a.A, b);
        if (a is { Op: Op.Add, Nsw: true, B.IsConst: true } && a.A!.Op != Op.Phi && i.Op is >= Op.Slt and <= Op.Sge && In(a.Ty, (Int128)c - a.B!.Imm))
            return Become(i, i.Op, a.A, C(a.Ty, c - a.B.Imm));
        long min = a.Ty == Ty.I64 ? long.MinValue : int.MinValue, max = a.Ty == Ty.I64 ? long.MaxValue : int.MaxValue;
        switch (i.Op)
        {
            // One form per comparison with a constant: < and > only.
            case Op.Sle: return c == max ? C(Ty.I32, 1) : Become(i, Op.Slt, a, C(a.Ty, c + 1));
            case Op.Sge: return c == min ? C(Ty.I32, 1) : Become(i, Op.Sgt, a, C(a.Ty, c - 1));
            case Op.Ule: return c == -1 ? C(Ty.I32, 1) : Become(i, Op.Ult, a, C(a.Ty, c + 1));
            case Op.Uge: return c == 0 ? C(Ty.I32, 1) : Become(i, Op.Ugt, a, C(a.Ty, c - 1));
            case Op.Slt: if (c == min) return C(Ty.I32, 0); break;
            case Op.Sgt: if (c == max) return C(Ty.I32, 0); break;
            case Op.Ult:
                if (c == 0) return C(Ty.I32, 0);
                if (c == 1) return Become(i, Op.Eq, a, C(a.Ty, 0));
                break;
            case Op.Ugt:
                if (c == -1) return C(Ty.I32, 0);
                if (c == 0) return Become(i, Op.Ne, a, b);
                break;
        }
        if (a.Ty == Ty.I32)
        {
            uint m = Max(a);
            if (m <= int.MaxValue)
            {
                if (i.Op is Op.Slt or Op.Ult && (i.Op == Op.Ult ? (uint)c > m : c > m)) return C(Ty.I32, 1);
                if (i.Op is Op.Slt && c <= 0) return C(Ty.I32, 0);
                if (i.Op is Op.Sgt && c < 0) return C(Ty.I32, 1);
                if (i.Op is Op.Sgt or Op.Ugt && (i.Op == Op.Ugt ? (uint)c >= m : c >= m)) return C(Ty.I32, 0);
                if (eq && (uint)c > m) return C(Ty.I32, i.Op == Op.Ne ? 1 : 0);
            }
        }
        return i;
    }

    private static uint Max32(Inst i) => i.Ty == Ty.I32 ? Max(i) : i.Op == Op.ZExt ? Max(i.A!) : uint.MaxValue;

    // ---- division ----

    private Inst Divide(Inst i, Inst a, Inst b)
    {
        Ty t = i.Ty;
        if (!b.IsConst || b.Imm == 0) return i;
        bool rem = i.Op is Op.URem or Op.SRem, uns = i.Op is Op.UDiv or Op.URem, w = t == Ty.I64;
        int bits = w ? 64 : 32;
        if (uns)
        {
            ulong d = w ? (ulong)b.Imm : (uint)b.Imm;
            if (d == 1) return rem ? C(t, 0) : a;
            if (BitOperations.IsPow2(d)) return rem ? Become(i, Op.And, a, C(t, (long)(d - 1))) : Become(i, Op.Shr, a, C(Ty.I32, BitOperations.Log2(d)));
            if (!Late || (w && !Ftlc.Target.Current.MulHigh)) return i;
            if (rem) return Become(i, Op.Sub, a, New(Op.Mul, t, New(Op.UDiv, t, a, b), b));
            return UnsignedMagic(i, a, d, w);
        }
        long s = b.Imm;
        if (s == 1) return rem ? C(t, 0) : a;
        if (s == -1) return rem ? C(t, 0) : Become(i, Op.Neg, a);
        if (!Late) return i;
        if (s != (w ? long.MinValue : int.MinValue) && Facts.Make(a).Lo >= 0)
        {
            Inst size = C(t, Math.Abs(s));
            return rem ? Become(i, Op.URem, a, size) : s > 0 ? Become(i, Op.UDiv, a, size) : Become(i, Op.Neg, New(Op.UDiv, t, a, size));
        }
        bool multiply = !w || Ftlc.Target.Current.MulHigh;
        if (rem)
        {
            ulong m = (ulong)Int128.Abs(s);
            if (BitOperations.IsPow2(m))
            {
                // x - (x + bias & -m)
                int k = BitOperations.Log2(m);
                Inst bias = New(Op.Shr, t, k == 1 ? a : New(Op.Sar, t, a, C(Ty.I32, bits - 1)), C(Ty.I32, bits - k));
                return Become(i, Op.Sub, a, New(Op.And, t, New(Op.Add, t, a, bias), C(t, -(long)m)));
            }
            if (!multiply) return i;
            return Become(i, Op.Sub, a, New(Op.Mul, t, New(Op.SDiv, t, a, b), b));
        }
        ulong mag = (ulong)Int128.Abs(s);
        if (BitOperations.IsPow2(mag))
        {
            int k = BitOperations.Log2(mag);
            Inst bias = New(Op.Shr, t, k == 1 ? a : New(Op.Sar, t, a, C(Ty.I32, bits - 1)), C(Ty.I32, bits - k));
            Inst q = New(Op.Sar, t, New(Op.Add, t, a, bias), C(Ty.I32, k));
            return s < 0 ? Become(i, Op.Neg, q) : q;
        }
        return multiply ? SignedMagic(i, a, s, w) : i;
    }

    private Inst UnsignedMagic(Inst i, Inst a, ulong d, bool w)
    {
        int n = w ? 64 : 32;
        int l = 64 - BitOperations.LeadingZeroCount(d - 1);     // ceil(log2 d)
        // m = floor(2^(n+l) / d) + 1, an n+1 bit number whose top bit is left implicit.
        BigInteger m = ((BigInteger.One << (n + l)) / d) + 1;
        if (!w)
        {
            Inst x = New(Op.ZExt, Ty.I64, a);
            if (m.IsEven || m < BigInteger.One << 32)
            {
                while (m.IsEven && l > 0) { m >>= 1; l--; }
                if (m < BigInteger.One << 32)
                    return Become(i, Op.Trunc, New(Op.Shr, Ty.I64, New(Op.Mul, Ty.I64, x, C(Ty.I64, (long)m)), C(Ty.I32, 32 + l)));
            }
            if (!Ftlc.Target.Current.MulHigh) return i;
            // 2^64 / d, rounded up, is too large by less than d: times 32 bits, by less than 2^64. The high half needs no shift.
            return Become(i, Op.Trunc, New(Op.MulHU, Ty.I64, x, C(Ty.I64, unchecked((long)(ulong.MaxValue / d + 1)))));
        }
        int even = 0;
        ulong e = d;
        while ((e & 1) == 0) { e >>= 1; even++; }
        while (m.IsEven && l > 0) { m >>= 1; l--; }
        if (m <= ulong.MaxValue)
        {
            Inst h = New(Op.MulHU, Ty.I64, a, C(Ty.I64, unchecked((long)(ulong)m)));
            return l == 0 ? h : Become(i, Op.Shr, h, C(Ty.I32, l));
        }
        if (even > 0)
        {
            // Divide the even part out first: then the rest has a multiplier that fits.
            Inst x = New(Op.Shr, Ty.I64, a, C(Ty.I32, even));
            int le = 64 - BitOperations.LeadingZeroCount(e - 1);
            BigInteger me = ((BigInteger.One << (64 + le)) / e) + 1;
            // With `even` spare bits the multiplier may be rounded up to one that is even.
            int drop = 0;
            while (me > ulong.MaxValue && drop < even) { me = (me + 1) >> 1; drop++; }
            if (me <= ulong.MaxValue)
            {
                Inst h = New(Op.MulHU, Ty.I64, x, C(Ty.I64, unchecked((long)(ulong)me)));
                return le - drop == 0 ? h : Become(i, Op.Shr, h, C(Ty.I32, le - drop));
            }
        }
        // q = (((a - h) >> 1) + h) >> (l - 1), with h the high half of a * (m - 2^64).
        Inst hi = New(Op.MulHU, Ty.I64, a, C(Ty.I64, unchecked((long)(ulong)(m - (BigInteger.One << 64)))));
        Inst half = New(Op.Shr, Ty.I64, New(Op.Sub, Ty.I64, a, hi), C(Ty.I32, 1));
        return Become(i, Op.Shr, New(Op.Add, Ty.I64, half, hi), C(Ty.I32, l - 1));
    }

    private Inst SignedMagic(Inst i, Inst a, long s, bool w)
    {
        // Hacker's Delight, 10-1, in big integers.
        int n = w ? 64 : 32;
        BigInteger ad = BigInteger.Abs(s), two = BigInteger.One << (n - 1);
        BigInteger t = two + (s < 0 ? 1 : 0), anc = t - 1 - t % ad;
        int p = n - 1;
        BigInteger delta, pow;
        do
        {
            p++;
            pow = BigInteger.One << p;
            delta = ad - pow % ad;
        } while (pow / anc < delta || (pow / anc == delta && pow % anc == 0));
        BigInteger mag = pow / ad + 1;
        if (s < 0) mag = -mag;
        long m = w ? unchecked((long)(ulong)(mag & ulong.MaxValue)) : unchecked((int)(uint)(mag & uint.MaxValue));
        Ty ty = i.Ty;
        Inst h;
        if (w) h = New(Op.MulHS, ty, a, C(ty, m));
        else h = New(Op.Trunc, Ty.I32, New(Op.Shr, Ty.I64, New(Op.Mul, Ty.I64, New(Op.SExt, Ty.I64, a), C(Ty.I64, m)), C(Ty.I32, 32)));
        if (s > 0 && m < 0) h = New(Op.Add, ty, h, a);
        if (s < 0 && m > 0) h = New(Op.Sub, ty, h, a);
        if (p > n) h = New(Op.Sar, ty, h, C(Ty.I32, p - n));
        return Become(i, Op.Add, h, New(Op.Shr, ty, h, C(Ty.I32, n - 1)));
    }

    // ---- memory, control ----

    /// <summary>x[n + 1]: the 1 belongs to the offset.</summary>
    private void Offset(Inst i)
    {
        if (!Late || i.A is not { Op: Op.Add } a) return;
        for (int side = 0; side < 2; side++)
        {
            var (p, q) = side == 0 ? (a.A!, a.B!) : (a.B!, a.A!);
            if (q is not { Op: Op.Shl, B: { IsConst: true, Imm: >= 1 and <= 3 and var k }, A: { Op: Op.Add, B: { IsConst: true, Imm: var c } } n } || !Fits(c) || !Fits(i.Imm + (c << (int)k))) continue;
            i.A = New(Op.Add, Ty.I64, p, New(Op.Shl, Ty.I64, n.A, q.B));
            i.Imm += c << (int)k;
            _changed = true;
            return;
        }
    }

    private Inst Load(Inst i, Inst a)
    {
        if (a is { Op: Op.Add, B.IsConst: true } && Fits(i.Imm + a.B!.Imm))
        {
            i.Imm += a.B.Imm;
            i.A = a.A;
            _changed = true;
        }
        Offset(i);
        if (i.A!.Op == Op.GlobalAddr && Summaries.Read(i) is { } v)
        {
            v.Block = _b;
            _out.Add(v);
            return v;
        }
        return i;
    }

    private Inst Conditional(Inst i, Inst a)
    {
        if (a.IsConst)
        {
            Block to = i.Targets![a.Imm != 0 ? 0 : 1];
            return ToBr(i, to);
        }
        if (i.Targets![0] == i.Targets[1]) return ToBr(i, i.Targets[0]);
        if (a is { Op: Op.Ne, B: { IsConst: true, Imm: 0 } } && a.A!.Ty == Ty.I32) { i.A = a.A; _changed = true; return Conditional(i, i.A!); }
        if (a is { Op: Op.Eq, B: { IsConst: true, Imm: 0 } } && a.A!.Ty == Ty.I32)
        {
            i.A = a.A;
            (i.Targets[0], i.Targets[1]) = (i.Targets[1], i.Targets[0]);
            _changed = true;
            return Conditional(i, i.A!);
        }
        return i;
    }

    /// <summary>Drops an edge; <see cref="Function.Rebuild"/> then drops the phi operands that came over it.</summary>
    private Inst ToBr(Inst i, Block to)
    {
        (i.Op, i.A, i.Targets) = (Op.Br, null, [to]);
        _changed = true;
        return i;
    }

    private Inst Switch(Inst i, Inst a)
    {
        if (!a.IsConst) return i;
        // Constants are kept sign-extended, unsigned case values are not.
        ulong U(long x) => a.Ty == Ty.I32 ? (uint)x : (ulong)x;
        for (int k = 0; k < i.Cases!.Length; k += 2)
            if (i.Signed ? a.Imm >= i.Cases[k] && a.Imm <= i.Cases[k + 1] : U(a.Imm) >= U(i.Cases[k]) && U(a.Imm) <= U(i.Cases[k + 1]))
                return SwitchTo(i, i.Targets![k / 2 + 1]);
        return SwitchTo(i, i.Targets![0]);
    }

    private Inst SwitchTo(Inst i, Block to)
    {
        (i.Op, i.A, i.Targets, i.Cases) = (Op.Br, null, [to], null);
        _changed = true;
        return i;
    }
}
