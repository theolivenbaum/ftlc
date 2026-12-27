namespace Ftlc.IR;

/// <summary>What the branches on the way to a block say about values: ranges against constants, and orders of two values.
/// Needs current dominators.</summary>
public static class Facts
{
    private const int Far = 24;

    /// <summary>A signed and an unsigned interval that a value is in; 32-bit values are taken as sign-extended in the first,
    /// zero-extended in the second.</summary>
    public struct Range
    {
        public long Lo, Hi;
        public ulong ULo, UHi;
        public long? Not;

        public static Range Of(Ty t) => t == Ty.I32
            ? new Range { Lo = int.MinValue, Hi = int.MaxValue, UHi = uint.MaxValue }
            : new Range { Lo = long.MinValue, Hi = long.MaxValue, UHi = ulong.MaxValue };

        public readonly bool Empty => Lo > Hi || ULo > UHi;
        public readonly long? Only => Lo == Hi ? Lo : null;

        public void Limit(Op op, long c, Ty t)
        {
            ulong u = t == Ty.I32 ? (uint)c : (ulong)c;
            switch (op)
            {
                case Op.Eq: Lo = Math.Max(Lo, c); Hi = Math.Min(Hi, c); ULo = Math.Max(ULo, u); UHi = Math.Min(UHi, u); break;
                case Op.Ne: Not ??= c; break;
                case Op.Slt: if (c == long.MinValue) Hi = long.MinValue; else Hi = Math.Min(Hi, c - 1); break;
                case Op.Sle: Hi = Math.Min(Hi, c); break;
                case Op.Sgt: if (c == long.MaxValue) Lo = long.MaxValue; else Lo = Math.Max(Lo, c + 1); break;
                case Op.Sge: Lo = Math.Max(Lo, c); break;
                case Op.Ult: if (u == 0) UHi = 0; else UHi = Math.Min(UHi, u - 1); break;
                case Op.Ule: UHi = Math.Min(UHi, u); break;
                case Op.Ugt: if (u == ulong.MaxValue) ULo = u; else ULo = Math.Max(ULo, u + 1); break;
                case Op.Uge: ULo = Math.Max(ULo, u); break;
            }
        }

        /// <summary>Lets each interval shorten the other.</summary>
        public void Agree(Ty t)
        {
            if (Not is { } n)
            {
                if (n == Lo && Lo < Hi) Lo++;
                if (n == Hi && Lo < Hi) Hi--;
                ulong u = t == Ty.I32 ? (uint)n : (ulong)n;
                if (u == ULo && ULo < UHi) ULo++;
                if (u == UHi && ULo < UHi) UHi--;
            }
            ulong half = t == Ty.I32 ? (ulong)int.MaxValue : long.MaxValue;
            if (UHi <= half) { Lo = Math.Max(Lo, (long)ULo); Hi = Math.Min(Hi, (long)UHi); }
            if (Lo >= 0 && Hi >= Lo) { ULo = Math.Max(ULo, (ulong)Lo); UHi = Math.Min(UHi, (ulong)Hi); }
        }

        public readonly bool? Decide(Op op, long c, Ty t)
        {
            if (Empty) return null;
            ulong u = t == Ty.I32 ? (uint)c : (ulong)c;
            return op switch
            {
                Op.Eq => c < Lo || c > Hi || u < ULo || u > UHi || Not == c ? false : Lo == Hi ? true : null,
                Op.Ne => c < Lo || c > Hi || u < ULo || u > UHi || Not == c ? true : Lo == Hi ? false : null,
                Op.Slt => Hi < c ? true : Lo >= c ? false : null,
                Op.Sle => Hi <= c ? true : Lo > c ? false : null,
                Op.Sgt => Lo > c ? true : Hi <= c ? false : null,
                Op.Sge => Lo >= c ? true : Hi < c ? false : null,
                Op.Ult => UHi < u ? true : ULo >= u ? false : null,
                Op.Ule => UHi <= u ? true : ULo > u ? false : null,
                Op.Ugt => ULo > u ? true : UHi <= u ? false : null,
                Op.Uge => ULo >= u ? true : UHi < u ? false : null,
                _ => null,
            };
        }
    }

    /// <summary>1: less, 2: equal, 4: greater.</summary>
    private static int Ways(Op op) => op switch
    {
        Op.Eq => 2, Op.Ne => 5, Op.Slt or Op.Ult => 1, Op.Sle or Op.Ule => 3, Op.Sgt or Op.Ugt => 4, Op.Sge or Op.Uge => 6, _ => 7,
    };

    private static bool Agree(Op a, Op b) => a is Op.Eq or Op.Ne || b is Op.Eq or Op.Ne || a < Op.Ult == b < Op.Ult;

