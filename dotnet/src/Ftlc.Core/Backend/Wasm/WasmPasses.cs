using Ftlc.IR;

namespace Ftlc.Backend.Wasm;

/// <summary>What WebAssembly needs of the IR: operations it has, one entry for every loop, and calls of setjmp that end
/// their blocks.</summary>
public static class WasmPasses
{
    /// <summary>AsmOp numbers of our own: where a longjmp wants to go on (0: a plain start), and its value.</summary>
    public const int JumpState = 200, JumpValue = 201;

    public static void Prepare(Function f)
    {
        Legalize(f); Verify(f, "wasm operations");
        if (f.TailCalls) { ReturnEarly(f); Verify(f, "early returns"); }
        Passes.Switches(f); Verify(f, "switches");
        ComputedGoto(f); Verify(f, "computed goto");
        // From here on uses may lie behind a longjmp, which the verifier does not know of: such values have their own locals.
        bool jumps = SetjmpStates(f);
        SingleEntries(f); if (!jumps) Verify(f, "loop entries");
        Passes.SplitCriticalEdges(f); if (!jumps) Verify(f, "critical edges");
        f.Dominators();
    }

    private static void Verify(Function f, string after) { if (Verifier.Enabled) Verifier.Check(f, after); }

    public static bool IsSetjmp(Inst i) => i is { Op: Op.Call, Fn: { Runtime: true, Name: "setjmp" or "sigsetjmp" or "_setjmp" } };

    // ---- operations ----

    private static void Legalize(Function f)
    {
        foreach (Block b in f.Blocks)
        {
            if (!b.Insts.Exists(i => i.Op is Op.MulHU or Op.MulHS or Op.Bswap or Op.FMin or Op.FMax)) continue;
            List<Inst> old = b.Insts;
            b.Insts = new List<Inst>(old.Count + 32);
            Inst New(Op op, Ty ty, Inst x, Inst? y = null, Inst? z = null) => b.Add(new Inst(op, ty) { A = x, B = y, C = z });
            Inst K(Ty ty, long v) => b.Add(new Inst(Op.Const, ty) { Imm = v });
            Inst Shr(Inst x, int n) => New(Op.Shr, x.Ty, x, K(Ty.I32, n));
            foreach (Inst i in old)
            {
                switch (i.Op)
                {
                    case Op.MulHU or Op.MulHS:
                    {
                        // Four products of 32-bit halves.
                        Inst x = i.A!, y = i.B!, mask = K(Ty.I64, uint.MaxValue);
                        Inst x0 = New(Op.And, Ty.I64, x, mask), x1 = Shr(x, 32), y0 = New(Op.And, Ty.I64, y, mask), y1 = Shr(y, 32);
                        Inst u = New(Op.Add, Ty.I64, New(Op.Mul, Ty.I64, x1, y0), Shr(New(Op.Mul, Ty.I64, x0, y0), 32));
                        Inst v = New(Op.Add, Ty.I64, New(Op.Mul, Ty.I64, x0, y1), New(Op.And, Ty.I64, u, mask));
                        Inst hi = New(Op.Add, Ty.I64, New(Op.Mul, Ty.I64, x1, y1), Shr(u, 32));
                        if (i.Op == Op.MulHU) { Become(i, Op.Add, hi, Shr(v, 32)); break; }
                        hi = New(Op.Add, Ty.I64, hi, Shr(v, 32));
                        hi = New(Op.Sub, Ty.I64, hi, New(Op.And, Ty.I64, New(Op.Sar, Ty.I64, x, K(Ty.I32, 63)), y));
                        Become(i, Op.Sub, hi, New(Op.And, Ty.I64, New(Op.Sar, Ty.I64, y, K(Ty.I32, 63)), x));
                        break;
                    }
                    case Op.Bswap:
                    {
                        Inst x = i.A!;
                        Ty t = i.Ty;
                        Inst Swap(Inst v, int n, long m) =>
                            New(Op.Or, t, New(Op.And, t, Shr(v, n), K(t, m)), New(Op.Shl, t, New(Op.And, t, v, K(t, m)), K(Ty.I32, n)));
                        if (t == Ty.I64) x = Swap(Swap(x, 8, 0x00FF00FF00FF00FF), 16, 0x0000FFFF0000FFFF);
                        else x = Swap(x, 8, 0x00FF00FF);
                        Become(i, Op.Rotl, x, K(Ty.I32, t == Ty.I64 ? 32 : 16));
                        break;
                    }
                    case Op.FMin or Op.FMax:
                    {
                        // As the x86-64 instructions: the second operand when either is not a number.
                        Inst x = i.A!, y = i.B!;
                        Inst less = i.Op == Op.FMin ? New(Op.FLt, Ty.I32, x, y) : New(Op.FLt, Ty.I32, y, x);
                        Become(i, Op.Select, less, x);
                        i.C = y;
                        break;
                    }
                }
                b.Add(i);
            }
        }

        static void Become(Inst i, Op op, Inst a, Inst b) => (i.Op, i.A, i.B) = (op, a, b);
    }

