namespace Ftlc.IR;

/// <summary>Branches that are decided before they are reached: by an earlier branch (then they go away), or on some of the ways
/// to them (then these ways skip them, with a copy of what is computed there).</summary>
public static class Threading
{
    private const int MaxCopy = 8, MaxWork = 400;

    /// <summary>Compares that the branches above decide become constants, and values that they fix too.</summary>
    public static bool Decided(Function f)
    {
        f.Rebuild();
        f.Dominators();
        bool any = false, fixes = false;
        Dictionary<(Ty, long), Inst>? made = null;
        Inst K(Ty t, long v)
        {
            if ((made ??= []).TryGetValue((t, v), out Inst? c)) return c;
            made[(t, v)] = c = new Inst(Op.Const, t) { Imm = v, Block = f.Entry };
            return c;
        }
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) i.Mark = false;
        foreach (Block b in f.Blocks)
        {
            foreach (Inst i in b.Insts)
                if (i.IsCmp && !i.A!.IsConst && Facts.Decide(i.Op, i.A, i.B!, b) is { } yes) { i.Fwd = K(Ty.I32, yes ? 1 : 0); any = true; }
            Inst t = b.Term;
            if (t.Op != Op.CondBr) continue;
            if (!t.A!.IsConst && t.A.Block != b && Settled(t.A, b, null) is { } way) { t.A = K(Ty.I32, way ? 1 : 0); any = true; continue; }
            Block? same = t.A is { Op: Op.Eq, B.IsConst: true } ? t.Targets![0] : t.A is { Op: Op.Ne, B.IsConst: true } ? t.Targets![1] : null;
            if (same is { Preds.Count: 1 } && !t.A!.A!.IsConst) { t.A.A.Mark = true; fixes = true; }
        }
        if (fixes)
            foreach (Block b in f.Blocks)
            {
                if (b.Idom == b) continue;
                foreach (Inst i in b.Insts)
                {
                    if (i.Op == Op.Phi)
                    {
                        for (int k = 0; k < i.Args!.Length; k++) if (i.Args[k].Mark && Known(i.Args[k], b.Preds[k], b) is { } v) { i.Args[k] = K(v.Ty, v.Imm); any = true; }
                        continue;
                    }
                    if (i.A is { Mark: true } && Known(i.A, b, null) is { } x) { i.A = K(x.Ty, x.Imm); any = true; }
                    if (i.B is { Mark: true } && Known(i.B, b, null) is { } y) { i.B = K(y.Ty, y.Imm); any = true; }
                    if (i.C is { Mark: true } && Known(i.C, b, null) is { } z) { i.C = K(z.Ty, z.Imm); any = true; }
                    if (i.Args != null) for (int k = 0; k < i.Args.Length; k++) if (i.Args[k].Mark && Known(i.Args[k], b, null) is { } v) { i.Args[k] = K(v.Ty, v.Imm); any = true; }
                }
            }
        if (made != null) f.Entry.Insts.InsertRange(0, made.Values);
        if (any) f.ResolveAll();
        return any;
    }

    /// <summary>The constant that a value was found equal to on the way here.</summary>
    private static Inst? Known(Inst v, Block b, Block? edge)
    {
        if (edge != null && Same(b, edge, v) is { } c) return c;
        for (int n = 0; n < 24 && b.Idom is { } d && d != b; n++, b = d)
            if (b.Preds.Count == 1 && Same(b.Preds[0], b, v) is { } x) return x;
        return null;
    }

    private static Inst? Same(Block p, Block to, Inst v) =>
        p.Term is { Op: Op.CondBr, A: { Op: Op.Eq or Op.Ne, B.IsConst: true } c } t && c.A == v && t.Targets![0] != t.Targets[1]
        && t.Targets[c.Op == Op.Eq ? 0 : 1] == to ? c.B : null;

    // ---- ways that skip a branch ----

    public static bool Run(Function f)
    {
        if (f.NoPromote) return false;
        bool any = false;
        for (int round = 0; round < 4; round++)
        {
            f.Rebuild();
            f.Dominators();
            List<(Block B, Block From, Block To)>? found = null;
            int work = 0;
            foreach (Block b in f.Blocks)
            {
                if (b.Preds.Count < 2 || b == f.Entry || b.Term.Op is not (Op.CondBr or Op.Switch) || b.Loop?.Head == b || Passes.Labelled(f, b)) continue;
                if (Size(b) is var size && size > MaxCopy) continue;
                foreach (Block p in b.Preds)
                {
                    if (p == b || p.Term.Op is not (Op.Br or Op.CondBr) || Way(b, p) is not { } to || to == b) continue;
                    // (Another way back to the head of a loop makes it harder to see through.)
                    if (b.Loop?.Head == to || (work += size + 1) > MaxWork) continue;
                    (found ??= []).Add((b, p, to));
                }
            }
            if (found == null) break;
            any = true;
            Block? last = null;
            foreach (var (b, p, to) in found)
            {
                if (last != b) Unroll.Close(f, x => x == b);
                last = b;
                Copy(f, b, p, to);
            }
            f.Rebuild();
            f.ResolveAll();
            Promote.Run(f);
            Simplify.Run(f);
            Passes.Dce(f);
            Passes.Cfg(f);
        }
        return any;
    }

    /// <summary>What a copy of a block costs; too much for one that has something in it that must not be copied.</summary>
    private static int Size(Block b)
    {
        int n = 0;
        foreach (Inst i in b.Insts)
        {
            if (i.Op is Op.Phi or Op.Const or Op.FConst or Op.GlobalAddr || i.IsTerm) continue;
            if (i.Op is Op.Alloca or Op.LabelAddr or Op.AsmOp or Op.Call or Op.Syscall or Op.Trap or Op.VMaskStore) return int.MaxValue;
            n++;
        }
        return n;
    }

    /// <summary>Where a block goes when it is entered from <paramref name="p"/>, if that is certain.</summary>
    private static Block? Way(Block b, Block p)
    {
        int at = b.Preds.IndexOf(p);
        Inst t = b.Term;
        Inst c = On(t.A!, b, at);
        if (t.Op == Op.Switch)
        {
            if (Value(t.A!, b, p, at, 0) is not { } v) return null;
            ulong U(long x) => t.A!.Ty == Ty.I32 ? (uint)x : (ulong)x;
            for (int k = 0; k < t.Cases!.Length; k += 2)
                if (t.Signed ? v >= t.Cases[k] && v <= t.Cases[k + 1] : U(v) >= U(t.Cases[k]) && U(v) <= U(t.Cases[k + 1])) return t.Targets![k / 2 + 1];
            return t.Targets![0];
        }
        return Value(t.A!, b, p, at, 0) is { } x ? t.Targets![x != 0 ? 0 : 1]
            : c.Block != b && Settled(c, p, b) is { } y ? t.Targets![y ? 0 : 1] : null;
    }

    /// <summary>Whether a value from elsewhere is not zero.</summary>
    private static bool? Settled(Inst c, Block b, Block? edge) =>
        c.Ty is not (Ty.I32 or Ty.I64) ? null : Facts.Decide(Op.Ne, c, Zero(c.Ty), b, edge) ?? (c.IsCmp ? Facts.Decide(c.Op, c.A!, c.B!, b, edge) : null);

    private static Inst Zero(Ty t) => new(Op.Const, t);

    private static Inst On(Inst v, Block b, int at) => v.Op == Op.Phi && v.Block == b ? v.Args![at] : v;

    private static long? Value(Inst v, Block b, Block p, int at, int depth)
    {
        if (v.IsConst) return v.Imm;
        if (v.Block != b) return null;
        if (v.Op == Op.Phi) { Inst x = v.Args![at]; return x.IsConst ? x.Imm : x.Block != b && x.Ty is Ty.I32 or Ty.I64 ? Facts.Decide(Op.Ne, x, Zero(x.Ty), p, b) == false ? 0 : null : null; }
        if (depth > 5 || !v.IsPure) return null;
        if (v.Op is >= Op.Add and <= Op.MulHU or >= Op.Eq and <= Op.Uge)
        {
            long? r = Value(v.B!, b, p, at, depth + 1);
            if (Value(v.A!, b, p, at, depth + 1) is { } l)
            {
                if (r is { } n) return Simplify.FoldInt(v.Op, v.A!.Ty, l, v.Op is >= Op.Shl and <= Op.Rotl ? n & (v.Ty == Ty.I64 ? 63 : 31) : n);
                if (v.Op == Op.And && l == 0) return 0;
            }
            else if (v.Op == Op.And && r == 0) return 0;
            if (!v.IsCmp) return null;
            Inst x = On(v.A!, b, at), y = On(v.B!, b, at);
            if (r is { } k && !y.IsConst) y = new Inst(Op.Const, y.Ty) { Imm = k };
            return x.Block != b && y.Block != b && Facts.Decide(v.Op, x, y, p, b) is { } yes ? yes ? 1 : 0 : null;
        }
        if (v.Op is < Op.Neg or > Op.ZExt16 || Value(v.A!, b, p, at, depth + 1) is not { } a) return null;
        return v.Op switch
        {
            Op.Neg => v.Ty == Ty.I64 ? -a : -(int)a, Op.Not => ~a, Op.SExt => a, Op.ZExt => (uint)a, Op.Trunc => (int)a,
            Op.SExt8 => (sbyte)a, Op.ZExt8 => (byte)a, Op.SExt16 => (short)a, Op.ZExt16 => (ushort)a, _ => null,
        };
    }

    /// <summary>Gives <paramref name="p"/> a copy of a block, which goes to <paramref name="to"/>, or wherever the block goes. Values of
    /// the block are not used elsewhere (<see cref="Unroll.Close(Function, Func{Block, bool})"/>).</summary>
    private static void Copy(Function f, Block b, Block p, Block? to)
    {
        int at = b.Preds.IndexOf(p);
        var map = new Dictionary<Inst, Inst>();
        Block n = f.NewBlock();
        foreach (Inst i in b.Insts)
        {
            if (i.Op == Op.Phi) { map[i] = i.Args![at]; continue; }
            if (i.IsTerm && to != null) break;
            Inst x = map[i] = n.Add(i.Clone());
            if (i.A != null) x.A = map.GetValueOrDefault(i.A, i.A);
            if (i.B != null) x.B = map.GetValueOrDefault(i.B, i.B);
            if (i.C != null) x.C = map.GetValueOrDefault(i.C, i.C);
            if (x.Args is { } a) for (int k = 0; k < a.Length; k++) a[k] = map.GetValueOrDefault(a[k], a[k]);
        }
        if (to != null) n.Add(new Inst(Op.Br, Ty.None) { Targets = [to] });
        n.Preds = [p];
        foreach (Block s in n.Succs) Unroll.AddPred(s, b, n, map);
        Block[] t = p.Term.Targets!;
        for (int k = 0; k < t.Length; k++) if (t[k] == b) t[k] = n;
        b.Preds.RemoveAt(at);
        foreach (Inst i in b.Insts)
        {
            if (i.Op != Op.Phi) break;
            Inst[] a = i.Args!;
            i.Args = [.. a.AsSpan(0, at), .. a.AsSpan(at + 1)];
        }
    }

    /// <summary>An interpreter's loop: each case gets its own jump to the next one, which the processor predicts better.</summary>
    public static bool Dispatch(Function f)
    {
        if (f.NoPromote || f.HasLabels) return false;
        f.Rebuild();
        List<Block>? work = null;
        bool loops = false;
        foreach (Block b in f.Blocks)
            if (b.Term is { Op: Op.Switch, Targets.Length: > 5 } && b.Preds.Count > 1 && Size(b) <= 6)
            {
                if (!loops) { f.Dominators(); loops = true; }
                if (b.Loop?.Head == b && b.Loop.Body.Count < 200) (work ??= []).Add(b);
            }
        if (work == null || work.Count > 4) return false;
        foreach (Block b in work)
        {
            Loop l = b.Loop!;
            // What all cases do before the next round is copied first.
            if (l.Latches is [var m] && m != b && m.Preds.Count > 2 && m.Term.Op == Op.Br && Size(m) <= 4 && m.Loop == l) Spread(m);
            if (b.Preds.Count <= 40) Spread(b);
        }
        f.Rebuild();
        f.ResolveAll();
        Promote.Run(f);
        return true;

        void Spread(Block b)
        {
            Loop? l = b.Loop;
            Unroll.Close(f, x => x == b);
            foreach (Block p in b.Preds.ToArray())
                if (p != b && p.Term.Op == Op.Br && (b != l!.Head || p.Loop != null || p.Order < 0) && (p.Order < 0 || l.Has(p))) Copy(f, b, p, null);
        }
    }
}
