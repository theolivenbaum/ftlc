namespace Ftlc.IR;

/// <summary>A natural loop with one way in, one back edge and one way out.</summary>
public sealed class LoopShape
{
    public required Block Head, Latch, Pre;
    /// <summary>The block that leaves, and where to.</summary>
    public required Block Exit, After;
    public required List<Block> Body;       // in reverse postorder
    public required HashSet<Block> In;
    public bool Innermost;

    /// <summary>The loop at a header, or null when it has another shape. After Dominators.</summary>
    public static LoopShape? At(Function f, Block h)
    {
        Block? latch = null, pre = null;
        foreach (Block p in h.Preds)
            if (h.Dominates(p)) { if (latch != null) return null; latch = p; }
            else { if (pre != null) return null; pre = p; }
        if (latch == null || pre == null || pre.Term.Op != Op.Br) return null;
        var inside = new HashSet<Block> { h };
        var work = new Stack<Block>();
        work.Push(latch);
        while (work.TryPop(out Block? b))
            if (inside.Add(b)) foreach (Block p in b.Preds) work.Push(p);
        var body = inside.ToList();
        body.Sort((x, y) => x.Order.CompareTo(y.Order));
        Block? exit = null, after = null;
        bool inner = true;
        foreach (Block b in body)
        {
            inner &= b.LoopHead == h;
            if (b.Succs.Length == 0) return null;
            foreach (Block s in b.Succs)
                if (!inside.Contains(s)) { if (exit != null) return null; (exit, after) = (b, s); }
        }
        if (exit == null || !exit.Dominates(latch)) return null;
        return new LoopShape { Head = h, Latch = latch, Pre = pre, Exit = exit, After = after!, Body = body, In = inside, Innermost = inner };
    }
}