    /// <summary>What follows for a compare of x and y when the condition <paramref name="c"/> came out as <paramref name="was"/>.</summary>
    private static bool? Order(Inst c, bool was, Op op, Inst x, Inst y, ref Range r, int depth = 0)
    {
        if (c.Op == Op.And && was && depth < 3 && c.B!.Ty == Ty.I32 && Bit(c.A!) && Bit(c.B) || c.Op == Op.Or && !was && depth < 3)
            return Order(c.A!, was, op, x, y, ref r, depth + 1) ?? Order(c.B!, was, op, x, y, ref r, depth + 1);
        if (c == x) { r.Limit(was ? Op.Ne : Op.Eq, 0, x.Ty); return null; }
        if (!c.IsCmp) return null;
        Op f = was ? c.Op : Simplify.Invert(c.Op);
        if (c.A == x && c.B!.IsConst) { r.Limit(f, c.B.Imm, x.Ty); return null; }
        if (c.A == y && c.B == x) f = Simplify.Mirror(f);
        else if (c.A != x || c.B != y) return null;
        if (!Agree(f, op)) return null;
        int have = Ways(f), want = Ways(op);
        return (have & ~want) == 0 ? true : (have & want) == 0 ? false : null;
    }

    private static bool Bit(Inst i) => i.IsCmp || i.IsFCmp || i.IsConst && i.Imm is 0 or 1 || i.Op is Op.And or Op.Or && Bit(i.A!) && Bit(i.B!);

    /// <summary>The range that a value has wherever it is computed.</summary>
    public static Range Make(Inst v, int depth = 0)
    {
        Range r = Range.Of(v.Ty);
        if (depth > 4) return r;
        switch (v.Op)
        {
            case Op.Const: r.Limit(Op.Eq, v.Imm, v.Ty); return r;
            case Op.SExt when v.Ty == Ty.I64: { Range x = Make(v.A!, depth + 1); (r.Lo, r.Hi) = (x.Lo, x.Hi); break; }
            case Op.ZExt: { Range x = Make(v.A!, depth + 1); (r.ULo, r.UHi) = (x.ULo, x.UHi); break; }
            case Op.Trunc:
            {
                Range x = Make(v.A!, depth + 1);
                if (x.Lo >= int.MinValue && x.Hi <= int.MaxValue) (r.Lo, r.Hi) = (x.Lo, x.Hi);
                break;
            }
            case Op.SExt8: (r.Lo, r.Hi) = (sbyte.MinValue, sbyte.MaxValue); break;
            case Op.SExt16: (r.Lo, r.Hi) = (short.MinValue, short.MaxValue); break;
            case Op.Load when v.Signed && v.Mem is Mem.I8 or Mem.I16: (r.Lo, r.Hi) = v.Mem == Mem.I8 ? (sbyte.MinValue, sbyte.MaxValue) : (short.MinValue, short.MaxValue); break;
            case Op.And when v.B!.IsConst && v.B.Imm >= 0: r.UHi = (ulong)v.B.Imm; break;
            case Op.Shr when v.B!.IsConst && v.B.Imm is > 0 and < 64 && v.Ty == Ty.I64: r.UHi = ulong.MaxValue >> (int)v.B.Imm; break;
            case Op.URem when v.B!.IsConst && v.B.Imm > 0: r.UHi = (ulong)v.B.Imm - 1; break;
            case Op.SRem when v.B!.IsConst && v.B.Imm > 0:
                (r.Lo, r.Hi) = (Make(v.A!, depth + 1).Lo >= 0 ? 0 : 1 - v.B.Imm, v.B.Imm - 1);
                break;
            case Op.Add when v.Nsw && v.B!.IsConst:
            {
                Range x = Make(v.A!, depth + 1);
                long c = v.B.Imm;
                if (x.Lo > long.MinValue && long.MaxValue - Math.Abs(c >> 1) * 2 - 2 > Math.Abs(x.Lo >> 1) * 2 && c is > int.MinValue and < int.MaxValue) r.Lo = Math.Max(r.Lo, x.Lo + c);
                if (x.Hi < long.MaxValue && long.MaxValue - Math.Abs(c >> 1) * 2 - 2 > Math.Abs(x.Hi >> 1) * 2 && c is > int.MinValue and < int.MaxValue) r.Hi = Math.Min(r.Hi, x.Hi + c);
                break;
            }
            case Op.Phi when v.Args is [var a, var b]:
                // Counting up from somewhere, or down.
                if (b.IsConst || a is { Op: Op.Add, Nsw: true } && a.A == v) (a, b) = (b, a);
                if (b is { Op: Op.Add, Nsw: true, B.IsConst: true } && b.A == v)
                {
                    Range s = Make(a, depth + 1);
                    if (b.B.Imm >= 0) r.Lo = s.Lo; else r.Hi = s.Hi;
                }
                if (b is { Op: Op.Add, B: { IsConst: true, Imm: > 0 and < 1 << 20 } } && b.A == v && b.B!.Imm is var step) Counted(v, a, b, step, depth, ref r);
                break;
            default: if (v.Ty == Ty.I32) r.UHi = Simplify.Max(v); break;
        }
        r.Agree(v.Ty);
        return r;
    }