    // ---- control flow ----

    /// <summary>A jump to nothing but a return is a return: then a call before it can be a tail call.</summary>
    private static void ReturnEarly(Function f)
    {
        bool any = false;
        for (bool changed = true; changed; any |= changed)
        {
            changed = false;
            foreach (Block b in f.Blocks)
            {
                if (b.Insts is not ([{ Op: Op.Ret, A: null }] or [{ Op: Op.Phi }, { Op: Op.Ret }]) || (b.Insts.Count == 2 && b.Term.A != b.Insts[0])) continue;
                for (int k = b.Preds.Count - 1; k >= 0; k--)
                {
                    Block p = b.Preds[k];
                    if (p.Term.Op != Op.Br) continue;
                    p.Insts.RemoveAt(p.Insts.Count - 1);
                    p.Add(new Inst(Op.Ret, Ty.None) { A = b.Insts[0].Args?[k] });
                    b.Preds.RemoveAt(k);
                    if (b.Insts[0].Args is { } a) b.Insts[0].Args = [.. a.Where((_, j) => j != k)];
                    changed = true;
                }
            }
        }
        if (any) f.Rebuild();
    }

    /// <summary>Leads edges through one new block that jumps on by a number; phis of the targets move there. An operand
    /// that an edge does not give a value for is a constant with <see cref="Undefined"/>.</summary>
    private static Block Funnel(Function f, List<(Block From, Block To)> edges, List<Block> made)
    {
        Block d = f.NewBlock();
        var entries = new List<Block>();
        var state = d.Add(new Inst(Op.Phi, Ty.I32) { Args = new Inst[edges.Count] });
        var at = new List<Block>();
        for (int k = 0; k < edges.Count; k++)
        {
            var (from, to) = edges[k];
            int e = entries.IndexOf(to);
            if (e < 0) { e = entries.Count; entries.Add(to); }
            Block x = f.NewBlock();
            made.Add(x);
            at.Add(x);
            state.Args![k] = x.Add(new Inst(Op.Const, Ty.I32) { Imm = e });
            x.Preds = [from];
        }
        foreach (Block e in entries)
        {
            foreach (Inst p in e.Insts.TakeWhile(i => i.Op == Op.Phi).ToArray())
            {
                var q = d.Add(new Inst(Op.Phi, p.Ty) { Args = new Inst[edges.Count] });
                for (int k = 0; k < edges.Count; k++)
                    q.Args![k] = edges[k].To == e ? p.Args![e.Preds.IndexOf(edges[k].From)] : at[k].Add(Undefined(p.Ty));
                p.Fwd = q;
                e.Insts.Remove(p);
            }
        }
        for (int k = 0; k < edges.Count; k++)
        {
            var (from, to) = edges[k];
            Block[] t = from.Term.Targets!;
            for (int j = 0; j < t.Length; j++) if (t[j] == to) t[j] = at[k];
            at[k].Add(new Inst(Op.Br, Ty.None) { Targets = [d] });
        }
        d.Preds = at;
        foreach (Block e in entries) e.Preds = [d];
        d.Add(new Inst(Op.JumpTable, Ty.None) { A = state, Targets = [.. entries] });
        return d;
    }

