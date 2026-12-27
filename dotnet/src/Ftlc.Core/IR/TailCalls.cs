namespace Ftlc.IR;

/// <summary>Calls of the function itself that are the last thing it does, but for a sum or a product with the result:
/// <c>return 1 + count(t->left) + count(t->right)</c>. The rest of the sum goes into a variable that the next round starts with,
/// and the call becomes a jump. Integers only, whose sums can be taken in any order.</summary>
public static class TailCalls
{
    private sealed record Site(Block B, Inst Call, List<Inst> With);

    public static bool Accumulate(Function f)
    {
        if (f.NoPromote || f.HasLabels || f.Ret is not (Ty.I32 or Ty.I64)) return false;
        bool self = false;
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                self |= i.Op == Op.Call && i.Fn == f.Source;
                if (i.Op == Op.Alloca) return false;        // its address may be passed on
            }
        if (!self) return false;
        f.CountUses();
        Op op = Op.Const;
        List<(Block Pred, Block Ret)>? ways = null;
        List<Site>? sites = null;
        foreach (Block b in f.Blocks)
        {
            if (b.Term.Op != Op.Ret || b.Term.A is not { } v) continue;
            if (v.Op == Op.Phi && v.Block == b && v.Uses == 1 && b.Insts.Count == 2)
            {
                for (int k = 0; k < b.Preds.Count; k++)
                    if (b.Preds[k].Term.Op == Op.Br && Find(b.Preds[k], v.Args![k]) is { } s) { (sites ??= []).Add(s); (ways ??= []).Add((b.Preds[k], b)); }
            }
            else if (Find(b, v) is { } s) (sites ??= []).Add(s);
        }
        if (sites == null || op == Op.Const) return false;      // (without a sum: see Passes.TailRecursion)

        foreach (var (p, r) in ways ?? [])
        {
            int k = r.Preds.IndexOf(p);
            Inst phi = r.Insts[0], v = phi.Args![k];
            p.Insts[^1] = new Inst(Op.Ret, Ty.None) { A = v, Block = p };
            r.Preds.RemoveAt(k);
            phi.Args = [.. phi.Args.AsSpan(0, k), .. phi.Args.AsSpan(k + 1)];
        }
        Block entry = f.NewBlock(), head = f.Entry;
        f.Blocks.Remove(entry);
        f.Blocks.Insert(0, entry);
        head.Preds = [entry, .. sites.Select(s => s.B)];
        var sum = new Inst(Op.Phi, f.Ret) { Block = head, Args = new Inst[sites.Count + 1] };
        sum.Args[0] = entry.Add(new Inst(Op.Const, f.Ret) { Imm = op == Op.Mul ? 1 : 0 });
        // Every other way out adds what there is so far.
        foreach (Block b in f.Blocks)
            if (b != entry && b.Insts.Count > 0 && b.Term is { Op: Op.Ret } ret && !sites.Exists(s => s.B == b))
            {
                var all = new Inst(op, f.Ret) { A = ret.A, B = sum, Block = b };
                b.Insts.Insert(b.Insts.Count - 1, all);
                ret.A = all;
            }
        var phis = new List<Inst>();
        for (int k = 0; k < f.Params.Length; k++)
        {
            var phi = new Inst(Op.Phi, f.Params[k]) { Block = head, Args = [entry.Add(new Inst(Op.Arg, f.Params[k]) { Imm = k }), .. sites.Select(s => s.Call.Args![k])] };
            phis.Add(phi);
            foreach (Inst a in head.Insts.FindAll(i => i.Op == Op.Arg && i.Imm == k)) { head.Insts.Remove(a); a.Fwd = phi; }
        }
        head.Insts.InsertRange(0, [.. phis, sum]);
        entry.Add(new Inst(Op.Br, Ty.None) { Targets = [head] });
        for (int k = 0; k < sites.Count; k++)
        {
            var (b, call, with) = sites[k];
            b.Insts.RemoveRange(b.Insts.IndexOf(call), b.Insts.Count - b.Insts.IndexOf(call));
            Inst next = sum;
            foreach (Inst x in with)
            {
                Inst y = x.IsConst ? b.Add(x.Clone()) : x;     // it may have stood after the call
                next = b.Add(new Inst(op, f.Ret) { A = next, B = y });
            }
            b.Add(new Inst(Op.Br, Ty.None) { Targets = [head] });
            sum.Args[k + 1] = next;
        }
        f.ResolveAll();
        f.Rebuild();
        return true;

        // From the value that a block hands out at its end back to a call of the function: nothing in between but sums.
        Site? Find(Block b, Inst v)
        {
            var with = new List<Inst>();
            Op own = op;
            int n = b.Insts.Count - 2;
            for (; ; n--)
            {
                while (n >= 0 && b.Insts[n].IsConst) n--;
                if (n < 0 || b.Insts[n] != v || v.Uses != 1) return null;
                if (v.Op == Op.Call) break;
                if (v.Op is not (Op.Add or Op.Mul) || (own != Op.Const && own != v.Op) || v.A == v.B) return null;
                own = v.Op;
                // The operand that comes just before, if it is a sum or the call; the other one is older.
                int m = n - 1;
                while (m >= 0 && b.Insts[m].IsConst) m--;
                if (m < 0) return null;
                Inst last = b.Insts[m];
                if (last != v.A && last != v.B) return null;
                with.Add(last == v.A ? v.B! : v.A!);
                v = last;
            }
            if (v.Fn != f.Source || v.Ty != f.Ret || v.Args!.Length != f.Params.Length) return null;
            op = own;
            return new Site(b, v, with);
        }
    }
}