    /// <summary>A counter from <paramref name="first"/> up that the end of its loop compares with a constant: as long as another
    /// step from there does not wrap, it is between the two.</summary>
    private static void Counted(Inst v, Inst first, Inst next, long step, int depth, ref Range r)
    {
        if (v.Block.Preds.Count != 2 || v.Block.Preds[v.Args![0] == next ? 0 : 1].Term is not { Op: Op.CondBr, A: { IsCmp: true, B.IsConst: true } test } term) return;
        if (test.A != next || term.Targets![0] == term.Targets[1] || !term.Targets.Contains(v.Block)) return;
        Range last = Range.Of(v.Ty), from = Make(first, depth + 1);
        last.Limit(term.Targets[0] == v.Block ? test.Op : Simplify.Invert(test.Op), test.B!.Imm, v.Ty);
        ulong top = v.Ty == Ty.I32 ? uint.MaxValue : ulong.MaxValue;
        if (last.UHi <= top - (ulong)step && from.UHi <= top - (ulong)step) (r.ULo, r.UHi) = (Math.Max(r.ULo, from.ULo), Math.Min(r.UHi, Math.Max(from.UHi, last.UHi)));
        long most = v.Ty == Ty.I32 ? int.MaxValue : long.MaxValue;
        if (last.Hi <= most - step && from.Hi <= most - step) (r.Lo, r.Hi) = (Math.Max(r.Lo, from.Lo), Math.Min(r.Hi, Math.Max(from.Hi, last.Hi)));
    }

    /// <summary>How a compare comes out in a block, if that is known. With <paramref name="edge"/>: on the way from the block to that one.</summary>
    public static bool? Decide(Op op, Inst x, Inst y, Block at, Block? edge = null)
    {
        if (x.IsConst && !y.IsConst) { (x, y) = (y, x); op = Simplify.Mirror(op); }
        if (x.Ty is not (Ty.I32 or Ty.I64)) return null;
        if (x == y) return (Ways(op) & 2) != 0;
        Range r = Make(x);
        if (y.IsConst && r.Decide(op, y.Imm, x.Ty) is { } fix) return fix;
        Range other = y.IsConst ? default : Make(y);
        bool? found = null;
        void Edge(Block p, Block to, ref Range r)
        {
            Inst t = p.Term;
            if (t.Op == Op.CondBr && t.Targets![0] != t.Targets[1])
            {
                found ??= Order(t.A!, t.Targets[0] == to, op, x, y, ref r);
                if (!y.IsConst) Order(t.A!, t.Targets[0] == to, op, y, x, ref other);
            }
            else if (t.Op == Op.Switch && t.A == x)
            {
                int k = Array.IndexOf(t.Targets!, to);
                if (k > 0 && Array.LastIndexOf(t.Targets!, to) == k) { r.Limit(t.Signed ? Op.Sge : Op.Uge, t.Cases![k * 2 - 2], x.Ty); r.Limit(t.Signed ? Op.Sle : Op.Ule, t.Cases[k * 2 - 1], x.Ty); }
            }
        }
        if (edge != null) Edge(at, edge, ref r);
        Block b = at;
        for (int n = 0; n < Far && found == null && b.Idom is { } d && d != b; n++, b = d)
            if (b.Preds.Count == 1) Edge(b.Preds[0], b, ref r);
        if (found != null) return found;
        r.Agree(x.Ty);
        if (y.IsConst) return r.Decide(op, y.Imm, x.Ty);
        other.Agree(y.Ty);
        if (r.Empty || other.Empty) return null;
        if (other.Only is { } c) return r.Decide(op, c, x.Ty);
        return op switch
        {
            Op.Slt => r.Hi < other.Lo ? true : r.Lo >= other.Hi ? false : null,
            Op.Sle => r.Hi <= other.Lo ? true : r.Lo > other.Hi ? false : null,
            Op.Sgt => r.Lo > other.Hi ? true : r.Hi <= other.Lo ? false : null,
            Op.Sge => r.Lo >= other.Hi ? true : r.Hi < other.Lo ? false : null,
            Op.Ult => r.UHi < other.ULo ? true : r.ULo >= other.UHi ? false : null,
            Op.Ule => r.UHi <= other.ULo ? true : r.ULo > other.UHi ? false : null,
            Op.Ugt => r.ULo > other.UHi ? true : r.UHi <= other.ULo ? false : null,
            Op.Uge => r.ULo >= other.UHi ? true : r.UHi < other.ULo ? false : null,
            _ => null,
        };
    }
}