    private static Inst Undefined(Ty t) => new(t is Ty.F32 or Ty.F64 ? Op.FConst : Op.Const, t) { Align = -1 };
    public static bool IsUndefined(Inst i) => i.Op is Op.Const or Op.FConst && i.Align < 0;

    /// <summary>The address of a label is its number, from 1; all jumps to one meet in one table.</summary>
    private static void ComputedGoto(Function f)
    {
        var from = f.Blocks.FindAll(b => b.Term.Op == Op.IndirectBr);
        if (from.Count == 0) return;
        Block d = from[0];
        if (from.Count > 1)
        {
            // One place that jumps; every label's phis become phis there.
            d = f.NewBlock();
            Inst to = d.Add(new Inst(Op.Phi, Ty.I64) { Args = [.. from.Select(b => b.Term.A!)] });
            foreach (Block e in f.LabelBlocks.OfType<Block>().Distinct())
            {
                foreach (Inst p in e.Insts)
                {
                    if (p.Op != Op.Phi) break;
                    Inst q = d.Add(new Inst(Op.Phi, p.Ty) { Args = [.. from.Select(b => p.Args![e.Preds.IndexOf(b)])] });
                    p.Args = [.. p.Args!.Where((_, k) => !from.Contains(e.Preds[k])), q];
                }
                e.Preds = [.. e.Preds.Where(p => !from.Contains(p)), d];
            }
            d.Preds = [.. from];
            d.Add(new Inst(Op.IndirectBr, Ty.None) { A = to });
            foreach (Block b in from)
            {
                b.Insts.RemoveAt(b.Insts.Count - 1);
                b.Add(new Inst(Op.Br, Ty.None) { Targets = [d] });
            }
        }
        Inst jump = d.Term;
        d.Insts.RemoveAt(d.Insts.Count - 1);
        Block? none = null;
        Inst one = d.Add(new Inst(Op.Const, Ty.I64) { Imm = 1 }), index = d.Add(new Inst(Op.Sub, Ty.I64) { A = jump.A, B = one });
        d.Add(new Inst(Op.JumpTable, Ty.None) { A = index, Targets = [.. f.LabelBlocks.Select(b => b ?? None())] });
        f.Rebuild();

        Block None()
        {
            if (none != null) return none;
            none = f.NewBlock();
            none.Add(new Inst(Op.Unreachable, Ty.None));
            none.Preds = [d];
            return none;
        }
    }

    /// <summary>A longjmp starts the function's code again, in a loop around it, with a number that says after which call
    /// of setjmp to go on.</summary>
    private static bool SetjmpStates(Function f)
    {
        var after = new List<Block>();
        Block first = f.Entry;
        for (int n = 0; n < f.Blocks.Count; n++)
        {
            Block b = f.Blocks[n];
            int at = b.Insts.FindIndex(IsSetjmp);
            if (at < 0) continue;
            Inst call = b.Insts[at];
            Block next = f.NewBlock();      // visited later: it may have more calls
            Inst result = next.Add(new Inst(Op.Phi, Ty.I32));
            foreach (Inst i in b.Insts.Skip(at + 1)) next.Add(i);
            b.Insts.RemoveRange(at + 1, b.Insts.Count - at - 1);
            foreach (Block s in next.Succs)
                for (int k = 0; k < s.Preds.Count; k++) if (s.Preds[k] == b) s.Preds[k] = next;
            call.Fwd = result;
            call.Imm = after.Count + 1;
            next.Preds = [b];
            after.Add(next);
            b.Add(new Inst(Op.Br, Ty.None) { Targets = [next] });
        }
        if (after.Count == 0) return false;
        f.ResolveAll();
        Block start = f.NewBlock();
        f.Blocks.RemoveAt(f.Blocks.Count - 1);
        f.Blocks.Insert(0, start);
        // Arguments and locals belong to every way in.
        foreach (Inst i in first.Insts) if (i.Op is Op.Arg or Op.Alloca) start.Add(i);
        first.Insts.RemoveAll(i => i.Op is Op.Arg or Op.Alloca);
        Inst zero = start.Add(new Inst(Op.Const, Ty.I32));
        Inst state = start.Add(new Inst(Op.AsmOp, Ty.I32) { Imm = JumpState }), value = start.Add(new Inst(Op.AsmOp, Ty.I32) { Imm = JumpValue });
        foreach (Block c in after)
        {
            c.Insts[0].Args = [zero, value];
            c.Preds.Add(start);
        }
        start.Add(new Inst(Op.JumpTable, Ty.None) { A = state, Targets = [first, .. after] });
        first.Preds.Add(start);
        f.Rebuild();
        return true;
    }

