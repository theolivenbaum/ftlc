using System.Runtime.InteropServices;
using Ftlc.Front;

namespace Ftlc.IR;

public static class Passes
{
    // ---- dead code ----

    public static bool Dce(Function f)
    {
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) i.Mark = false;
        var work = new Stack<Inst>();
        // A store to a local that nothing reads or passes on is dead too.
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op is Op.Store or Op.MemZero && !i.Volatile && i.A!.Op == Op.Alloca) continue;
                if (i.HasEffect) { i.Mark = true; work.Push(i); }
            }
        var stores = new Dictionary<Inst, List<Inst>>();
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                if (!i.Mark && i.Op is Op.Store or Op.MemZero && i.A!.Op == Op.Alloca && !i.Volatile)
                    (CollectionsMarshal.GetValueRefOrAddDefault(stores, i.A, out _) ??= []).Add(i);
        void Need(Inst? x)
        {
            if (x == null || x.Mark) return;
            x.Mark = true;
            work.Push(x);
            if (x.Op == Op.Alloca && stores.Remove(x, out List<Inst>? l))
                foreach (Inst s in l) if (!s.Mark) { s.Mark = true; work.Push(s); }
        }
        while (work.TryPop(out Inst? i))
        {
            Need(i.A); Need(i.B); Need(i.C);
            if (i.Args != null) foreach (Inst a in i.Args) Need(a);
        }
        bool any = false;
        foreach (Block b in f.Blocks) any |= b.Insts.RemoveAll(i => !i.Mark) > 0;
        return any;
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

    private static bool Labelled(Function f, Block b) => f.HasLabels && Array.IndexOf(f.LabelBlocks, b) >= 0;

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

    /// <summary>Can run where the program would not have run it.</summary>
    private static bool Speculable(Inst i) => i.IsPure && (i.Op is not (Op.SDiv or Op.UDiv or Op.SRem or Op.URem)
        || (i.B is { IsConst: true, Imm: not (0 or -1) }));

    // ---- common subexpressions, with loads ----

    private readonly record struct Key(Op Op, Ty Ty, Inst? A, Inst? B, Inst? C, long Imm, object? Sym, Mem Mem, bool Signed);

    private sealed class MemEntry { public Inst Base = null!; public long Off; public int Size; public Mem Mem; public Inst Value = null!; }

    public static int SizeOf(Mem m) => m switch { Mem.I8 => 1, Mem.I16 => 2, Mem.I32 or Mem.F32 => 4, Mem.V128 => 16, Mem.V256 => 32, _ => 8 };

    public static (Inst Base, long Off) Root(Inst p, long off = 0)
    {
        while (p is { Op: Op.Add, B.IsConst: true }) { off += p.B.Imm; p = p.A!; }
        if (p.Op == Op.GlobalAddr) return (p, off + p.Imm);
        return (p, off);
    }

    private static bool Object(Inst p) => p.Op is Op.Alloca or Op.GlobalAddr;

    /// <summary>Whether two accesses may touch the same bytes.</summary>
    public static bool MayAlias(Inst a, long ao, long asz, Inst b, long bo, long bsz, HashSet<Inst> escaped)
    {
        bool same = a == b || (a.Op == Op.GlobalAddr && b.Op == Op.GlobalAddr && a.Sym == b.Sym);
        if (same) return ao < bo + bsz && bo < ao + asz;
        if (Object(a) && Object(b)) return false;
        if (a.Op == Op.Alloca && !escaped.Contains(a)) return DerivesFrom(b);
        if (b.Op == Op.Alloca && !escaped.Contains(b)) return DerivesFrom(a);
        return true;

        // An address computed with an index may still be inside the local.
        static bool DerivesFrom(Inst p) => p.Op is not (Op.Load or Op.Call or Op.Arg or Op.GlobalAddr or Op.TlsAddr or Op.FuncAddr or Op.Const);
    }

    /// <summary>The locals whose address is stored, passed on, or compared: anything may point to them.</summary>
    public static HashSet<Inst> Escaped(Function f)
    {
        var s = new HashSet<Inst>();
        void E(Inst? p) { if (p != null && Root(p).Base is { Op: Op.Alloca } a) s.Add(a); }
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                switch (i.Op)
                {
                    case Op.Load: break;
                    case Op.Store: E(i.B); break;
                    case Op.MemCopy or Op.MemZero or Op.VMaskLoad or Op.VMaskStore: break;
                    case Op.Add or Op.Sub or Op.Phi or Op.Select or >= Op.Eq and <= Op.Uge: break;
                    default:
                        E(i.A); E(i.B); E(i.C);
                        if (i.Args != null) foreach (Inst a in i.Args) E(a);
                        break;
                }
        // Through an index, a phi or a select an address can go further: a marked value is a derived pointer that leaks.
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) i.Mark = false;
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (Block b in f.Blocks)
                foreach (Inst i in b.Insts)
                {
                    bool leaks = i.Op switch
                    {
                        Op.Load or Op.MemZero or Op.MemCopy or Op.VMaskLoad or Op.VMaskStore => false,
                        Op.Store => false,
                        Op.Add or Op.Sub or Op.Phi or Op.Select or Op.Trunc or Op.And or Op.Or or Op.Xor or Op.Mul or Op.Shl => i.Mark,
                        >= Op.Eq and <= Op.Uge => false,
                        _ => true,
                    };
                    void Leak(Inst? p)
                    {
                        if (p == null || p.Mark || p.Ty != Ty.I64) return;
                        if (p.Op == Op.Alloca) { if (s.Add(p)) changed = true; return; }
                        if (p.Op is Op.Add or Op.Sub or Op.Phi or Op.Select or Op.And or Op.Or or Op.Xor or Op.Mul or Op.Shl) { p.Mark = true; changed = true; }
                    }
                    if (i.Op == Op.Store) Leak(i.B);
                    if (!leaks) continue;
                    Leak(i.A); Leak(i.B); Leak(i.C);
                    if (i.Args != null) foreach (Inst a in i.Args) Leak(a);
                }
        }
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) i.Mark = false;
        return s;
    }

    /// <summary>The bytes an instruction may write: null base: anywhere.</summary>
    private static bool Writes(Inst i, out Inst? at, out long off, out long size)
    {
        at = null; off = size = 0;
        switch (i.Op)
        {
            case Op.Store: (at, off) = Root(i.A!, i.Imm); size = SizeOf(i.Mem); return true;
            case Op.MemCopy or Op.MemZero: (at, off) = Root(i.A!); size = i.Imm; return true;
            case Op.VMaskStore: (at, off) = Root(i.A!, i.Imm); size = SizeOf(i.B!.Ty == Ty.V256 ? Mem.V256 : Mem.V128); return true;
            default: return i.WritesMemory;
        }
    }

    private static bool Clobbers(Inst i, Inst b, long off, long size, HashSet<Inst> escaped)
    {
        if (!Writes(i, out Inst? at, out long wo, out long ws)) return false;
        if (at == null) return !(b.Op == Op.Alloca && !escaped.Contains(b)) && !ReadOnly(b);
        return MayAlias(at, wo, ws, b, off, size, escaped);
    }

    private static bool ReadOnly(Inst b) => b.Op == Op.GlobalAddr && b.Sym!.IsString;

    public static bool Gvn(Function f)
    {
        f.Dominators();
        HashSet<Inst> escaped = Escaped(f);
        var table = new Dictionary<Key, List<Inst>>();
        var avail = new List<MemEntry>?[f.Blocks.Count];
        bool any = false;
        foreach (Block b in f.Blocks)
        {
            // Memory facts flow along edges into blocks with a single predecessor.
            List<MemEntry> mem = b.Preds.Count == 1 && avail[b.Preds[0].Order] is { } from && b != f.Entry && b.Preds[0].Order < b.Order ? [.. from] : [];
            var o = new List<Inst>(b.Insts.Count);
            foreach (Inst i in b.Insts)
            {
                i.ResolveOps();
                if (i.Op == Op.Load && !i.Volatile)
                {
                    var (root, off) = Root(i.A!, i.Imm);
                    int size = SizeOf(i.Mem);
                    MemEntry? hit = null;
                    foreach (MemEntry m in mem)
                        if (m.Off == off && m.Mem == i.Mem && (m.Base == root || (root.Op == Op.GlobalAddr && m.Base.Op == Op.GlobalAddr && m.Base.Sym == root.Sym)) && m.Value.Ty == i.Ty) { hit = m; break; }
                    if (hit != null)
                    {
                        any = true;
                        if (i.Mem is Mem.I8 or Mem.I16 && !(hit.Value.Op == Op.Load && hit.Value.Signed == i.Signed && hit.Value.Mem == i.Mem))
                        {
                            (i.Op, i.A, i.Imm) = (i.Mem == Mem.I8 ? (i.Signed ? Op.SExt8 : Op.ZExt8) : i.Signed ? Op.SExt16 : Op.ZExt16, hit.Value, 0);
                            o.Add(i);
                        }
                        else i.Fwd = hit.Value;
                        continue;
                    }
                    mem.Add(new MemEntry { Base = root, Off = off, Size = size, Mem = i.Mem, Value = i });
                    o.Add(i);
                    continue;
                }
                if (i.WritesMemory)
                {
                    mem.RemoveAll(m => Clobbers(i, m.Base, m.Off, m.Size, escaped));
                    if (i.Op == Op.Store && !i.Volatile && !(i.B!.IsVec && i.Mem < Mem.V128))
                    {
                        var (root, off) = Root(i.A!, i.Imm);
                        mem.Add(new MemEntry { Base = root, Off = off, Size = SizeOf(i.Mem), Mem = i.Mem, Value = i.B! });
                    }
                    if (mem.Count > 64) mem.RemoveRange(0, 32);
                    o.Add(i);
                    continue;
                }
                if (i.IsPure)
                {
                    Inst? x = i.A, y = i.B;
                    var key = new Key(i.Op, i.Ty, x, y, i.C, i.Imm, (object?)i.Sym ?? (object?)i.Fn ?? i.Bits, i.Mem, i.Signed);
                    ref List<Inst>? l = ref CollectionsMarshal.GetValueRefOrAddDefault(table, key, out _);
                    Inst? found = null;
                    if (l != null) foreach (Inst c in l) if (c.Block == b || c.Block.Dominates(b)) { found = c; break; }
                    if (found != null) { i.Fwd = found; any = true; continue; }
                    (l ??= []).Add(i);
                }
                o.Add(i);
            }
            b.Insts = o;
            avail[b.Order] = mem;
        }
        if (any) f.ResolveAll();
        return any;
    }

    // ---- loops ----

    /// <summary>Moves what does not change in a loop in front of it.</summary>
    public static bool Licm(Function f)
    {
        Preheaders(f);
        f.Dominators();
        HashSet<Inst> escaped = Escaped(f);
        bool any = false;
        // Inner loops first: what leaves them can leave the outer ones next.
        var loops = new Dictionary<Block, List<Block>>();
        foreach (Block b in f.Blocks)
            for (Block? h = b.LoopHead; h != null; h = Outer(h))
                (CollectionsMarshal.GetValueRefOrAddDefault(loops, h, out _) ??= []).Add(b);
        foreach (Block head in f.Blocks.Where(loops.ContainsKey).OrderByDescending(h => h.LoopDepth).ThenBy(h => h.Order).ToList())
        {
            List<Block> body = loops[head];
            var inside = body.ToHashSet();
            Block? pre = null;
            foreach (Block p in head.Preds) if (!inside.Contains(p)) pre = pre == null ? p : head;
            if (pre == null || pre == head || pre.Term.Op != Op.Br) continue;
            var writes = new List<Inst>();
            foreach (Block b in body) foreach (Inst i in b.Insts) if (i.WritesMemory) writes.Add(i);
            var latches = head.Preds.Where(inside.Contains).ToList();
            foreach (Block b in f.Blocks)
            {
                if (!inside.Contains(b)) continue;
                bool always = latches.All(b.Dominates) && body.All(x => x == b || b.Dominates(x) || !Leaves(x, inside));
                for (int k = 0; k < b.Insts.Count; k++)
                {
                    Inst i = b.Insts[k];
                    bool ok = Speculable(i) && i.Op != Op.LabelAddr;
                    if (!ok && i is { Op: Op.Load, Volatile: false })
                    {
                        var (root, off) = Root(i.A!, i.Imm);
                        bool valid = always || (Object(root) && off >= 0 && off + SizeOf(i.Mem) <= (root.Op == Op.Alloca ? root.Imm : root.Sym!.Ty.Size));
                        ok = valid && !writes.Exists(w => Clobbers(w, root, off, SizeOf(i.Mem), escaped));
                    }
                    if (!ok || !Out(i.A) || !Out(i.B) || !Out(i.C)) continue;
                    b.Insts.RemoveAt(k--);
                    i.Block = pre;
                    pre.Insts.Insert(pre.Insts.Count - 1, i);
                    any = true;
                }
            }
            bool Out(Inst? x) => x == null || !inside.Contains(x.Block);
        }
        return any;

        static bool Leaves(Block x, HashSet<Block> inside)
        {
            foreach (Block s in x.Succs) if (!inside.Contains(s)) return true;
            return x.Succs.Length == 0;
        }

        Block? Outer(Block h)
        {
            // The loop around h: the one whose header is the nearest dominating header that h is inside of.
            return OuterOf(f, h);
        }
    }

    private static Block? OuterOf(Function f, Block h)
    {
        for (Block? d = h.Idom; d != null; d = d == f.Entry ? null : d.Idom)
        {
            // d heads a loop that contains h: some back edge of d is reachable from h, which the depth tells.
            if (d.LoopHead == d && d.LoopDepth < h.LoopDepth && Contains(d, h)) return d;
        }
        return null;
    }

    private static bool Contains(Block head, Block b)
    {
        var seen = new HashSet<Block> { head };
        var work = new Stack<Block>();
        foreach (Block p in head.Preds) if (head.Dominates(p)) work.Push(p);
        while (work.TryPop(out Block? x))
        {
            if (!seen.Add(x)) continue;
            if (x == b) return true;
            foreach (Block p in x.Preds) work.Push(p);
        }
        return b == head;
    }

    /// <summary>Gives every loop one entering edge, from a block of its own.</summary>
    public static void Preheaders(Function f)
    {
        f.Rebuild();
        f.Dominators();
        bool any = false;
        foreach (Block h in f.Blocks.ToArray())
        {
            if (!h.Preds.Exists(h.Dominates) || h == f.Entry) continue;
            var outside = h.Preds.Where(p => !h.Dominates(p)).ToList();
            if (outside.Count == 0 || outside.Exists(p => p.Term.Op == Op.IndirectBr) || (outside.Count == 1 && outside[0].Term.Op == Op.Br)) continue;
            Block pre = f.NewBlock();
            foreach (Inst p in h.Insts)
            {
                if (p.Op != Op.Phi) break;
                Inst v;
                if (outside.Count == 1) v = p.Args![h.Preds.IndexOf(outside[0])];
                else v = pre.Add(new Inst(Op.Phi, p.Ty) { Args = [.. outside.Select(x => p.Args![h.Preds.IndexOf(x)])] });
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
            any = true;
        }
        if (any) f.Rebuild();
    }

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
                var now = new List<Block>(s.Preds);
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

    /// <summary>An indirect jump cannot do moves for the one target it takes: the phis there go through memory.</summary>
    public static void DemoteLabelPhis(Function f)
    {
        if (!f.HasLabels) return;
        foreach (Block b in f.Blocks)
        {
            if (b.Insts[0].Op != Op.Phi || !b.Preds.Exists(p => p.Term.Op == Op.IndirectBr)) continue;
            int n = 0;
            while (b.Insts[n].Op == Op.Phi) n++;
            for (int k = 0; k < n; k++)
            {
                Inst p = b.Insts[k];
                Mem m = p.Ty switch { Ty.I32 => Mem.I32, Ty.I64 => Mem.I64, Ty.F32 => Mem.F32, _ => Mem.F64 };
                var slot = new Inst(Op.Alloca, Ty.I64) { Imm = 8, Align = 8, Block = f.Entry };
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
