namespace Ftlc.IR;

/// <summary>Unrolling: loops that run a few times known in advance become straight code; small innermost counted ones do
/// several rounds per test.</summary>
public sealed class Unroll
{
    private const int MaxTrips = 32, FullTrips = 16, FullSize = 220, NestSize = 480, Partial = 24;

    private readonly Function _f;
    private readonly Dictionary<Inst, long?> _env = [], _next = [];
    private int _steps;

    private Unroll(Function f) => _f = f;

    // ---- how often a loop runs ----

    /// <summary>The most times that a loop's body can start, when that follows from constants; 0: not known, or above
    /// <paramref name="max"/>.</summary>
    public static int Trips(Loop l, int max)
    {
        if (l.Latches.Count != 1 || l.Preheader is not { } pre) return 0;
        var u = new Unroll(null!);
        int at = l.Head.Preds.IndexOf(pre), back = l.Head.Preds.IndexOf(l.Latches[0]);
        foreach (Inst p in l.Head.Insts)
        {
            if (p.Op != Op.Phi) break;
            u._env[p] = p.Args![at] is { IsConst: true } c ? c.Imm : null;
        }
        if (u._env.Count == 0) return 0;
        var tests = new List<Inst>();
        foreach (Block b in l.Body)
            if (b.Term is { Op: Op.CondBr } t && b.Dominates(l.Latches[0]) && (!l.Has(t.Targets![0]) || !l.Has(t.Targets[1]))) tests.Add(t);
        for (int n = 1; n <= max; n++)
        {
            bool known = false;
            foreach (Inst t in tests)
            {
                if (u.Eval(t.A!, l, 0) is not { } v) continue;
                known = true;
                if (!l.Has(t.Targets![v != 0 ? 0 : 1])) return n;
            }
            if (!known) return 0;
            u._next.Clear();
            foreach (Inst p in u._env.Keys) u._next[p] = u.Eval(p.Args![back], l, 0);
            foreach (var (p, v) in u._next) u._env[p] = v;
        }
        return 0;
    }

    private long? Eval(Inst i, Loop l, int depth)
    {
        if (i.IsConst) return i.Imm;
        if (_env.TryGetValue(i, out long? v)) return v;
        if (depth > 10 || ++_steps > 20000 || !l.Has(i.Block)) return null;
        if (i.Op is >= Op.Add and <= Op.MulHU or >= Op.Eq and <= Op.Uge)
            return Eval(i.A!, l, depth + 1) is { } a && Eval(i.B!, l, depth + 1) is { } b ? Simplify.FoldInt(i.Op, i.A!.Ty, a, i.Op is >= Op.Shl and <= Op.Rotl ? b & (i.Ty == Ty.I64 ? 63 : 31) : b) : null;
        if (i.Op is < Op.Neg or > Op.ZExt16 || Eval(i.A!, l, depth + 1) is not { } x) return null;
        bool w = i.Ty == Ty.I64;
        return i.Op switch
        {
            Op.Neg => w ? -x : -(int)x, Op.Not => ~x, Op.SExt => x, Op.ZExt => (uint)x, Op.Trunc => (int)x,
            Op.SExt8 => (sbyte)x, Op.ZExt8 => (byte)x, Op.SExt16 => (short)x, Op.ZExt16 => (ushort)x, _ => null,
        };
    }

    // ---- copies ----

    /// <summary>What a loop computes and others use goes through memory, so that the loop can be copied;
    /// <see cref="Promote"/> undoes it.</summary>
    public static void Close(Function f, Loop l) => Close(f, (def, use) => l.Has(def) && !l.Has(use));

    /// <summary>The same for each block of a set.</summary>
    public static void Close(Function f, HashSet<Block> each) => Close(f, (def, use) => def != use && each.Contains(def));

