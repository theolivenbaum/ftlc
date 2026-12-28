namespace Ftlc.IR;

/// <summary>Loops of the form <c>next = i + 1; ... use a[next] or a[i] ...</c>: when only addresses read the old counter after the
/// new one exists, they read the new one, so that both share a register and going back takes no copy.</summary>
public static class Advance
{
    public static bool Run(Function f)
    {
        if (f.Loops.Count == 0 && !f.Blocks.Exists(b => b.Insts[0].Op == Op.Phi)) return false;
        LoopPasses.Preheaders(f);
        return Counters(f) | Pointers(f);
    }

    /// <summary>The same for pointers that are read directly, <c>next = p + 1; x = p[1]</c>, wherever the ways join (the cases of
    /// an interpreter): only when nothing else needs the old pointer after the new one exists.</summary>
    private static bool Pointers(Function f)
    {
        Dictionary<Inst, Inst?>? next = null;      // phi: its only successor; null: there is none that would do
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op == Op.Phi)
                    foreach (Inst a in i.Args!)
                        if (a is { Op: Op.Add, Ty: Ty.I64, A.Op: Op.Phi, B: { IsConst: true, Imm: > -4096 and < 4096 } })
                            (next ??= [])[a.A!] = next.TryGetValue(a.A!, out Inst? had) && had != a ? null : a;
        if (next == null) return false;
        f.Renumber();
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op == Op.Phi) { for (int k = 0; k < i.Args!.Length; k++) if (Has(i.Args[k], out Inst n) && !Before(null, b.Preds[k], n)) next[i.Args[k]] = null; continue; }
                Check(i.A, i.Op is Op.Load or Op.Store);
                Check(i.B, false);
                Check(i.C, false);
                foreach (Inst a in i.Args ?? []) Check(a, false);

                void Check(Inst? v, bool address)
                {
                    if (v != null && Has(v, out Inst n) && i != n && !Before(i, b, n) && !(address && After(i, b, n))) next[v] = null;
                }
            }
        bool any = false;
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op is Op.Load or Op.Store && Has(i.A!, out Inst n) && After(i, b, n)) { i.A = n; i.Imm -= n.B!.Imm; any = true; }
        return any;

        bool Has(Inst v, out Inst n) { bool r = next.TryGetValue(v, out Inst? x) && x != null; n = x!; return r; }
        static bool Before(Inst? u, Block b, Inst n) => b == n.Block ? u != null && u.Id < n.Id : b.Dominates(n.Block);
        static bool After(Inst u, Block b, Inst n) => b == n.Block ? u.Id > n.Id : n.Block.Dominates(b);
    }

    private static bool Counters(Function f)
    {
        List<(Inst Phi, Inst Next, long Step)>? work = null;
        foreach (Loop l in f.Loops)
        {
            if (l.Latches is not [var latch]) continue;
            int back = l.Head.Preds.IndexOf(latch);
            foreach (Inst p in l.Head.Insts)
            {
                if (p.Op != Op.Phi) break;
                if (p.Ty == Ty.I64 && p.Args![back] is { Op: Op.Add, B: { IsConst: true, Imm: > -4096 and < 4096 and var c } } n && n.A == p) (work ??= []).Add((p, n, c));
            }
        }
        if (work == null) return false;
        f.Renumber();
        var users = new Dictionary<Inst, List<(Inst User, Block At)>>();
        foreach (var (p, _, _) in work) users[p] = [];
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op == Op.Phi)
                {
                    for (int k = 0; k < i.Args!.Length; k++) Note(i.Args[k], i, b.Preds[k]);
                    continue;
                }
                Note(i.A, i, b);
                if (i.B != i.A) Note(i.B, i, b);
                Note(i.C, i, b);
                if (i.Args != null) foreach (Inst a in i.Args) Note(a, i, b);
            }
        void Note(Inst? v, Inst u, Block b)
        {
            if (v is not { Ty: Ty.I64 } || !users.TryGetValue(v, out var l)) return;
            l.Add((u, b));
            // Sums and scaled indexes of the counters are looked through.
            if (u is not { Op: Op.Add or Op.Shl, Ty: Ty.I64 } || users.ContainsKey(u)) return;
            foreach (var w in work) if (w.Item2 == u) return;
            users.Add(u, []);
        }
        bool any = false;
        var change = new List<(Inst Access, Inst Sum, Inst? Scaled, Inst Other)>();
        foreach (var (p, n, c) in work)
        {
            change.Clear();
            if (!Gather(p, n, c) || change.Count == 0) continue;
            foreach (var (m, sum, scaled, other) in change)
            {
                List<Inst> l = m.Block.Insts;
                int at = l.IndexOf(m);
                Inst x = n;
                if (scaled != null) l.Insert(at++, x = new Inst(Op.Shl, Ty.I64) { A = n, B = scaled.B, Block = m.Block });
                l.Insert(at, x = new Inst(Op.Add, Ty.I64) { A = sum.A == other ? other : x, B = sum.A == other ? x : other, Block = m.Block });
                m.A = x;
                m.Imm -= scaled != null ? c << (int)scaled.B!.Imm : c;
            }
            any = true;
        }
        return any;

        bool After(Inst u, Block b, Inst n) => u.Op == Op.Phi ? n.Block.Dominates(b) : b == n.Block ? u.Id > n.Id : n.Block.Dominates(b);

        bool Gather(Inst p, Inst n, long c)
        {
            foreach (var (u, b) in users[p])
            {
                if (u == n) continue;
                if (u.Op == Op.Shl && u.A == p && u.B is { IsConst: true, Imm: >= 1 and <= 3 } && users.TryGetValue(u, out var sums))
                {
                    foreach (var (s, sb) in sums)
                        if (s.Op == Op.Add && s.A != s.B && users.TryGetValue(s, out var ms)) { if (!Sum(s, u, ms, n, s.A == u ? s.B! : s.A!)) return false; }
                        else if (After(s, sb, n)) return false;
                }
                else if (u.Op == Op.Add && u.A != u.B && !u.B!.IsConst && users.TryGetValue(u, out var ms)) { if (!Sum(u, null, ms, n, u.A == p ? u.B : u.A!)) return false; }
                else if (After(u, b, n)) return false;
            }
            return true;
        }

        bool Sum(Inst s, Inst? scaled, List<(Inst User, Block At)> ms, Inst n, Inst other)
        {
            foreach (var (m, b) in ms)
            {
                if (!After(m, b, n)) continue;
                if (m.Op is not (Op.Load or Op.Store) || m.A != s || m.B == s) return false;
                change.Add((m, s, scaled, other));
            }
            return true;
        }
    }
}
