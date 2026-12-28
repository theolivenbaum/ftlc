namespace Ftlc.IR;

/// <summary>std::max(a, b) gives an address: of one variable or of another. Loads through it are done on each way instead,
/// where the address is known, so that the variables need none.</summary>
public static class Pointed
{
    public static bool Run(Function f)
    {
        List<(Inst Phi, int Loads)>? found = null;
        foreach (Block b in f.Blocks)
        {
            foreach (Inst p in b.Insts)
            {
                if (p.Op != Op.Phi) break;
                if (p.Ty == Ty.I64 && b.Preds.Count <= 4 && Array.Exists(p.Args!, a => IsLocal(a)) && Early(b, p) is > 0 and var n) (found ??= []).Add((p, n));
            }
        }
        if (found == null) return false;
        f.CountUses();
        bool any = false;
        foreach (var (p, n) in found)
        {
            if (p.Uses != n) continue;
            Block b = p.Block;
            if (b.Preds.Exists(x => x.Term.Op is not (Op.Br or Op.CondBr or Op.Switch) || Array.FindAll(x.Term.Targets!, t => t == b).Length != 1)) continue;
            // Each way gets a block of its own.
            for (int k = 0; k < b.Preds.Count; k++)
            {
                Block from = b.Preds[k];
                if (from.Term.Op == Op.Br) continue;
                Block e = f.NewBlock();
                e.Add(new Inst(Op.Br, Ty.None) { Targets = [b] });
                e.Preds = [from];
                from.Term.Targets![Array.IndexOf(from.Term.Targets, b)] = e;
                b.Preds[k] = e;
            }
            foreach (Inst l in b.Insts.FindAll(i => i.Op == Op.Load && i.A == p))
            {
                var args = new Inst[b.Preds.Count];
                for (int k = 0; k < args.Length; k++)
                {
                    Inst x = l.Clone();
                    x.A = p.Args![k];
                    x.Block = b.Preds[k];
                    x.Block.Insts.Insert(x.Block.Insts.Count - 1, x);
                    args[k] = x;
                }
                b.Insts.Insert(0, l.Fwd = new Inst(Op.Phi, l.Ty) { Args = args, Block = b });
                b.Insts.Remove(l);
            }
            any = true;
        }
        if (!any) return false;
        f.ResolveAll();
        f.Rebuild();
        return true;
    }

    private static bool IsLocal(Inst a)
    {
        while (a is { Op: Op.Add, B.IsConst: true }) a = a.A!;
        return a.Op == Op.Alloca;
    }

    /// <summary>The loads through an address at the start of a block, before anything that could write or not go on.</summary>
    private static int Early(Block b, Inst p)
    {
        int n = 0;
        foreach (Inst i in b.Insts)
        {
            if (i.WritesMemory || i.Volatile) break;
            if (i.Op == Op.Load && i.A == p) n++;
        }
        return n;
    }
}