    /// <summary>Gives every cycle one entry: a cycle with more gets a block that all of them pass, which jumps on by number.
    /// Values keep dominating their uses: whatever dominated a use before dominated all entries, or lies behind them.</summary>
    private static void SingleEntries(Function f)
    {
        f.Rebuild();
        if (f.Entry.Preds.Count > 0) throw new InvalidOperationException($"{f.Name}: a jump to the entry block");
        f.Dominators();
        bool reducible = true;
        foreach (Block b in f.Blocks) foreach (Block s in b.Succs) reducible &= s.Order > b.Order || s.Dominates(b);
        if (reducible) return;
        var regions = new Stack<List<Block>>();
        regions.Push([.. f.Blocks]);
        while (regions.TryPop(out List<Block>? region))
            foreach (List<Block> c in Cycles(region, f.NextBlock))
            {
                var inside = c.ToHashSet();
                List<Block> entries = c.FindAll(b => b.Preds.Exists(p => !inside.Contains(p)));
                if (entries.Count == 1) c.Remove(entries[0]);
                else
                {
                    var made = new List<Block>();
                    Funnel(f, [.. entries.SelectMany(e => e.Preds.Select(p => (p, e)))], made);
                    // The blocks on edges from outside are in no cycle: they do no harm here.
                    c.AddRange(made);
                }
                if (c.Count > 0) regions.Push(c);
            }
        f.ResolveAll();
        f.Rebuild();
    }

    /// <summary>Tarjan's strongly connected components, those with a cycle, looking only at the given blocks.</summary>
    private static List<List<Block>> Cycles(List<Block> nodes, int ids)
    {
        var index = new int[ids];       // 0: not among them; -1: not seen
        var low = new int[ids];
        var on = new bool[ids];
        foreach (Block b in nodes) index[b.Id] = -1;
        var found = new List<List<Block>>();
        var stack = new List<Block>();
        var calls = new Stack<(Block B, int Next)>();
        int clock = 0;
        foreach (Block root in nodes)
        {
            if (index[root.Id] != -1) continue;
            Enter(root);
            while (calls.TryPop(out var c))
            {
                ReadOnlySpan<Block> s = c.B.Succs;
                if (c.Next < s.Length)
                {
                    calls.Push((c.B, c.Next + 1));
                    Block t = s[c.Next];
                    if (index[t.Id] == -1) Enter(t);
                    else if (index[t.Id] > 0 && on[t.Id]) low[c.B.Id] = Math.Min(low[c.B.Id], index[t.Id]);
                    continue;
                }
                if (calls.TryPeek(out var up)) low[up.B.Id] = Math.Min(low[up.B.Id], low[c.B.Id]);
                if (low[c.B.Id] != index[c.B.Id]) continue;
                int from = stack.LastIndexOf(c.B);
                List<Block> part = stack.GetRange(from, stack.Count - from);
                stack.RemoveRange(from, stack.Count - from);
                foreach (Block b in part) on[b.Id] = false;
                if (part.Count > 1 || c.B.Succs.Contains(c.B)) found.Add(part);
            }
        }
        return found;

        void Enter(Block b)
        {
            index[b.Id] = low[b.Id] = ++clock;
            on[b.Id] = true;
            stack.Add(b);
            calls.Push((b, 0));
        }
    }
}