    /// <summary>The same for uses that are outside in the sense of <paramref name="leaves"/>, given both blocks.</summary>
    private static void Close(Function f, Func<Block, Block, bool> leaves)
    {
        var slots = new Dictionary<Inst, Inst>();
        foreach (Block b in f.Blocks)
        {
            for (int k = 0; k < b.Insts.Count; k++)
            {
                Inst i = b.Insts[k];
                if (i.Op == Op.Phi)
                {
                    for (int n = 0; n < i.Args!.Length; n++)
                        if (leaves(i.Args[n].Block, b.Preds[n])) i.Args[n] = Get(i.Args[n], b.Preds[n], b.Preds[n].Insts.Count - 1);
                    continue;
                }
                int at = k;
                if (i.A != null && leaves(i.A.Block, b)) { i.A = Get(i.A, b, at); k++; }
                if (i.B != null && leaves(i.B.Block, b)) { i.B = Get(i.B, b, at); k++; }
                if (i.C != null && leaves(i.C.Block, b)) { i.C = Get(i.C, b, at); k++; }
                if (i.Args != null)
                    for (int n = 0; n < i.Args.Length; n++) if (leaves(i.Args[n].Block, b)) { i.Args[n] = Get(i.Args[n], b, at); k++; }
            }
        }

        Inst Get(Inst v, Block b, int at)
        {
            Mem m = v.Ty switch { Ty.I32 => Mem.I32, Ty.I64 => Mem.I64, Ty.F32 => Mem.F32, Ty.F64 => Mem.F64, Ty.V128 => Mem.V128, _ => Mem.V256 };
            if (!slots.TryGetValue(v, out Inst? s))
            {
                slots[v] = s = new Inst(Op.Alloca, Ty.I64) { Imm = Vec.Bytes(v.Ty) > 8 ? 32 : 8, Align = Vec.Bytes(v.Ty) > 8 ? 32 : 8, Block = f.Entry };
                f.Entry.Insts.Insert(0, s);
                int n = v.Block.Insts.IndexOf(v) + 1;
                while (v.Block.Insts[n].Op == Op.Phi) n++;
                v.Block.Insts.Insert(n, new Inst(Op.Store, Ty.None) { A = s, B = v, Mem = m, Block = v.Block });
            }
            var r = new Inst(Op.Load, v.Ty) { A = s, Mem = m, Block = b };
            b.Insts.Insert(at, r);
            return r;
        }
    }

    /// <summary>Whether a loop can be copied at all, and what that costs.</summary>
    public static int Size(Loop l)
    {
        int n = 0;
        foreach (Block b in l.Body)
            foreach (Inst i in b.Insts)
                switch (i.Op)
                {
                    case Op.Alloca or Op.LabelAddr or Op.IndirectBr or Op.AsmOp or Op.JumpTable: return int.MaxValue;
                    case Op.Const or Op.FConst or Op.GlobalAddr or Op.Phi or Op.Br or Op.SExt or Op.ZExt or Op.Trunc: break;
                    case Op.Call: n += 5 + i.Args!.Length; break;
                    default: n++; break;
                }
        return n;
    }

    /// <summary>Loops with few rounds become straight code.</summary>
    public static bool Full(Function f)
    {
        if (f.NoPromote || f.HasLabels) return false;
        bool any = false;
        for (int round = 0; round < 40; round++)
        {
            LoopPasses.Preheaders(f);
            bool some = false;
            for (int k = f.Loops.Count - 1; k >= 0 && !some; k--)
            {
                Loop l = f.Loops[k];
                if (l.Body.Count > 40) continue;
                int size = Size(l);
                if (size > NestSize) continue;
                int trips = Trips(l, MaxTrips);
                if (trips == 0) continue;
                // The counting itself disappears.
                int kept = Math.Max(1, size - 3);
                if (trips > 1 && (trips > FullTrips ? kept * trips > FullSize / 2 : kept * trips > (l.HasInner ? NestSize : FullSize))) continue;
                Close(f, l);
                Copy(f, l, trips);
                some = true;
            }
            if (!some) break;
            any = true;
            f.Rebuild();
            f.ResolveAll();
            Promote.Run(f);
            Simplify.Run(f);
            Passes.Cfg(f);
        }
        return any;
    }

