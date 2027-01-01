using System.Runtime.InteropServices;
using Ftlc.Front;

namespace Ftlc.IR;

public static partial class Passes
{
    // ---- dead code ----

    [ThreadStatic] private static Stack<Inst>? _live;
    [ThreadStatic] private static List<(Inst Store, int Next)>? _stores;

    public static bool Dce(Function f)
    {
        Stack<Inst> work = _live ??= new();
        // A store to a local that nothing reads or passes on is dead too. Those of each local are chained, its Num says where from.
        List<(Inst Store, int Next)> stores = _stores ??= [];
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) { i.Mark = false; if (i.Op == Op.Alloca) i.Num = -1; }
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op is Op.Store or Op.MemZero && !i.Volatile && i.A!.Op == Op.Alloca) { stores.Add((i, i.A.Num)); i.A.Num = stores.Count - 1; continue; }
                if (i.HasEffect) { i.Mark = true; work.Push(i); }
            }
        void Need(Inst? x)
        {
            if (x == null || x.Mark) return;
            x.Mark = true;
            work.Push(x);
            if (x.Op != Op.Alloca) return;
            for (int k = x.Num; k >= 0; k = stores[k].Next) if (stores[k].Store is { Mark: false } s) { s.Mark = true; work.Push(s); }
        }
        while (work.TryPop(out Inst? i))
        {
            Need(i.A); Need(i.B); Need(i.C);
            if (i.Args != null) foreach (Inst a in i.Args) Need(a);
        }
        stores.Clear();
        bool any = false;
        foreach (Block b in f.Blocks) any |= Sweep(b.Insts);
        return any;
    }

    private static bool Sweep(InstList l)
    {
        Span<Inst> s = CollectionsMarshal.AsSpan(l);
        int to = 0;
        while (to < s.Length && s[to].Mark) to++;
        if (to == s.Length) return false;
        for (int k = to + 1; k < s.Length; k++) if (s[k].Mark) s[to++] = s[k];
        l.RemoveRange(to, s.Length - to);
        return true;
    }

    // ---- control flow ----

    /// <summary>Merges blocks, skips empty ones.</summary>
    public static bool Cfg(Function f)
    {
        bool any = false;
        for (bool changed = true; changed;)
        {
            changed = false;
            f.Rebuild();
            foreach (Block b in f.Blocks)
            {
                if (b.Order < 0) continue;
                // An only successor with an only predecessor: one block.
                while (b.Term.Op == Op.Br && b.Term.Targets![0] is var s && s != b && s != f.Entry && s.Preds.Count == 1 && !Labelled(f, s))
                {
                    b.Insts.RemoveAt(b.Insts.Count - 1);
                    foreach (Inst i in s.Insts)
                    {
                        if (i.Op == Op.Phi) { i.Fwd = i.Args![0]; continue; }
                        b.Add(i);
                    }
                    s.Insts = [];
                    s.Order = -1;
                    foreach (Block t in b.Succs)
                        for (int k = 0; k < t.Preds.Count; k++) if (t.Preds[k] == s) t.Preds[k] = b;
                    changed = true;
                }
                // Both ways to the same place through empty blocks: handled by skipping these.
                Inst term = b.Term;
                if (term.Targets == null || term.Op == Op.IndirectBr) continue;
                for (int k = 0; k < term.Targets.Length; k++)
                {
                    Block e = term.Targets[k];
                    if (e == b || e.Insts.Count != 1 || e.Term.Op != Op.Br || e == f.Entry || Labelled(f, e)) continue;
                    Block to = e.Term.Targets![0];
                    if (to == e || to == b || !Leaves(to)) continue;
                    // The phis of the target would need two operands for one predecessor.
                    int at = to.Preds.IndexOf(e), old = to.Preds.IndexOf(b);
                    bool phi = to.Insts[0].Op == Op.Phi;
                    if (phi && old >= 0) continue;
                    if (old < 0)
                    {
                        to.Preds.Add(b);
                        foreach (Inst p in to.Insts)
                        {
                            if (p.Op != Op.Phi) break;
                            p.Args = [.. p.Args!, p.Args![at]];
                        }
                    }
                    term.Targets[k] = to;
                    changed = true;
                    // Whether e keeps other predecessors, Rebuild finds out.
                }
                if (term.Op == Op.CondBr && term.Targets[0] == term.Targets[1])
                {
                    (term.Op, term.A, term.Targets) = (Op.Br, null, [term.Targets[0]]);
                    changed = true;
                }
            }
            if (changed) f.ResolveAll();
            any |= changed;
        }
        return any;
    }

    /// <summary>False for blocks of an endless loop that does nothing: skipping them would never end either.</summary>
    private static bool Leaves(Block b)
    {
        for (int steps = 0; steps < 64; steps++)
        {
            if (b.Insts.Count != 1 || b.Term.Op != Op.Br) return true;
            b = b.Term.Targets![0];
        }
        return false;
    }

    public static bool Labelled(Function f, Block b) => f.HasLabels && Array.IndexOf(f.LabelBlocks, b) >= 0;

    /// <summary>Small diamonds and triangles without effects become selects.</summary>
    public static bool IfConvert(Function f)
    {
        bool any = false;
        f.Rebuild();
        foreach (Block b in f.Blocks)
        {
            if (b.Order < 0 || b.Term.Op != Op.CondBr) continue;
            Block t = b.Term.Targets![0], e = b.Term.Targets[1];
            if (t == e || t == b || e == b) continue;
            Block join;
            bool tArm = Arm(f, t, b), eArm = Arm(f, e, b);
            if (tArm && eArm && t.Term.Targets![0] == e.Term.Targets![0]) join = t.Term.Targets[0];
            else if (tArm && t.Term.Targets![0] == e) { join = e; eArm = false; }
            else if (eArm && e.Term.Targets![0] == t) { join = t; tArm = false; }
            else continue;
            if (join == b || join == t && tArm || join == e && eArm) continue;
            int cost = (tArm ? t.Insts.Count - 1 : 0) + (eArm ? e.Insts.Count - 1 : 0);
            int phis = 0;
            bool fp = false;
            foreach (Inst p in join.Insts) { if (p.Op != Op.Phi) break; phis++; fp |= p.Ty is Ty.F32 or Ty.F64 or Ty.V128 or Ty.V256; }
            if (cost > 4 || phis > 2 || fp || (phis == 0 && cost > 0)) continue;
            int at = join.Preds.IndexOf(tArm ? t : b), ae = join.Preds.IndexOf(eArm ? e : b);
            Inst c = b.Term.A!;
            b.Insts.RemoveAt(b.Insts.Count - 1);
            if (tArm) foreach (Inst i in t.Insts) if (!i.IsTerm) b.Add(i);
            if (eArm) foreach (Inst i in e.Insts) if (!i.IsTerm) b.Add(i);
            foreach (Inst p in join.Insts)
            {
                if (p.Op != Op.Phi) break;
                Inst v = b.Add(new Inst(Op.Select, p.Ty) { A = c, B = p.Args![at], C = p.Args[ae] });
                if (!join.Preds.Contains(b)) { p.Args = [.. p.Args, v]; }
                else p.Args[join.Preds.IndexOf(b)] = v;
            }
            if (!join.Preds.Contains(b)) join.Preds.Add(b);
            b.Add(new Inst(Op.Br, Ty.None) { Targets = [join] });
            if (tArm) { t.Insts = [new Inst(Op.Unreachable, Ty.None) { Block = t }]; t.Order = -1; }
            if (eArm) { e.Insts = [new Inst(Op.Unreachable, Ty.None) { Block = e }]; e.Order = -1; }
            any = true;
        }
        if (any) f.Rebuild();
        return any;
    }

    private static bool Arm(Function f, Block a, Block from)
    {
        if (a.Preds.Count != 1 || a.Preds[0] != from || a.Term.Op != Op.Br || Labelled(f, a) || a.Insts.Count > 5) return false;
        foreach (Inst i in a.Insts)
            if (!i.IsTerm && (!Speculable(i) || i.Op is Op.Phi || i.Op is Op.SDiv or Op.UDiv or Op.SRem or Op.URem || i.Ty is Ty.F32 or Ty.F64)) return false;
        return true;
    }

    public static int SizeOf(Mem m) => m switch { Mem.I8 => 1, Mem.I16 => 2, Mem.I32 or Mem.F32 => 4, Mem.V128 => 16, Mem.V256 => 32, _ => 8 };

    /// <summary>Can run where the program would not have run it.</summary>
    public static bool Speculable(Inst i) => i.IsPure && (i.Op is not (Op.SDiv or Op.UDiv or Op.SRem or Op.URem)
        || (i.B is { IsConst: true, Imm: not (0 or -1) }));

    // ---- switches ----

    /// <summary>Switches into jump tables, ranges and binary searches.</summary>
    public static void Switches(Function f)
    {
        foreach (Block b in f.Blocks.ToArray())
        {
            if (b.Term.Op != Op.Switch) continue;
            Inst sw = b.Term;
            Block dflt = sw.Targets![0];
            var cases = new List<(Int128 Lo, Int128 Hi, Block To)>();
            Int128 V(long x) => sw.Signed ? x : sw.A!.Ty == Ty.I32 ? (uint)x : (ulong)x;
            for (int k = 0; k < sw.Targets.Length - 1; k++) cases.Add((V(sw.Cases![2 * k]), V(sw.Cases[2 * k + 1]), sw.Targets[k + 1]));
            cases.Sort((x, y) => x.Lo.CompareTo(y.Lo));
            // Neighbours with one target are one range.
            var m = new List<(Int128 Lo, Int128 Hi, Block To)>();
            foreach (var c in cases)
                if (m.Count > 0 && m[^1].To == c.To && m[^1].Hi + 1 == c.Lo) m[^1] = (m[^1].Lo, c.Hi, c.To);
                else m.Add(c);
            Block[] succs = sw.Targets.Distinct().ToArray();
            b.Insts.RemoveAt(b.Insts.Count - 1);
            var from = succs.ToDictionary(s => s, _ => new List<Block>());
            Emit(b, m, sw);
            // Every new edge carries what the old one did.
            foreach (var (s, preds) in from)
            {
                int at = s.Preds.IndexOf(b);
                BlockList now = [.. s.Preds];
                foreach (Block p in preds.Distinct())
                {
                    if (p == b) continue;
                    now.Add(p);
                    foreach (Inst i in s.Insts)
                    {
                        if (i.Op != Op.Phi) break;
                        i.Args = [.. i.Args!, i.Args![at]];
                    }
                }
                s.Preds = now;
            }

            void Emit(Block at, List<(Int128 Lo, Int128 Hi, Block To)> cs, Inst sw)
            {
                Inst x = sw.A!;
                Ty ty = x.Ty;
                Inst K(Int128 v) => at.Add(new Inst(Op.Const, ty) { Imm = ty == Ty.I32 ? (int)(long)v : (long)(ulong)(UInt128)v });
                Block To(Block t) { from[t].Add(at); return t; }
                if (cs.Count == 0) { at.Add(new Inst(Op.Br, Ty.None) { Targets = [To(dflt)] }); return; }
                Int128 lo = cs[0].Lo, span = cs[^1].Hi - lo + 1;
                if (cs.Count >= 5 && span <= 2048 && span <= cs.Count * 8)
                {
                    Inst idx = lo == 0 ? x : at.Add(new Inst(Op.Sub, ty) { A = x, B = K(lo) });
                    Inst ok = at.Add(new Inst(Op.Ult, Ty.I32) { A = idx, B = K(span) });
                    Block t = f.NewBlock();
                    at.Add(new Inst(Op.CondBr, Ty.None) { A = ok, Targets = [t, To(dflt)] });
                    at = t;
                    if (ty == Ty.I32) idx = at.Add(new Inst(Op.ZExt, Ty.I64) { A = idx });
                    var table = new Block[(int)span];
                    Array.Fill(table, dflt);
                    foreach (var c in cs) for (Int128 v = c.Lo; v <= c.Hi; v++) table[(int)(v - lo)] = c.To;
                    foreach (Block s in table) To(s);
                    at.Add(new Inst(Op.JumpTable, Ty.None) { A = idx, Targets = table });
                    return;
                }
                if (cs.Count <= 3)
                {
                    foreach (var c in cs)
                    {
                        Inst t;
                        if (c.Lo == c.Hi) t = at.Add(new Inst(Op.Eq, Ty.I32) { A = x, B = K(c.Lo) });
                        else
                        {
                            Inst d = at.Add(new Inst(Op.Sub, ty) { A = x, B = K(c.Lo) });
                            t = at.Add(new Inst(Op.Ule, Ty.I32) { A = d, B = K(c.Hi - c.Lo) });
                        }
                        Block next = f.NewBlock();
                        at.Add(new Inst(Op.CondBr, Ty.None) { A = t, Targets = [To(c.To), next] });
                        at = next;
                    }
                    at.Add(new Inst(Op.Br, Ty.None) { Targets = [To(dflt)] });
                    return;
                }
                int mid = cs.Count / 2;
                Inst less = at.Add(new Inst(sw.Signed ? Op.Slt : Op.Ult, Ty.I32) { A = x, B = K(cs[mid].Lo) });
                Block l = f.NewBlock(), r = f.NewBlock();
                at.Add(new Inst(Op.CondBr, Ty.None) { A = less, Targets = [l, r] });
                Emit(l, cs[..mid], sw);
                Emit(r, cs[mid..], sw);
            }
        }
        f.Rebuild();
    }

    /// <summary>A comparison that several branches use happens at each: that takes no register, and no second test.</summary>
    public static void Tests(Function f)
    {
        f.CountUses();
        foreach (Block b in f.Blocks)
            if (b.Term is { Op: Op.CondBr, A: { IsCmp: true } c } t && (c.Uses > 1 || c.Block != b) && (c.B!.IsConst || c.Block == b))
            {
                Inst x = c.Clone();
                x.Block = b;
                b.Insts.Insert(b.Insts.Count - 1, x);
                t.A = x;
            }
    }

    /// <summary>An indirect jump cannot do moves for the one target it takes: the phis there go through memory.</summary>
    public static void DemoteLabelPhis(Function f)
    {
        if (!f.HasLabels) return;
        JumpToLabels(f);
        foreach (Block b in f.Blocks)
        {
            if (b.Insts[0].Op != Op.Phi || !b.Preds.Exists(p => p.Term.Op == Op.IndirectBr)) continue;
            int n = 0;
            while (b.Insts[n].Op == Op.Phi) n++;
            for (int k = 0; k < n; k++)
            {
                Inst p = b.Insts[k];
                Mem m = p.Ty switch { Ty.I32 => Mem.I32, Ty.I64 => Mem.I64, Ty.F32 => Mem.F32, Ty.V128 => Mem.V128, Ty.V256 => Mem.V256, _ => Mem.F64 };
                int size = p.IsVec ? 32 : 8;
                var slot = new Inst(Op.Alloca, Ty.I64) { Imm = size, Align = size, Block = f.Entry };
                f.Entry.Insts.Insert(0, slot);
                if (b == f.Entry) throw new InvalidOperationException("phi in the entry");
                for (int e = 0; e < p.Args!.Length; e++)
                {
                    List<Inst> at = b.Preds[e].Insts;
                    at.Insert(at.Count - 1, new Inst(Op.Store, Ty.None) { A = slot, B = p.Args[e], Mem = m, Block = b.Preds[e] });
                }
                (p.Op, p.A, p.Mem, p.Args) = (Op.Load, slot, m, null);
            }
        }
    }

    /// <summary>Labels that are also come to in another way, as an interpreter's case that goes on into the next one: if many
    /// values differ there, that other way takes the indirect jump too, rather than every jump storing what the label needs.</summary>
    private static void JumpToLabels(Function f)
    {
        Block? d = null;
        foreach (Block b in f.Blocks)
            if (b.Term.Op == Op.IndirectBr) { if (d != null) return; d = b; }
        if (d == null || !d.Insts.TrueForAll(i => i.Op == Op.Phi || i.IsTerm) || d.Insts[0].Op != Op.Phi) return;
        f.Rebuild();
        f.Dominators();
        var labels = f.Blocks.FindAll(b => b.Insts[0].Op == Op.Phi && b.Preds.Contains(d));
        int phis = 0;
        foreach (Block b in labels)
        {
            foreach (Inst p in b.Insts) { if (p.Op != Op.Phi) break; if (p.IsVec) return; phis++; }
            // What holds wherever the jump is must hold on the other way.
            foreach (Block p in b.Preds) if (p != d && !(d.Idom is { } up && up.Dominates(p))) return;
        }
        if (phis < 4 || Array.Exists(f.LabelBlocks, b => b == d)) return;
        if (!ReferenceEquals(d.Term.A!.Block, d)) return;
        foreach (Block b in labels)
        {
            int label = Array.IndexOf(f.LabelBlocks, b), from = b.Preds.IndexOf(d);
            if (label < 0) continue;
            var ways = b.Preds.FindAll(p => p != d);
            int n = 0;
            while (b.Insts[n].Op == Op.Phi) n++;
            int old = d.Preds.Count, at = 0;
            while (d.Insts[at].Op == Op.Phi) at++;
            var made = new List<Inst>();
            for (int k = 0; k < n; k++)
            {
                Inst p = b.Insts[k], q = p.Args![from];
                var q2 = new Inst(Op.Phi, p.Ty) { Block = d };
                q2.Args = [.. q.Op == Op.Phi && q.Block == d ? q.Args![..old] : Enumerable.Repeat(q, old), .. b.Preds.Select((w, e) => (w, e)).Where(x => x.w != d).Select(x => p.Args[x.e])];
                made.Add(q2);
            }
            foreach (Block w in ways)
            {
                bool below = d.Dominates(w);
                var e = new Inst(Op.LabelAddr, Ty.I64) { Imm = label, Block = w };
                Block on = w;
                if (w.Term.Op != Op.Br)
                {
                    on = f.NewBlock();
                    on.Add(new Inst(Op.Br, Ty.None) { Targets = [d] });
                    on.Preds = [w];
                    for (int k = 0; k < w.Term.Targets!.Length; k++) if (w.Term.Targets[k] == b) w.Term.Targets[k] = on;
                    e.Block = on;
                }
                else w.Term.Targets![0] = d;
                on.Insts.Insert(on.Insts.Count - 1, e);
                foreach (Inst q in d.Insts)
                {
                    if (q.Op != Op.Phi) break;
                    if (q == d.Term.A) { q.Args = [.. q.Args!, e]; continue; }
                    // What holds in the whole region below the jump stays; of the rest nothing is used at this label.
                    if (below) { q.Args = [.. q.Args!, q]; continue; }
                    var none = new Inst(q.Ty is Ty.F32 or Ty.F64 ? Op.FConst : Op.Const, q.Ty) { Block = on };
                    on.Insts.Insert(on.Insts.Count - 1, none);
                    q.Args = [.. q.Args!, none];
                }
                d.Preds.Add(on);
            }
            for (int k = 0; k < n; k++)
            {
                d.Insts.Insert(at + k, made[k]);
                b.Insts[k].Fwd = made[k];
            }
            b.Insts.RemoveRange(0, n);
            b.Preds = [d];
        }
        f.ResolveAll();
        f.Rebuild();
    }

    /// <summary>A block for every edge from a block with several successors to one with several predecessors.</summary>
    public static void SplitCriticalEdges(Function f)
    {
        bool any = false;
        foreach (Block b in f.Blocks.ToArray())
        {
            Block[]? t = b.Term.Targets;
            if (t == null || t.Length < 2 || b.Term.Op == Op.IndirectBr) continue;
            var made = new Dictionary<Block, Block>();
            for (int k = 0; k < t.Length; k++)
            {
                Block s = t[k];
                if (s.Insts[0].Op != Op.Phi) continue;
                if (!made.TryGetValue(s, out Block? e))
                {
                    made[s] = e = f.NewBlock();
                    e.Add(new Inst(Op.Br, Ty.None) { Targets = [s] });
                    e.Preds = [b];
                    s.Preds[s.Preds.IndexOf(b)] = e;
                }
                t[k] = e;
                any = true;
            }
        }
        if (any) f.Rebuild();
    }

    // ---- tail recursion ----

    /// <summary>A call of the function itself whose result it returns at once: a jump to its start.</summary>
    public static bool TailRecursion(Function f)
    {
        if (f.NoPromote || f.HasLabels) return false;
        var sites = new List<(Block B, Inst Call)>();
        foreach (Block b in f.Blocks)
        {
            if (b.Term.Op != Op.Ret || b.Insts.Count < 2) continue;
            Inst c = b.Insts[^2];
            if (c.Op == Op.Call && c.Fn == f.Source && (b.Term.A == null || b.Term.A == c) && c.Args!.Length == f.Params.Length) sites.Add((b, c));
        }
        if (sites.Count == 0) return false;
        // A local whose address is still around could be passed on: then the frame is needed.
        foreach (Inst i in f.Entry.Insts) if (i.Op == Op.Alloca) return false;
        var args = new Inst[f.Params.Length];
        foreach (Inst i in f.Entry.Insts) if (i.Op == Op.Arg) args[(int)i.Imm] = i;
        Block entry = f.NewBlock(), head = f.Entry;
        f.Blocks.Remove(entry);
        f.Blocks.Insert(0, entry);
        head.Preds = [entry, .. sites.Select(s => s.B)];
        var phis = new List<Inst>();
        for (int k = 0; k < args.Length; k++)
        {
            Inst? a = args[k];
            Inst fresh = entry.Add(new Inst(Op.Arg, f.Params[k]) { Imm = k });
            var phi = new Inst(Op.Phi, f.Params[k]) { Block = head, Args = [fresh, .. sites.Select(s => s.Call.Args![k])] };
            phis.Add(phi);
            if (a != null) { head.Insts.Remove(a); a.Fwd = phi; }
        }
        head.Insts.InsertRange(0, phis);
        entry.Add(new Inst(Op.Br, Ty.None) { Targets = [head] });
        foreach (var (b, _) in sites)
        {
            b.Insts.RemoveRange(b.Insts.Count - 2, 2);
            b.Add(new Inst(Op.Br, Ty.None) { Targets = [head] });
        }
        f.ResolveAll();
        f.Rebuild();
        return true;
    }
}
