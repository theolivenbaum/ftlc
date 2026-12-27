namespace Ftlc.IR;

/// <summary>if (c) *p = x; else *p = y; stores once, after the two ways have met: then there is a select, and loops with such
/// stores can become vectors.</summary>
public static class SinkStores
{
    public static bool Run(Function f)
    {
        bool any = false;
        foreach (Block j in f.Blocks)
        {
            if (j.Preds.Count != 2 || j.Dominates(j.Preds[0]) || j.Dominates(j.Preds[1])) continue;
            for (int n = 0; n < 8; n++)
            {
                if (Last(j.Preds[0]) is not { } a || Last(j.Preds[1]) is not { } b) break;
                if (a.Mem != b.Mem || a.Imm != b.Imm || a.B!.Ty != b.B!.Ty || !Same(a.A!, b.A!, 0)) break;
                int at = j.Insts.FindIndex(i => i.Op != Op.Phi);
                Inst v = a.B;
                if (a.B != b.B)
                {
                    v = new Inst(Op.Phi, a.B.Ty) { Args = [a.B, b.B], Block = j };
                    j.Insts.Insert(at++, v);
                }
                Inst p = Clone(a.A!);
                j.Insts.Insert(at, new Inst(Op.Store, Ty.None) { A = p, B = v, Imm = a.Imm, Mem = a.Mem, Tag = a.Tag == b.Tag ? a.Tag : (byte)0, Block = j });
                a.Block.Insts.Remove(a);
                b.Block.Insts.Remove(b);
                any = true;

                // The address where the ways meet: what both sides computed on their own is computed again.
                Inst Clone(Inst x)
                {
                    if (x.Block.Dominates(j)) return x;
                    Inst c = x.Clone();
                    c.A = x.A == null ? null : Clone(x.A);
                    c.B = x.B == null ? null : Clone(x.B);
                    c.Block = j;
                    c.Nsw = false;
                    j.Insts.Insert(at++, c);
                    return c;
                }
            }
        }
        return any;
    }

    /// <summary>The store at the end of a way that leads only here, with nothing behind it that could notice.</summary>
    private static Inst? Last(Block b)
    {
        if (b.Term.Op != Op.Br) return null;
        for (int k = b.Insts.Count - 2; k >= 0; k--)
        {
            Inst i = b.Insts[k];
            if (i.Op == Op.Store) return i.Volatile ? null : i;
            if (!i.IsPure && i.Op != Op.Phi) return null;
        }
        return null;
    }

    private static bool Same(Inst a, Inst b, int depth)
    {
        if (a == b) return true;
        return depth < 6 && a.Op == b.Op && a.Ty == b.Ty && a.Imm == b.Imm && a.Sym == b.Sym && a.Mem == b.Mem && a.Fn == b.Fn && a.Bits == b.Bits && a.Op is not (Op.Phi or Op.Load or Op.Alloca or Op.Arg) && a.IsPure
            && a.C == null && b.C == null && (a.A == null ? b.A == null : b.A != null && Same(a.A, b.A, depth + 1)) && (a.B == null ? b.B == null : b.B != null && Same(a.B, b.B, depth + 1));
    }
}
