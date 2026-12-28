namespace Ftlc.IR;

/// <summary>Passes that move code and memory out of loops.</summary>
public static class LoopPasses
{
    /// <summary>Gives every loop one entering edge, from a block of its own, and computes dominators and loops.</summary>
    public static void Preheaders(Function f)
    {
        f.Dominators();
        bool any = false;
        foreach (Loop l in f.Loops)
        {
            Block h = l.Head;
            if (l.Preheader != null || h == f.Entry) continue;
            var outside = new List<Block>();
            foreach (Block p in h.Preds) if (!h.Dominates(p)) outside.Add(p);
            if (outside.Count == 0 || outside.Exists(p => p.Term.Op == Op.IndirectBr)) continue;
            Block pre = f.NewBlock();
            Join(h, pre, outside);
            any = true;
        }
        if (!any) return;
        f.Rebuild();
        f.Dominators();
    }

    /// <summary>Leads the edges from some predecessors of a block through a new one.</summary>
    public static void Join(Block h, Block pre, List<Block> outside)
    {
        foreach (Inst p in h.Insts)
        {
            if (p.Op != Op.Phi) break;
            Inst v;
            if (outside.Count == 1) v = p.Args![h.Preds.IndexOf(outside[0])];
            else
            {
                var a = new Inst[outside.Count];
                for (int k = 0; k < a.Length; k++) a[k] = p.Args![h.Preds.IndexOf(outside[k])];
                v = pre.Add(new Inst(Op.Phi, p.Ty) { Args = a });
            }
            p.Args = [.. p.Args!, v];
        }
        pre.Preds = [.. outside];
        pre.Add(new Inst(Op.Br, Ty.None) { Targets = [h] });
        foreach (Block o in outside)
        {
            Block[] t = o.Term.Targets!;
            for (int k = 0; k < t.Length; k++) if (t[k] == h) t[k] = pre;
        }
        h.Preds = [.. h.Preds, pre];
    }

    /// <summary>Whether a block runs whenever its loop is entered, and every time around.</summary>
    public static bool Always(Loop l, Block b)
    {
        foreach (Block x in l.Latches) if (!b.Dominates(x)) return false;
        foreach (Block x in l.Body)
        {
            if (x == b || b.Dominates(x)) continue;
            foreach (Block s in x.Succs) if (!l.Has(s)) return false;
        }
        return true;
    }

    /// <summary>May not come back: what follows it must not be done before it.</summary>
    public static bool MayStop(Inst i) => i.Op is Op.Syscall or Op.AsmOp or Op.Trap || (i.Op == Op.Call && i.Fn?.Sum is not { Ends: true });

    /// <summary>Moves what does not change in a loop in front of it.</summary>
    public static bool Licm(Function f)
    {
        Preheaders(f);
        if (f.Loops.Count == 0) return false;
        var alias = new Alias(f);
        bool any = false;
        var writes = new List<Inst>();
        // Inner loops first: what leaves them can leave the outer ones next.
        for (int n = f.Loops.Count - 1; n >= 0; n--)
        {
            Loop l = f.Loops[n];
            if (l.Preheader is not { } pre) continue;
            writes.Clear();
            int stop = int.MaxValue;
            foreach (Block b in l.Body)
                foreach (Inst i in b.Insts)
                {
                    if (i.WritesMemory) writes.Add(i);
                    if (stop == int.MaxValue && MayStop(i)) stop = b.Order;
                }
            bool Out(Inst? x) => x == null || !l.Has(x.Block);
            foreach (Block b in l.Body)
            {
                int always = -1, to = 0;
                List<Inst> insts = b.Insts;
                for (int k = 0; k < insts.Count; k++)
                {
                    Inst i = insts[k];
                    if (Out(i.A) && Out(i.B) && Out(i.C) && Moves(i))
                    {
                        i.Block = pre;
                        pre.Insts.Insert(pre.Insts.Count - 1, i);
                        any = true;
                        continue;
                    }
                    insts[to++] = i;
                }
                insts.RemoveRange(to, insts.Count - to);

                bool Moves(Inst i)
                {
                    if (i.Op != Op.Load) return Passes.Speculable(i) && i.Op != Op.LabelAddr;
                    if (i.Volatile) return false;
                    if (!Valid(alias, i))
                    {
                        if (always < 0) always = b.Order < stop && Always(l, b) ? 1 : 0;
                        if (always == 0) return false;
                    }
                    Alias.Place p = Alias.Place.Of(i);
                    foreach (Inst w in writes) if (alias.Clobbers(w, p)) return false;
                    return true;
                }
            }
        }
        alias.Done();
        return any;
    }

