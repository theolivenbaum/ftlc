using System.Runtime.InteropServices;

namespace Ftlc.IR;

/// <summary>Variables of type <c>double</c> that only ever hold values of type <c>float</c> (src/ir/narrow.cpp): phis, and what
/// does not round between them. <see cref="Simplify"/> does the rest.</summary>
public static class Narrow
{
    public static bool Run(Function f)
    {
        var of = new Dictionary<Inst, Inst>();     // those values, and the same as a float
        bool phis = false;
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Ty != Ty.F64 || i.Volatile || i.Op is not (Op.Phi or Op.FNeg or Op.FAbs or Op.FRound or Op.FMin or Op.FMax or Op.FCopysign)) continue;
                of[i] = null!;
                phis |= i.Op == Op.Phi;
            }
        if (!phis) return false;
        bool Fits(Inst o) => of.ContainsKey(o) || Simplify.IsFloat(o);
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (Inst i in of.Keys)
            {
                bool all = (i.A == null || Fits(i.A)) && (i.B == null || Fits(i.B)) && (i.Args == null || Array.TrueForAll(i.Args, Fits));
                if (!all) { of.Remove(i); changed = true; }
            }
        }
        if (of.Count == 0) return false;
        // Only where somebody wants the float: else there are more conversions than before.
        bool wanted = false;
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                wanted |= i.Op switch
                {
                    Op.FTrunc => of.ContainsKey(i.A!) || i.A!.Op is Op.FAdd or Op.FSub or Op.FMul or Op.FDiv && (of.ContainsKey(i.A.A!) && Fits(i.A.B!) || of.ContainsKey(i.A.B!) && Fits(i.A.A!)),
                    Op.FEq or Op.FNe or Op.FLt or Op.FLe => of.ContainsKey(i.A!) && Fits(i.B!) || of.ContainsKey(i.B!) && Fits(i.A!),
                    _ => false,
                };
        if (!wanted) return false;
        foreach (Inst i in of.Keys)
            of[i] = new Inst(i.Op, Ty.F32) { Imm = i.Imm, Signed = i.Signed, Block = i.Block, Pos = i.Pos };
        var constants = new List<Inst>();
        Inst Single(Inst o)
        {
            if (of.TryGetValue(o, out Inst? n)) return n;
            if (o.Op == Op.FExt) return o.A!;
            double v = BitConverter.Int64BitsToDouble(o.Imm);
            var c = new Inst(Op.FConst, Ty.F32) { Imm = BitConverter.SingleToInt32Bits((float)v), Block = f.Entry };
            constants.Add(c);
            return c;
        }
        foreach (var (i, n) in of)
        {
            if (i.A != null) n.A = Single(i.A);
            if (i.B != null) n.B = Single(i.B);
            if (i.Args != null) n.Args = Array.ConvertAll(i.Args, Single);
        }
        var list = new List<Inst>();
        foreach (Block b in f.Blocks)
        {
            list.Clear();
            int ends = 0;       // of the phis
            foreach (Inst i in b.Insts)
            {
                if (i.Op == Op.Phi) ends++;
                list.Add(of.TryGetValue(i, out Inst? n) ? n : i);
                if (n == null) continue;
                i.Fwd = new Inst(Op.FExt, Ty.F64) { A = n, Block = b, Pos = i.Pos };
                if (i.Op != Op.Phi) list.Add(i.Fwd);
            }
            if (ends > 0)
            {
                var ext = new List<Inst>();
                for (int k = 0; k < ends; k++) if (b.Insts[k].Fwd is { } e) ext.Add(e);
                list.InsertRange(ends, ext);
            }
            if (b == f.Entry) list.InsertRange(0, constants);      // (the entry has no phis)
            b.Insts.Clear();
            foreach (Inst i in CollectionsMarshal.AsSpan(list)) b.Insts.Add(i);
        }
        f.ResolveAll();
        return true;
    }
}