    private static void Copy(Function f, Loop l, int trips)
    {
        f.Renumber();
        Block head = l.Head, latch = l.Latches[0];
        int back = head.Preds.IndexOf(latch), enter = 1 - back;
        List<Block> body = l.Body;
        var insts = new List<Inst>[body.Count];
        for (int b = 0; b < insts.Length; b++) insts[b] = [.. body[b].Insts];
        var map = new Dictionary<Inst, Inst>();
        var last = new Dictionary<Inst, Inst>();
        var phis = new List<Inst>();
        foreach (Inst p in head.Insts) if (p.Op == Op.Phi) phis.Add(p); else break;
        Inst from = latch.Term;                     // of the copy before
        Block[] ends = [.. from.Targets!];
        for (int n = 1; n < trips; n++)
        {
            (map, last) = (last, map);
            map.Clear();
            foreach (Inst p in phis) { Inst v = p.Args![back]; map[p] = last.GetValueOrDefault(v, v); }
            var to = new Dictionary<Block, Block>();
            foreach (Block b in body) to[b] = f.NewBlock();
            for (int k = 0; k < from.Targets!.Length; k++) if (from.Targets[k] == head) from.Targets[k] = to[head];
            to[head].Preds = [from.Block];
            for (int b = 0; b < insts.Length; b++)
                foreach (Inst i in insts[b])
                {
                    if (b == 0 && i.Op == Op.Phi) continue;
                    map[i] = to[body[b]].Add(i.Clone());
                }
            for (int b = 0; b < insts.Length; b++)
            {
                Block c = to[body[b]];
                foreach (Inst i in c.Insts)
                {
                    if (i.A != null) i.A = map.GetValueOrDefault(i.A, i.A);
                    if (i.B != null) i.B = map.GetValueOrDefault(i.B, i.B);
                    if (i.C != null) i.C = map.GetValueOrDefault(i.C, i.C);
                    if (i.Args is { } a) for (int k = 0; k < a.Length; k++) a[k] = map.GetValueOrDefault(a[k], a[k]);
                }
                if (b > 0) foreach (Block p in body[b].Preds) c.Preds.Add(to[p]);
                Block[]? t = c.Term.Targets;
                if (body[b] == latch) c.Term.Targets = t = [.. ends];
                for (int k = 0; k < t?.Length; k++)
                    if (t[k] == head) { }           // for the next copy
                    else if (l.Has(t[k])) t[k] = to[t[k]];
                    else AddPred(t[k], body[b], c, map);
            }
            from = to[latch].Term;
        }
        // The last one does not come back.
        Block end = f.NewBlock();
        end.Add(new Inst(Op.Unreachable, Ty.None));
        end.Preds = [from.Block];
        for (int k = 0; k < from.Targets!.Length; k++) if (from.Targets[k] == head) from.Targets[k] = end;
        foreach (Inst p in phis) p.Fwd = p.Args![enter];
        head.Insts.RemoveRange(0, phis.Count);
        head.Preds = [head.Preds[enter]];
    }

    /// <summary>A block gets another predecessor, which brings what an old one did.</summary>
    public static void AddPred(Block to, Block like, Block p, Dictionary<Inst, Inst> map)
    {
        if (to.Preds.Contains(p)) return;
        int at = to.Preds.IndexOf(like);
        foreach (Inst i in to.Insts)
        {
            if (i.Op != Op.Phi) break;
            Inst v = i.Args![at];
            i.Args = [.. i.Args, map.GetValueOrDefault(v, v)];
        }
        to.Preds.Add(p);
    }

    // ---- several rounds per test ----

    /// <summary>Innermost loops of one block that count up or down to a bound.</summary>
    public static bool Rounds(Function f)
    {
        if (f.NoPromote || f.HasLabels) return false;
        LoopPasses.Preheaders(f);
        List<Loop>? work = null;
        foreach (Loop l in f.Loops) if (l.Body.Count == 1 && !l.Head.Vector && l.Preheader != null) (work ??= []).Add(l);
        if (work == null) return false;
        bool any = false;
        foreach (Loop l in work) any |= Several(f, l);
        if (!any) return false;
        f.Rebuild();
        f.ResolveAll();
        Promote.Run(f);
        return true;
    }

