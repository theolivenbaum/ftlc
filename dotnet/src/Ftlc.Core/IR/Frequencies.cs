namespace Ftlc.IR;

/// <summary>How often each block runs, for one call of the function: a guess from its shape, or what a profile says.</summary>
public static class Frequencies
{
    private const double Rounds = 8, Cold = 1.0 / 512, Least = 1e-6, Most = 1 << 24;

    /// <summary>Sets <see cref="Block.Freq"/>. After <see cref="Function.Dominators"/>.</summary>
    public static void Find(Function f)
    {
        // Marked: those from which the function returns.
        var work = new Stack<Block>();
        foreach (Block b in f.Blocks) { b.Freq = 0; if (b.Mark = b.Term.Op == Op.Ret) work.Push(b); }
        while (work.TryPop(out Block? b)) foreach (Block p in b.Preds) if (!p.Mark) { p.Mark = true; work.Push(p); }
        bool any = f.Entry.Mark;
        f.Entry.Freq = 1;
        foreach (Block b in f.Blocks)
        {
            double at = b.Freq;
            if (b.Loop?.Head == b) at *= Rounds;
            b.Freq = at = Math.Clamp(at, Least, Most);
            ReadOnlySpan<Block> to = b.Succs;
            if (to.Length == 0) continue;
            double all = 0;
            foreach (Block s in to) all += Share(b, s, any);
            foreach (Block s in to) if (s.Order > b.Order) s.Freq += at * Share(b, s, any) / all;
        }
        if (f.Profiled && f.Entry.Count > 0) foreach (Block b in f.Blocks) if (b.Count >= 0) b.Freq = Math.Clamp((double)b.Count / f.Entry.Count, Least, Most);
    }

    private static double Share(Block b, Block s, bool any)
    {
        if (any && !s.Mark) return Cold;
        // Out of a loop, once in all its rounds.
        if (b.Loop is { } l && !l.Has(s)) return 1 / (Rounds - 1);
        return 1;
    }
}
