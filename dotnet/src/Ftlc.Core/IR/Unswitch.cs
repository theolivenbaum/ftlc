namespace Ftlc.IR;

/// <summary>A branch in a loop that goes the same way every time: two loops, and the branch in front of them.</summary>
public static class Unswitch
{
    private const int MaxSize = 60, MaxGrowth = 240;

    public static bool Run(Function f)
    {
        if (f.NoPromote || f.HasLabels) return false;
        bool any = false;
        for (int grown = 0, round = 0; round < 6; round++)
        {
            LoopPasses.Preheaders(f);
            bool some = false;
            foreach (Loop l in f.Loops)
            {
                if (l.HasInner || l.Preheader is not { } pre || l.Body.Count > 24) continue;
                Inst? at = null;
                foreach (Block b in l.Body)
                    // (Not one that leaves the loop: that costs little, and is what unrolling looks for.)
                    if (b.Term is { Op: Op.CondBr } t && !t.A!.IsConst && !l.Has(t.A.Block) && t.Targets![0] != t.Targets[1] && l.Has(t.Targets[0]) && l.Has(t.Targets[1])) { at = t; break; }
                if (at == null) continue;
                int size = Unroll.Size(l);
                if (size > MaxSize || grown + size > MaxGrowth) continue;
                grown += size;
                Unroll.Close(f, l);
                Double(f, l, pre, at);
                f.Rebuild();
                f.ResolveAll();
                Promote.Run(f);
                Simplify.Run(f);
                Passes.Cfg(f);
                some = any = true;
                break;
            }
            if (!some) break;
        }
        return any;
    }

    private static void Double(Function f, Loop l, Block pre, Inst at)
    {
        var map = new Dictionary<Inst, Inst>();
        var to = new Dictionary<Block, Block>();
        foreach (Block b in l.Body) to[b] = f.NewBlock();
        foreach (Block b in l.Body) foreach (Inst i in b.Insts) map[i] = to[b].Add(i.Clone());
        foreach (Block b in l.Body)
        {
            Block c = to[b];
            foreach (Inst i in c.Insts)
            {
                if (i.A != null) i.A = map.GetValueOrDefault(i.A, i.A);
                if (i.B != null) i.B = map.GetValueOrDefault(i.B, i.B);
                if (i.C != null) i.C = map.GetValueOrDefault(i.C, i.C);
                if (i.Args is { } a) for (int k = 0; k < a.Length; k++) a[k] = map.GetValueOrDefault(a[k], a[k]);
            }
            foreach (Block p in b.Preds) c.Preds.Add(to.GetValueOrDefault(p, p));
            Block[]? t = c.Term.Targets;
            for (int k = 0; k < t?.Length; k++)
                if (to.TryGetValue(t[k], out Block? n)) t[k] = n;
                else Unroll.AddPred(t[k], b, c, map);
        }
        Inst cond = at.A!, twin = map[at];
        pre.Insts.RemoveAt(pre.Insts.Count - 1);
        pre.Add(new Inst(Op.CondBr, Ty.None) { A = cond, Targets = [l.Head, to[l.Head]] });
        (at.Op, at.A, at.Targets) = (Op.Br, null, [at.Targets![0]]);
        (twin.Op, twin.A, twin.Targets) = (Op.Br, null, [twin.Targets![1]]);
    }
}