/// <summary>What is known about the value of an integer, as the signed number that its type holds.</summary>
public readonly record struct Range(long Lo, long Hi)
{
    public static Range Full(Ty t) => t == Ty.I64 ? new(long.MinValue, long.MaxValue) : new(int.MinValue, int.MaxValue);
    private static Range Of(Int128 lo, Int128 hi, Ty t)
    {
        Range f = Full(t);
        return lo < f.Lo || hi > f.Hi ? f : new((long)lo, (long)hi);
    }

    private Range Meet(Range o) => new(Math.Max(Lo, o.Lo), Math.Min(Hi, o.Hi));
    private bool Within(long lo, long hi) => Lo >= lo && Hi <= hi;

    /// <summary>The bits of the narrowest lane that holds every value, extended by its sign or, when none is negative, by zeros.</summary>
    public int Fit
    {
        get
        {
            foreach (int w in (ReadOnlySpan<int>)[8, 16, 32]) if (Lo < 0 ? FitsSigned(w) : (ulong)Hi < 1UL << w) return w;
            return 64;
        }
    }

    public bool FitsSigned(int w) => w >= 64 || Lo >= -(1L << (w - 1)) && Hi < 1L << (w - 1);
    public bool FitsUnsigned(int w) => Lo >= 0 && (w >= 64 || Hi < 1L << w);

    public static Range Get(Inst v, int depth = 0)
    {
        Ty t = v.Ty;
        if (v.IsConst) return new(v.Imm, v.Imm);
        if (depth > 12 || t is not (Ty.I32 or Ty.I64)) return Full(t);
        Range A() => Get(v.A!, depth + 1);
        Range B() => Get(v.B!, depth + 1);
        switch (v.Op)
        {
            case Op.Load:
                return (v.Mem, v.Signed) switch
                {
                    (Mem.I8, false) => new(0, 255), (Mem.I8, true) => new(-128, 127), (Mem.I16, false) => new(0, 65535), (Mem.I16, true) => new(-32768, 32767),
                    (Mem.I32, false) when t == Ty.I64 => new(0, uint.MaxValue), (Mem.I32, true) when t == Ty.I64 => new(int.MinValue, int.MaxValue),
                    _ => Full(t),
                };
            case Op.ZExt8: return A() is var a8 && a8.Within(0, 255) ? a8 : new(0, 255);
            case Op.ZExt16: return A() is var a16 && a16.Within(0, 65535) ? a16 : new(0, 65535);
            case Op.SExt8: return A() is var s8 && s8.Within(-128, 127) ? s8 : new(-128, 127);
            case Op.SExt16: return A() is var s16 && s16.Within(-32768, 32767) ? s16 : new(-32768, 32767);
            case Op.SExt: return A();
            case Op.ZExt: return A() is { Lo: >= 0 } zx ? zx : new(0, uint.MaxValue);
            case Op.Trunc: return A() is var tr && tr.Within(int.MinValue, int.MaxValue) ? tr : Full(t);
            case Op.Add: { Range a = A(), b = B(); return Of((Int128)a.Lo + b.Lo, (Int128)a.Hi + b.Hi, t); }
            case Op.Sub: { Range a = A(), b = B(); return Of((Int128)a.Lo - b.Hi, (Int128)a.Hi - b.Lo, t); }
            case Op.Neg: { Range a = A(); return Of(-(Int128)a.Hi, -(Int128)a.Lo, t); }
            case Op.Not: { Range a = A(); return new(~a.Hi, ~a.Lo); }
            case Op.Mul:
            {
                Range a = A(), b = B();
                Int128 w = (Int128)a.Lo * b.Lo, x = (Int128)a.Lo * b.Hi, y = (Int128)a.Hi * b.Lo, z = (Int128)a.Hi * b.Hi;
                return Of(Int128.Min(Int128.Min(w, x), Int128.Min(y, z)), Int128.Max(Int128.Max(w, x), Int128.Max(y, z)), t);
            }
            case Op.Shl when v.B!.IsConst:
            {
                Range a = A();
                int n = (int)v.B.Imm & (t == Ty.I64 ? 63 : 31);
                return Of((Int128)a.Lo << n, (Int128)a.Hi << n, t);
            }
            case Op.Sar when v.B!.IsConst: { Range a = A(); int n = (int)v.B.Imm & (t == Ty.I64 ? 63 : 31); return new(a.Lo >> n, a.Hi >> n); }
            case Op.Shr when v.B!.IsConst:
            {
                Range a = A();
                int n = (int)v.B.Imm & (t == Ty.I64 ? 63 : 31);
                if (a.Lo >= 0) return new(a.Lo >> n, a.Hi >> n);
                return n == 0 ? a : t == Ty.I64 ? new(0, (long)(ulong.MaxValue >> n)) : new(0, uint.MaxValue >> n);
            }
            case Op.And:
            {
                Range a = A(), b = B();
                if (a.Lo >= 0 && b.Lo >= 0) return new(0, Math.Min(a.Hi, b.Hi));
                return a.Lo >= 0 ? new(0, a.Hi) : b.Lo >= 0 ? new(0, b.Hi) : Full(t);
            }
            case Op.Or or Op.Xor:
            {
                Range a = A(), b = B();
                return a.Lo >= 0 && b.Lo >= 0 ? new(0, (long)(ulong.MaxValue >> System.Numerics.BitOperations.LeadingZeroCount((ulong)(a.Hi | b.Hi) | 1))) : Full(t);
            }
            case Op.Select: { Range a = Get(v.B!, depth + 1), b = Get(v.C!, depth + 1); return new(Math.Min(a.Lo, b.Lo), Math.Max(a.Hi, b.Hi)); }
            case >= Op.Eq and <= Op.Uge or >= Op.FEq and <= Op.FLe: return new(0, 1);
            case Op.Phi: return OfPhi(v, depth);
            default: return Full(t);
        }
    }

    private static Range OfPhi(Inst p, int depth)
    {
        if (Counter(p) is { } c) return c;
        // Any other phi of a loop could depend on itself.
        if (depth > 4 || p.Args!.Length > 3 || p.Block.Preds.Exists(x => x.Order >= p.Block.Order)) return Full(p.Ty);
        Range r = Get(p.Args[0], depth + 3);
        for (int k = 1; k < p.Args.Length; k++) { Range o = Get(p.Args[k], depth + 3); r = new(Math.Min(r.Lo, o.Lo), Math.Max(r.Hi, o.Hi)); }
        return r;
    }

    /// <summary>A counter from one constant to another, tested at the end of its loop.</summary>
    private static Range? Counter(Inst p)
    {
        Block h = p.Block;
        if (p.Args!.Length != 2) return null;
        int back = h.Dominates(h.Preds[0]) ? 0 : 1;
        Block latch = h.Preds[back];
        if (!h.Dominates(latch) || latch.Term.Op != Op.CondBr) return null;
        Inst next = p.Args[back], first = p.Args[1 - back], test = latch.Term.A!;
        if (next is not { Op: Op.Add, B.IsConst: true } || next.A != p || !first.IsConst || !test.IsCmp || test.A != next || !test.B!.IsConst) return null;
        long step = next.B!.Imm, end = test.B.Imm, from = first.Imm;
        Op o = latch.Term.Targets![0] == h ? test.Op : Simplify.Invert(test.Op);
        if (latch.Term.Targets[0] == latch.Term.Targets[1]) return null;
        // The value that passes the test is the next one of the phi; the one after that must not wrap around.
        long max = p.Ty == Ty.I64 ? long.MaxValue : int.MaxValue, min = p.Ty == Ty.I64 ? long.MinValue : int.MinValue;
        if (step is > int.MaxValue or < int.MinValue) return null;
        Range r;
        if (step > 0 && (o is Op.Slt or Op.Sle || o is Op.Ult or Op.Ule && from >= 0 && end >= 0)) r = new(from, Math.Max(from, o is Op.Slt or Op.Ult ? end - (end == min ? 0 : 1) : end));
        else if (step < 0 && o is Op.Sgt or Op.Sge) r = new(Math.Min(from, o == Op.Sgt ? end + (end == max ? 0 : 1) : end), from);
        else if (o == Op.Ne && step == 1 && end > from) r = new(from, end - 1);
        else if (o == Op.Ne && step == -1 && end < from) r = new(end + 1, from);
        else return null;
        return r.Hi > max - Math.Max(step, 0) || r.Lo < min - Math.Min(step, 0) ? null : r;
    }
}