    /// <summary>An access that cannot fail, wherever it is done.</summary>
    public static bool Valid(Alias alias, Inst i)
    {
        var (p, off) = Alias.Strip(i.A!);
        off += i.Imm;
        return off >= 0 && p.Op switch
        {
            Op.Alloca => off + Alias.SizeOf(i.Mem) <= p.Imm,
            Op.GlobalAddr => off + p.Imm + Alias.SizeOf(i.Mem) <= p.Sym!.Ty.Size,
            _ => false,
        };
    }

    // ---- memory that a loop keeps coming back to ----

    /// <summary>A place that a loop reads and writes under one address lives in a register while the loop runs. The accesses go
    /// to a local, which <see cref="Promote"/> then turns into values.</summary>
    public static bool Registers(Function f)
    {
        if (f.NoPromote || f.HasLabels) return false;
        Preheaders(f);
        if (f.Loops.Count == 0) return false;
        bool any = false;
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) i.Mark = false;
        var alias = new Alias(f);
        var touch = new List<Inst>();
        var stores = new List<Inst>();
        var group = new List<Inst>();
        foreach (Loop l in f.Loops)
        {
            if (l.Preheader is not { } pre) continue;
            touch.Clear();
            stores.Clear();
            int stop = int.MaxValue;
            foreach (Block b in l.Body)
                foreach (Inst i in b.Insts)
                {
                    if (stop == int.MaxValue && MayStop(i)) stop = b.Order;
                    if (i.Op == Op.Load || !i.IsPure && i.Op is not (Op.Phi or Op.Br or Op.CondBr)) touch.Add(i);
                    if (i is { Op: Op.Store, Volatile: false } && !l.Has(i.A!.Block)) stores.Add(i);
                }
            if (stores.Count == 0 || touch.Count > 200) continue;
            List<(Block From, Block To)>? exits = null;
            for (int s = 0; s < stores.Count; s++)
            {
                Inst st = stores[s];
                if (st.Op != Op.Store || st.Mark) continue;
                Alias.Place p = Alias.Place.Of(st);
                bool ok = true, always = false;
                group.Clear();
                foreach (Inst t in touch)
                {
                    if (t.Mark) continue;
                    if (t.Op is Op.Load or Op.Store && !t.Volatile && t.Mem == st.Mem && alias.Same(Alias.Place.Of(t), p))
                    {
                        group.Add(t);
                        if (t.Op == Op.Store) always |= t.Block.Order < stop && Always(l, t.Block);
                        continue;
                    }
                    if (alias.Clobbers(t, p, types: t.Op == Op.Load) || alias.Reads(t, p)) { ok = false; break; }
                }
                if (!ok) continue;
                var (root, _) = Alias.Strip(st.A!);
                if (!always && !(root.Op == Op.Alloca && Valid(alias, st) && alias.Private(alias.Class(root)))) continue;
                exits ??= Exits(l);
                if (exits.Count > 8) break;
                foreach (var (from, _) in exits) if (from.Term.Op == Op.IndirectBr) ok = false;
                if (!ok) break;
                // The local: filled before the loop, written back on every way out.
                Ty ty = st.B!.Ty;
                var slot = new Inst(Op.Alloca, Ty.I64) { Imm = p.Size, Align = (int)p.Size, Block = f.Entry };
                f.Entry.Insts.Insert(0, slot);
                pre.Insts.RemoveAt(pre.Insts.Count - 1);
                Inst first = pre.Add(new Inst(Op.Load, ty) { A = st.A, Imm = st.Imm, Mem = st.Mem, Tag = st.Tag });
                pre.Add(new Inst(Op.Store, Ty.None) { A = slot, B = first, Mem = st.Mem });
                pre.Add(new Inst(Op.Br, Ty.None) { Targets = [l.Head] });
                for (int k = 0; k < exits.Count; k++)
                {
                    var (from, to) = exits[k];
                    if (to.Preds.Count > 1)
                    {
                        Block e = f.NewBlock();
                        Join(to, e, [from]);
                        exits[k] = (from, to = e);
                    }
                    int at = 0;
                    while (to.Insts[at].Op == Op.Phi) at++;
                    var v = new Inst(Op.Load, ty) { A = slot, Mem = st.Mem, Block = to };
                    to.Insts.Insert(at, v);
                    to.Insts.Insert(at + 1, new Inst(Op.Store, Ty.None) { A = st.A, B = v, Imm = st.Imm, Mem = st.Mem, Tag = st.Tag, Block = to });
                }
                foreach (Inst t in group) (t.A, t.Imm, t.Tag, t.Mark) = (slot, 0, 0, true);
                any = true;
            }
        }
        if (!any) return false;
        f.Rebuild();
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) i.Mark = false;
        alias.Done();
        return any;
    }

    /// <summary>The edges that leave a loop.</summary>
    public static List<(Block From, Block To)> Exits(Loop l)
    {
        var e = new List<(Block, Block)>();
        foreach (Block b in l.Body) foreach (Block s in b.Succs) if (!l.Has(s) && !e.Contains((b, s))) e.Add((b, s));
        return e;
    }
}