    private static bool Several(Function f, Loop l)
    {
        Block h = l.Head, pre = l.Preheader!;
        Inst t = h.Term;
        if (h.Preds.Count != 2 || t.Op != Op.CondBr || !t.A!.IsCmp || t.Targets![0] == t.Targets[1]) return false;
        int size = Size(l);
        if (size > Partial) return false;
        foreach (Inst i in h.Insts) if (i.Op is Op.Call or Op.Syscall or Op.Trap or Op.MemCopy or Op.MemZero or Op.SDiv or Op.UDiv or Op.FDiv or Op.FSqrt || i.Volatile) return false;
        Inst c = t.A;
        Op op = t.Targets[0] == h ? c.Op : Simplify.Invert(c.Op);
        Inst v = c.A!, n = c.B!;
        if (n.Block == h) { (v, n) = (n, v); op = Simplify.Mirror(op); }
        if (n.Block == h || v is not { Op: Op.Add, A: { Op: Op.Phi } p, B: { IsConst: true, Imm: var step } } || p.Block != h) return false;
        int back = h.Preds.IndexOf(h);
        if (p.Args![back] != v || step is 0 or > 1 << 20 or < -(1 << 20)) return false;
        if (step > 0 ? op is not (Op.Slt or Op.Sle or Op.Ult or Op.Ule) : op is not (Op.Sgt or Op.Sge) || !n.IsConst) return false;
        int times = size <= 9 ? 4 : 2;
        Inst start = p.Args[1 - back];
        if (n.IsConst && start.IsConst && (n.Imm - start.Imm) / step < 2 * times) return false;
        long far = (times - 1) * step;
        Ty ty = v.Ty;
        if (n.IsConst && !(ty == Ty.I32 ? n.Imm - far is >= int.MinValue and <= int.MaxValue && (step < 0 || n.Imm > far || n.Imm < 0 && op is Op.Ult or Op.Ule) : step < 0 ? n.Imm < 1L << 60 : n.Imm > far)) return false;
        if (n.IsConst && step > 0 && op is Op.Ult or Op.Ule && n.Imm < 0) return false;
        Close(f, l);
        // Before: whether there are that many rounds.
        pre.Insts.RemoveAt(pre.Insts.Count - 1);
        Inst K(long k) => pre.Add(new Inst(Op.Const, ty) { Imm = k });
        Inst lim = n.IsConst ? K(n.Imm - far) : pre.Add(new Inst(Op.Sub, ty) { A = n, B = K(far) });
        Inst ok = pre.Add(new Inst(op, Ty.I32) { A = start, B = lim });
        // (That a bound this close to the smallest number does not wrap.)
        if (!n.IsConst) ok = pre.Add(new Inst(Op.And, Ty.I32) { A = ok, B = pre.Add(new Inst(op is Op.Ult or Op.Ule ? Op.Ugt : Op.Sgt, Ty.I32) { A = n, B = K(far) }) });
        Block m = f.NewBlock(), more = f.NewBlock(), join = f.NewBlock();
        pre.Add(new Inst(Op.CondBr, Ty.None) { A = ok, Targets = [m, join] });
        var phis = new List<Inst>();
        var map = new Dictionary<Inst, Inst>();
        var next = new Dictionary<Inst, Inst>();
        foreach (Inst i in h.Insts)
        {
            if (i.Op != Op.Phi) break;
            phis.Add(i);
            map[i] = m.Add(new Inst(Op.Phi, i.Ty) { Args = [i.Args![1 - back], null!] });
        }
        Inst[] body = h.Insts.GetRange(phis.Count, h.Insts.Count - phis.Count - 1).ToArray();
        for (int k = 0; k < times; k++)
        {
            foreach (Inst i in body)
            {
                Inst x = i.Clone();
                if (i.A != null) x.A = map.GetValueOrDefault(i.A, i.A);
                if (i.B != null) x.B = map.GetValueOrDefault(i.B, i.B);
                if (i.C != null) x.C = map.GetValueOrDefault(i.C, i.C);
                if (x.Args is { } a) for (int j = 0; j < a.Length; j++) a[j] = map.GetValueOrDefault(a[j], a[j]);
                map[i] = m.Add(x);
            }
            next.Clear();
            foreach (Inst i in phis) next[i] = map.GetValueOrDefault(i.Args![back], i.Args[back]);
            if (k == times - 1) break;
            foreach (var (i, x) in next) map[i] = x;
        }
        for (int k = 0; k < phis.Count; k++) m.Insts[k].Args![1] = next[phis[k]];
        m.Preds = [pre, m];
        Inst again = m.Add(new Inst(op, Ty.I32) { A = map[v], B = lim });
        m.Add(new Inst(Op.CondBr, Ty.None) { A = again, Targets = [m, more] });
        more.Preds = [m];
        Block exit = t.Targets[0] == h ? t.Targets[1] : t.Targets[0];
        more.Add(new Inst(Op.CondBr, Ty.None) { A = map[c], Targets = t.Targets[0] == h ? [join, exit] : [exit, join] });
        AddPred(exit, h, more, map);
        join.Preds = [pre, more];
        foreach (Inst i in phis)
        {
            Inst x = join.Add(new Inst(Op.Phi, i.Ty) { Args = [i.Args![1 - back], next[i]] });
            i.Args[1 - back] = x;
        }
        join.Add(new Inst(Op.Br, Ty.None) { Targets = [h] });
        h.Preds[1 - back] = join;
        return true;
    }
}
