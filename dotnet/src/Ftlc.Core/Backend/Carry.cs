using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>Arithmetic on two words, for x86-64: both halves of a product next to each other, for one mul to make them, and
/// <see cref="Op.AddC"/> and <see cref="Op.SubC"/> right after the instruction whose carry they take.</summary>
public static class Carry
{
    /// <summary>The additions and subtractions (C of an AddC or SubC) that have to set the carry; null: none.</summary>
    public static HashSet<Inst>? Run(Function f)
    {
        HashSet<Inst>? set = null;
        bool counted = false;
        foreach (Block b in f.Blocks)
        {
            bool mul = false, carry = false;
            foreach (Inst i in b.Insts)
            {
                mul |= i.Op == Op.MulHU;
                carry |= i is { Op: Op.ZExt, A.Op: Op.Ult or Op.Ugt };
            }
            if (mul) Products(b);
            if (!carry) continue;
            if (!counted) { f.CountUses(); counted = true; }
            for (int at = 0; at < b.Insts.Count; at++)
                if (b.Insts[at] is { Op: Op.Add or Op.Sub, Ty: Ty.I64 } hi && Taken(b, hi) is { } lo) (set ??= []).Add(lo);
        }
        return set;
    }

    private static void Products(Block b)
    {
        for (int k = 0; k < b.Insts.Count; k++)
        {
            Inst h = b.Insts[k];
            if (h is not { Op: Op.MulHU, Ty: Ty.I64 }) continue;
            int at = b.Insts.FindIndex(l => l is { Op: Op.Mul, Ty: Ty.I64 } && (l.A == h.A && l.B == h.B || l.A == h.B && l.B == h.A));
            if (at < 0 || at == k + 1) continue;
            Inst low = b.Insts[at];
            // The later of the two goes to the earlier one: they need the same.
            if (at > k) { b.Insts.RemoveAt(at); b.Insts.Insert(k + 1, low); }
            else { b.Insts.RemoveAt(k); b.Insts.Insert(at, h); }
        }
    }

    private static bool Shifted(Inst? i) => i is { Op: Op.Shl, B.IsConst: true };

    private static Inst? Taken(Block b, Inst hi)
    {
        bool sub = hi.Op == Op.Sub;
        static bool IsCarry(Inst? z, Block b) => z is { Op: Op.ZExt, Uses: 1, A: { Op: Op.Ult or Op.Ugt, Uses: 1, A.Ty: Ty.I64 } c } && z.Block == b && c.Block == b;
        if (IsCarry(hi.A, b) && !sub && !IsCarry(hi.B, b)) (hi.A, hi.B) = (hi.B, hi.A);
        if (!IsCarry(hi.B, b)) return null;
        Inst test = hi.B!.A!, t = hi.A!;
        var (x, y) = test.Op == Op.Ult ? (test.A!, test.B!) : (test.B!, test.A!);      // x < y
        Inst? lo;
        if (sub) lo = b.Insts.Find(i => i.Op == Op.Sub && i.Ty == Ty.I64 && i.A == x && i.B == y);
        else lo = x.Op == Op.Add && x.Block == b && (x.A == y || x.B == y) ? x : null;
        // (A sum with a shifted value is an address computation, which sets no flags.)
        if (lo == null || Shifted(lo.A) || Shifted(lo.B)) return null;
        // t is itself a sum that nothing else needs: all in one.
        Inst? inner = t.Op == hi.Op && t.Uses == 1 && t.Block == b && t.Ty == Ty.I64 && t != lo ? t : null;
        Inst p = inner?.A ?? t, q = inner?.B ?? new Inst(Op.Const, Ty.I64) { Block = b };
        int from = b.Insts.IndexOf(lo), to = b.Insts.IndexOf(hi);
        if (from > to) return null;
        bool early = p == lo || q == lo;            // the sum has the low half itself in it
        if (!early)
            for (int k = from + 1; k < to && !early; k++) early = b.Insts[k] == p || b.Insts[k] == q;
        if (early)
        {
            // What is added is not there yet: then the low half comes later, if nobody asks for it before.
            if (p == lo || q == lo) return null;
            for (int k = from + 1; k < to; k++)
            {
                Inst u = b.Insts[k];
                if (u == test) continue;
                if (u.A == lo || u.B == lo || u.C == lo || u.Args != null && Array.IndexOf(u.Args, lo) >= 0) return null;
            }
        }
        b.Insts.Remove(test);
        b.Insts.Remove(hi.B);
        if (inner != null) b.Insts.Remove(inner);
        if (early) { b.Insts.Remove(lo); b.Insts.Insert(b.Insts.IndexOf(hi), lo); }
        else { b.Insts.Remove(hi); b.Insts.Insert(b.Insts.IndexOf(lo) + 1, hi); }
        if (inner == null) b.Insts.Insert(b.Insts.IndexOf(lo), q);
        (hi.Op, hi.A, hi.B, hi.C) = (sub ? Op.SubC : Op.AddC, p, q, lo);
        return lo;
    }
}
