using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>Values that live in more than one place: copies (<see cref="Op.Copy"/>) that the allocator can place on their own.
/// A copy that finds no register shares the slot of what it copies.</summary>
public static class Split
{
    private const int MaxValues = 300;

    /// <summary>Values without a register get one in the loops that read them, and in blocks that read them several times.
    /// True if there is anything new to allocate.</summary>
    public static bool Reload(Function f, Folding fold, RegAlloc ra)
    {
        if (f.NoPromote) return false;
        List<Inst>? spilled = null;
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Ty is not (Ty.None or >= Ty.V128) && (i.Uses > 1 || Frame(i)) && !Folding.Remat(i) && !fold.IsFolded(i) && ra.Of[i.Num] is { Slot: >= 0 }) (spilled ??= []).Add(i);
        if (spilled == null || spilled.Count > MaxValues) return false;
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) i.Mark = false;
        foreach (Inst v in spilled) v.Mark = true;
        var uses = new Dictionary<Inst, List<(Block B, Inst User)>>();
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op == Op.Phi)
                {
                    for (int k = 0; k < i.Args!.Length; k++) if (i.Args[k].Mark) Use(i.Args[k], b.Preds[k], i);
                    continue;
                }
                if (i.A is { Mark: true }) Use(i.A, b, i);
                if (i.B is { Mark: true } && i.B != i.A) Use(i.B, b, i);
                if (i.C is { Mark: true } && i.C != i.A && i.C != i.B) Use(i.C, b, i);
                if (i.Args != null)
                    for (int k = 0; k < i.Args.Length; k++) if (i.Args[k].Mark && Array.IndexOf(i.Args, i.Args[k]) == k) Use(i.Args[k], b, i);
            }
        void Use(Inst v, Block b, Inst user)
        {
            if (!uses.TryGetValue(v, out var l)) uses[v] = l = [];
            l.Add((b, user));
        }

        bool any = false;
        foreach (Inst v in spilled)
        {
            if (!uses.TryGetValue(v, out var at)) continue;
            if (Frame(v))
            {
                // A place in the frame: made again where it is used, rather than kept.
                Inst? again = null;
                Block? last = null;
                foreach (var (b, u) in at)
                {
                    bool phi = u.Op == Op.Phi;
                    if (b == v.Block) continue;
                    if (phi || last != b || again == null)
                    {
                        Inst c = v.Clone();
                        c.Block = b;
                        b.Insts.Insert(phi ? b.Insts.Count - 1 : b.Insts.IndexOf(u), c);
                        if (phi) { Replace(u, v, c, b); any = true; continue; }
                        (again, last) = (c, b);
                    }
                    Replace(u, v, again, b);
                    any = true;
                }
                continue;
            }
            // Loops, from the outside in: each copies what the one around it has.
            foreach (Loop l in f.Loops)
            {
                if (l.Has(v.Block) || l.Preheader is not { } pre) continue;
                int n = 0;
                foreach (var (b, _) in at) if (l.Has(b)) n++;
                if (n == 0) continue;
                Inst from = v;
                foreach (var (b, u) in at) if (l.Has(b)) { from = Now(u, v, b); break; }
                var c = new Inst(Op.Copy, v.Ty) { A = from, Block = pre, Fwd = null };
                pre.Insts.Insert(pre.Insts.Count - 1, c);
                foreach (var (b, u) in at) if (l.Has(b)) Replace(u, from, c, b);
                any = true;
            }
            // Blocks.
            for (int k = 0; k < at.Count;)
            {
                Block b = at[k].B;
                int e = k + 1;
                while (e < at.Count && at[e].B == b) e++;
                int plain = 0;
                Inst? first = null;
                for (int m = k; m < e; m++) if (at[m].User.Op != Op.Phi) { plain++; first ??= at[m].User; }
                if (plain > 1 && Now(first!, v, b) == v)
                {
                    int to = b.Insts.IndexOf(first!);
                    // What is folded into a later instruction reads its operands there; that is no earlier.
                    var c = new Inst(Op.Copy, v.Ty) { A = v, Block = b };
                    b.Insts.Insert(to, c);
                    for (int m = k; m < e; m++) if (at[m].User.Op != Op.Phi) Replace(at[m].User, v, c, b);
                    any = true;
                }
                k = e;
            }
        }
        return any;
    }

    private static bool Frame(Inst i) => i.Op == Op.Add && i.A!.Op == Op.Alloca && i.B!.IsConst;

    /// <summary>What a user reads now where it read <paramref name="v"/> at first.</summary>
    private static Inst Now(Inst u, Inst v, Block b)
    {
        static bool From(Inst? x, Inst v) { while (x is { Op: Op.Copy } && x != v) x = x.A; return x == v; }
        if (u.Op == Op.Phi) return u.Args![u.Block.Preds.IndexOf(b)];
        if (From(u.A, v)) return u.A!;
        if (From(u.B, v)) return u.B!;
        if (From(u.C, v)) return u.C!;
        foreach (Inst x in u.Args ?? []) if (From(x, v)) return x;
        return v;
    }

    private static void Replace(Inst u, Inst old, Inst now, Block b)
    {
        if (u.Op == Op.Phi) { int k = u.Block.Preds.IndexOf(b); if (u.Args![k] == old) u.Args[k] = now; return; }
        if (u.A == old) u.A = now;
        if (u.B == old) u.B = now;
        if (u.C == old) u.C = now;
        if (u.Args is { } a) for (int k = 0; k < a.Length; k++) if (a[k] == old) a[k] = now;
    }

    // ---- the frame, only where it is needed ----

    /// <summary>A function that often returns at once, after a few tests, needs no frame there. Gives the ways out their own
    /// returns, and what is left copies of the values from before. Returns the block where the rest starts; null: no such thing.</summary>
    public static Block? EarlyExit(Function f)
    {
        if (f.NoPromote || f.HasLabels) return null;
        bool calls = false;
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) calls |= i.Op == Op.Call;
        if (!calls) return null;
        List<Block>? before = null;
        Block at = f.Entry, main = at;
        for (int n = 0; n < 4 && Light(at, 12); n++)
        {
            if (at.Term is { Op: Op.Br, Targets: [{ Preds.Count: 1 } only] } && at != f.Entry) { (before ??= []).Add(at); at = only; continue; }
            if (at.Term is not { Op: Op.CondBr, Targets: [var t, var e] } || t == e) break;
            Block? exit = Returns(t) ? t : Returns(e) ? e : null;
            if (exit == null) break;
            Block rest = exit == t ? e : t;
            if (rest.Preds.Count != 1 || rest.LoopHead == rest || exit.Preds.Count != 1) break;
            Inline(exit);
            (before ??= []).Add(at);
            before.Add(exit);
            main = at = rest;
        }
        if (main == f.Entry) return null;
        while (before!.Contains(main)) main = main.Term.Targets![0];
        // The rest reads copies.
        f.Rebuild();
        f.Dominators();
        Dictionary<Inst, Inst>? map = null;
        foreach (Block b in f.Blocks) if (!before.Contains(b) && !main.Dominates(b)) return null;
        foreach (Block b in f.Blocks)
        {
            if (before.Contains(b)) continue;
            foreach (Inst i in b.Insts)
            {
                if (i.A != null) i.A = Of(i.A);
                if (i.B != null) i.B = Of(i.B);
                if (i.C != null) i.C = Of(i.C);
                if (i.Args is { } a) for (int k = 0; k < a.Length; k++) a[k] = Of(a[k]);
            }
        }
        if (map != null) main.Insts.InsertRange(0, map.Values);
        return main;

        Inst Of(Inst v)
        {
            if (!before!.Contains(v.Block) || v.Op is Op.Alloca || v.Ty >= Ty.V128) return v;
            if ((map ??= []).TryGetValue(v, out Inst? c)) return c;
            // A constant may get a register too, which must not be set before the frame has saved it.
            if (Folding.Remat(v)) { c = v.Clone(); c.Block = main; return map[v] = c; }
            return map[v] = new Inst(Op.Copy, v.Ty) { A = v, Block = main };
        }
    }

    private static bool Light(Block b, int most)
    {
        if (b.Insts.Count > most + 8) return false;
        int n = 0;
        foreach (Inst i in b.Insts)
        {
            if (i.Op is Op.Call or Op.Alloca or Op.Syscall or Op.AsmOp or Op.MemCopy or Op.MemZero or Op.IndirectBr || i.IsVec) return false;
            if (!Folding.Remat(i) && i.Op != Op.Arg) n++;
        }
        return n <= most;
    }

    /// <summary>A small block that returns, or goes on to one that does.</summary>
    private static bool Returns(Block b) => Light(b, 4) && (b.Term.Op == Op.Ret || b.Term is { Op: Op.Br, Targets: [var r] } && r.Term.Op == Op.Ret && Light(r, 2));

    private static void Inline(Block b)
    {
        if (b.Term.Op != Op.Br) return;
        Block r = b.Term.Targets![0];
        int at = r.Preds.IndexOf(b);
        b.Insts.RemoveAt(b.Insts.Count - 1);
        var map = new Dictionary<Inst, Inst>();
        foreach (Inst i in r.Insts)
        {
            if (i.Op == Op.Phi) { map[i] = i.Args![at]; continue; }
            Inst c = map[i] = b.Add(i.Clone());
            if (i.A != null) c.A = map.GetValueOrDefault(i.A, i.A);
            if (i.B != null) c.B = map.GetValueOrDefault(i.B, i.B);
            if (i.C != null) c.C = map.GetValueOrDefault(i.C, i.C);
        }
        // (Rebuild drops the operands of the phis.)
    }
}
