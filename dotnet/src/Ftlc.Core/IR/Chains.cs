namespace Ftlc.IR;

/// <summary>One value compared with several constants that lead to the same place: one test of a set of bits.</summary>
public static class Chains
{
    public static bool Run(Function f)
    {
        bool any = false;
        foreach (Block b in f.Blocks)
        {
            if (b.Insts.Count == 0) continue;
            if (b.Term.Op == Op.Switch) any |= Switch(b); else if (b.Term.Op == Op.CondBr) any |= Equal(f, b);
        }
        if (!any) return false;
        f.Rebuild();
        f.ResolveAll();
        return true;
    }

    /// <summary>A switch with only two ways out.</summary>
    private static bool Switch(Block b)
    {
        Inst t = b.Term;
        Block other = t.Targets![0];
        Block? one = null;
        long lo = long.MaxValue, hi = long.MinValue;
        foreach (Block x in t.Targets) if (x != other) { if (one != null && x != one) return false; one = x; }
        if (one == null) return false;
        for (int k = 0; k < t.Cases!.Length; k += 2)
        {
            if (t.Targets[k / 2 + 1] == other) continue;
            if (t.Cases[k + 1] < t.Cases[k]) return false;
            lo = Math.Min(lo, t.Cases[k]);
            hi = Math.Max(hi, t.Cases[k + 1]);
        }
        if (hi < lo || unchecked((ulong)(hi - lo)) > 63) return false;
        ulong set = 0;
        for (int k = 0; k < t.Cases.Length; k += 2)
            if (t.Targets[k / 2 + 1] != other) for (long v = t.Cases[k] - lo; v <= t.Cases[k + 1] - lo; v++) set |= 1ul << (int)v;
        if (System.Numerics.BitOperations.PopCount(set) < 3) return false;
        b.Insts.RemoveAt(b.Insts.Count - 1);
        Inst c = Member(b, t.A!, lo, hi, set);
        b.Add(new Inst(Op.CondBr, Ty.None) { A = c, Targets = [one, other] });
        return true;
    }

    private static Inst Member(Block b, Inst x, long lo, long hi, ulong set)
    {
        Ty t = x.Ty;
        Inst K(Ty ty, long v) => b.Add(new Inst(Op.Const, ty) { Imm = ty == Ty.I32 ? (int)v : v });
        Inst at = lo == 0 ? x : b.Add(new Inst(Op.Sub, t) { A = x, B = K(t, lo) });
        Inst inside = b.Add(new Inst(Op.Ule, Ty.I32) { A = at, B = K(t, hi - lo) });
        ulong all = hi - lo == 63 ? ulong.MaxValue : (1ul << (int)(hi - lo + 1)) - 1;
        if (set == all) return inside;
        bool wide = hi - lo > 31;
        Inst n = t == Ty.I64 ? b.Add(new Inst(Op.Trunc, Ty.I32) { A = at }) : at;
        Inst bit = b.Add(new Inst(Op.Shr, wide ? Ty.I64 : Ty.I32) { A = K(wide ? Ty.I64 : Ty.I32, (long)set), B = b.Add(new Inst(Op.And, Ty.I32) { A = n, B = K(Ty.I32, wide ? 63 : 31) }) });
        if (wide) bit = b.Add(new Inst(Op.Trunc, Ty.I32) { A = bit });
        return b.Add(new Inst(Op.And, Ty.I32) { A = bit, B = inside });
    }

    /// <summary>x == a || x == b || ...: blocks with nothing but the compare, one after the other.</summary>
    private static bool Equal(Function f, Block b)
    {
        if (!Test(b, out Inst x, out long c, out Block hit, out Block next)) return false;
        // Only from the first of them.
        if (b.Preds is [var before] && Bare(b) && Test(before, out Inst x0, out _, out Block hit0, out Block next0) && x0 == x && hit0 == hit && next0 == b) return false;
        long lo = c, hi = c;
        ulong set = 0;
        var values = new List<long> { c };
        Block last = b;
        List<Block>? passed = null;
        while (values.Count < 64 && next.Preds.Count == 1 && next != b && Bare(next) && Test(next, out Inst y, out long d, out Block hit2, out Block n2) && y == x && hit2 == hit)
        {
            if (Math.Max(hi, d) - Math.Min(lo, d) is < 0 or > 63 || !Same(hit, b, next)) break;
            (lo, hi) = (Math.Min(lo, d), Math.Max(hi, d));
            values.Add(d);
            (passed ??= []).Add(next);
            last = next;
            next = n2;
        }
        if (values.Count < 3) return false;
        foreach (long v in values) set |= 1ul << (int)(v - lo);
        // The phis where it goes on see the first block now.
        if (next.Preds.Contains(b)) return false;
        next.Preds.Add(b);
        int at = next.Preds.IndexOf(last);
        foreach (Inst p in next.Insts) { if (p.Op != Op.Phi) break; p.Args = [.. p.Args!, p.Args![at]]; }
        b.Insts.RemoveAt(b.Insts.Count - 1);
        // The compares may have other users further on.
        foreach (Block q in passed!)
        {
            for (int k = 0; k < q.Insts.Count - 1; k++) b.Add(q.Insts[k]);
            q.Insts.RemoveRange(0, q.Insts.Count - 1);
        }
        Inst m = Member(b, x, lo, hi, set);
        b.Add(new Inst(Op.CondBr, Ty.None) { A = m, Targets = [hit, next] });
        return true;
    }

    private static bool Same(Block to, Block a, Block b)
    {
        int x = to.Preds.IndexOf(a), y = to.Preds.IndexOf(b);
        foreach (Inst p in to.Insts) { if (p.Op != Op.Phi) break; if (p.Args![x] != p.Args[y]) return false; }
        return true;
    }

    private static bool Bare(Block b)
    {
        foreach (Inst i in b.Insts) if (!i.IsTerm && i.Op != Op.Const && i != b.Term.A) return false;
        return true;
    }

    private static bool Test(Block b, out Inst x, out long c, out Block hit, out Block next)
    {
        (x, c, hit, next) = (null!, 0, null!, null!);
        if (b.Term is not { Op: Op.CondBr, A: { Op: Op.Eq or Op.Ne, B.IsConst: true } t } j || j.Targets![0] == j.Targets[1]) return false;
        (x, c) = (t.A!, t.B.Imm);
        (hit, next) = t.Op == Op.Eq ? (j.Targets[0], j.Targets[1]) : (j.Targets[1], j.Targets[0]);
        return true;
    }
}
