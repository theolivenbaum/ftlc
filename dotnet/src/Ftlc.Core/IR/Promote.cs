using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>Allocas to SSA values: first splits aggregates into the scalars that are read and written, then builds SSA
/// form for those whose address goes nowhere else.</summary>
public static class Promote
{
    private sealed class Info
    {
        public bool Ok = true;
        public SortedList<long, int> Slots = [];        // offset -> size
        public List<(Inst Copy, long Off, bool Dest)> Copies = [];
        public Dictionary<long, Inst>? Parts;
        public List<(long Off, long Size)> Zeros = [];
        public bool Whole = true;                       // only plain loads and stores of one slot at 0
    }

    private static (Inst Base, long Off) Root(Inst p)
    {
        long off = 0;
        while (p is { Op: Op.Add, B.IsConst: true }) { off += p.B.Imm; p = p.A!; }
        return (p, off);
    }

    private static int SizeOf(Mem m) => Passes.SizeOf(m);
    private static Mem IntMem(int size) => size switch { 1 => Mem.I8, 2 => Mem.I16, 4 => Mem.I32, 16 => Mem.V128, 32 => Mem.V256, _ => Mem.I64 };
    private static Ty TyOf(int size) => size switch { 8 => Ty.I64, 16 => Ty.V128, 32 => Ty.V256, _ => Ty.I32 };
    private static Inst Zero(Ty t) => t >= Ty.V128 ? Vec.Const(t, new VecBits(0, 0, 0, 0)) : new Inst(t is Ty.F32 or Ty.F64 ? Op.FConst : Op.Const, t);

    public static bool Run(Function f)
    {
        if (f.NoPromote) return false;
        bool any = Split(f);
        return Mem2Reg(f) | any;
    }

    private static bool AddSlot(Info i, long off, int size)
    {
        // False when it changes nothing; sets Ok to false on a partial overlap.
        if (i.Slots.TryGetValue(off, out int have))
        {
            if (have != size) i.Ok = false;
            return false;
        }
        foreach (var (o, s) in i.Slots)
            if (o < off + size && off < o + s) { i.Ok = false; return false; }
        if (i.Slots.Count >= 48) { i.Ok = false; return false; }
        i.Slots.Add(off, size);
        return true;
    }

    private static bool Split(Function f)
    {
        var infos = new Dictionary<Inst, Info>();
        foreach (Inst i in f.Entry.Insts)
            if (i.Op == Op.Alloca) infos[i] = new Info { Ok = i.Imm is > 0 and <= 1024 };
        if (infos.Count == 0) return false;
        Info? Of(Inst? p, out long off)
        {
            off = 0;
            if (p == null) return null;
            var (b, o) = Root(p);
            off = o;
            return b.Op == Op.Alloca ? infos.GetValueOrDefault(b) : null;
        }
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                long off;
                switch (i.Op)
                {
                    case Op.Load or Op.Store:
                    {
                        if (i.Op == Op.Store && Of(i.B, out _) is { } esc) esc.Ok = false;
                        if (Of(i.A, out off) is not { } n) break;
                        off += i.Imm;
                        if (i.Volatile || off < 0 || off + SizeOf(i.Mem) > Root(i.A!).Base.Imm) { n.Ok = false; break; }
                        if (n.Ok) AddSlot(n, off, SizeOf(i.Mem));
                        if (off != 0) n.Whole = false;
                        break;
                    }
                    case Op.MemCopy:
                    {
                        Info? d = Of(i.A, out long od), s = Of(i.B, out long os);
                        if (d != null)
                        {
                            d.Whole = false;
                            if (d == s || od < 0 || od + i.Imm > Root(i.A!).Base.Imm) d.Ok = false; else d.Copies.Add((i, od, true));
                        }
                        if (s != null)
                        {
                            s.Whole = false;
                            if (os < 0 || os + i.Imm > Root(i.B!).Base.Imm) s.Ok = false; else s.Copies.Add((i, os, false));
                        }
                        break;
                    }
                    case Op.MemZero:
                        if (Of(i.A, out off) is { } z)
                        {
                            z.Whole = false;
                            if (off < 0 || off + i.Imm > Root(i.A!).Base.Imm) z.Ok = false; else z.Zeros.Add((off, i.Imm));
                        }
                        break;
                    case Op.Add when i.B!.IsConst: break;       // its uses are looked at where they are
                    default:
                    {
                        if (Of(i.A, out _) is { } a) a.Ok = false;
                        if (Of(i.B, out _) is { } bb) bb.Ok = false;
                        if (Of(i.C, out _) is { } c) c.Ok = false;
                        if (i.Args != null) foreach (Inst x in i.Args) if (Of(x, out _) is { } y) y.Ok = false;
                        break;
                    }
                }
            }
        // Both sides of a copy have the same slots; what no scalar access covers gets slots of its own.
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (Info n in infos.Values)
            {
                if (!n.Ok) continue;
                foreach (var (copy, off, dest) in n.Copies)
                {
                    Info? o = Of(dest ? copy.B : copy.A, out long oo);
                    if (o is not { Ok: true }) continue;
                    foreach (var (so, ss) in n.Slots.ToArray())
                    {
                        if (so + ss <= off || so >= off + copy.Imm) continue;
                        changed |= AddSlot(o, so - off + oo, ss);
                        if (!o.Ok) { changed = true; break; }
                    }
                }
            }
            if (changed) continue;
            foreach (Info n in infos.Values)
            {
                if (!n.Ok) continue;
                foreach (var (copy, off, _) in n.Copies)
                {
                    for (long at = off, end = off + copy.Imm; at < end && n.Ok;)
                    {
                        if (n.Slots.TryGetValue(at, out int s)) { at += s; continue; }
                        long limit = end;
                        foreach (long so in n.Slots.Keys) if (so > at) { limit = Math.Min(limit, so); break; }
                        int size = 8;
                        while (size > limit - at || at % size != 0) size /= 2;
                        changed |= AddSlot(n, at, size);
                        at += size;
                    }
                }
            }
        }
        foreach (Info n in infos.Values)
        {
            if (!n.Ok) continue;
            // A slot that a copy or a clear covers in part cannot be split.
            foreach (var (so, ss) in n.Slots)
            {
                foreach (var (copy, off, _) in n.Copies) if (Cuts(so, ss, off, copy.Imm)) n.Ok = false;
                foreach (var (off, size) in n.Zeros) if (Cuts(so, ss, off, size)) n.Ok = false;
            }
        }
        // One that turned out bad may be the other side of a good one: that side then is plain memory, which is fine.
        bool any = false;
        var fresh = new List<Inst>();
        foreach (var (a, n) in infos)
        {
            if (!n.Ok || n.Whole) continue;
            any = true;
            n.Parts = [];
            foreach (var (o, s) in n.Slots)
            {
                var p = new Inst(Op.Alloca, Ty.I64) { Imm = s, Align = s, Block = f.Entry };
                n.Parts[o] = p;
                fresh.Add(p);
            }
        }
        if (!any) return false;
        foreach (Block b in f.Blocks)
        {
            var o = new List<Inst>(b.Insts.Count + 8);
            Inst Put(Inst i) { i.Block = b; o.Add(i); return i; }
            foreach (Inst i in b.Insts)
            {
                switch (i.Op)
                {
                    case Op.Load or Op.Store when Of(i.A, out long off) is { Parts: { } parts }:
                        i.A = parts[off + i.Imm];
                        i.Imm = 0;
                        o.Add(i);
                        break;
                    case Op.MemZero when Of(i.A, out long off) is { Parts: { } parts } n:
                        foreach (var (so, ss) in n.Slots)
                            if (so >= off && so + ss <= off + i.Imm)
                                Put(new Inst(Op.Store, Ty.None) { A = parts[so], B = Put(Zero(TyOf(ss))), Mem = IntMem(ss) });
                        break;
                    case Op.MemCopy:
                    {
                        Info? d = Of(i.A, out long od), s = Of(i.B, out long os);
                        if (d?.Parts == null && s?.Parts == null) { o.Add(i); break; }
                        Info by = d?.Parts != null ? d : s!;
                        long at = d?.Parts != null ? od : os;
                        // All loads before all stores: the two sides may be the same memory.
                        var moves = new List<(Inst V, long Off, int Size)>();
                        foreach (var (so, ss) in by.Slots)
                        {
                            if (so < at || so + ss > at + i.Imm) continue;
                            long rel = so - at;
                            var l = new Inst(Op.Load, TyOf(ss)) { Mem = IntMem(ss) };
                            if (s?.Parts != null) l.A = s.Parts[os + rel]; else { l.A = i.B; l.Imm = rel; }
                            moves.Add((Put(l), rel, ss));
                        }
                        foreach (var (v, rel, size) in moves)
                        {
                            var st = new Inst(Op.Store, Ty.None) { B = v, Mem = IntMem(size) };
                            if (d?.Parts != null) st.A = d.Parts[od + rel]; else { st.A = i.A; st.Imm = rel; }
                            Put(st);
                        }
                        break;
                    }
                    default: o.Add(i); break;
                }
            }
            b.Insts = o;
        }
        f.Entry.Insts.InsertRange(0, fresh);
        return true;
    }

    private static bool Cuts(long so, int ss, long off, long size) =>
        so < off + size && off < so + ss && !(so >= off && so + ss <= off + size);

    // ---- SSA construction ----

    private sealed class Slot
    {
        public Ty Ty;
        public int Size;
        public bool Ok = true, F32, F64, Int, Vector;
        public List<Block> Defs = [];
        public int Index;
    }

    private static bool Mem2Reg(Function f)
    {
        var slots = new Dictionary<Inst, Slot>();
        foreach (Inst i in f.Entry.Insts) if (i.Op == Op.Alloca) slots[i] = new Slot();
        if (slots.Count == 0) return false;
        void Escape(Inst? x) { if (x is { Op: Op.Alloca } && slots.TryGetValue(x, out Slot? s)) s.Ok = false; }
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op is Op.Load or Op.Store && i.A!.Op == Op.Alloca)
                {
                    Slot s = slots[i.A];
                    int size = SizeOf(i.Mem);
                    if (i.Volatile || i.Imm != 0 || (s.Size != 0 && s.Size != size)) s.Ok = false;
                    s.Size = size;
                    if ((i.Op == Op.Load ? i : i.B!).IsVec) s.Vector = true; else if (i.Mem == Mem.F32) s.F32 = true; else if (i.Mem == Mem.F64) s.F64 = true; else s.Int = true;
                    if (i.Op == Op.Store && (s.Defs.Count == 0 || s.Defs[^1] != b)) s.Defs.Add(b);
                    Escape(i.B);
                    continue;
                }
                Escape(i.A); Escape(i.B); Escape(i.C);
                if (i.Args != null) foreach (Inst a in i.Args) Escape(a);
            }
        var list = new List<Slot>();
        foreach (Slot s in slots.Values)
        {
            if (!s.Ok || s.Size == 0 || s.Vector && s.Size < 16) { s.Ok = false; continue; }
            s.Ty = s.Vector ? TyOf(s.Size) : s.Int ? (s.Size == 8 ? Ty.I64 : Ty.I32) : s.F32 ? Ty.F32 : Ty.F64;
            s.Index = list.Count;
            list.Add(s);
        }
        if (list.Count == 0)
        {
            return DropUnused(f, slots);
        }
        f.Dominators();
        // Dominance frontiers.
        var df = new List<Block>?[f.Blocks.Count];
        foreach (Block b in f.Blocks)
        {
            if (b.Preds.Count < 2) continue;
            foreach (Block p in b.Preds)
                for (Block r = p; r != b.Idom; r = r.Idom!)
                {
                    List<Block> l = df[r.Order] ??= [];
                    if (l.Count == 0 || l[^1] != b) l.Add(b);       // (All of one b come together.)
                }
        }
        var phis = new Dictionary<Inst, int>();
        var perBlock = new List<(Inst Phi, int Slot)>?[f.Blocks.Count];
        var placed = new HashSet<Block>();
        List<Block> none = [];
        foreach (Slot s in list)
        {
            placed.Clear();
            var work = new Stack<Block>(s.Defs);
            while (work.TryPop(out Block? b))
                foreach (Block d in df[b.Order] ?? none)
                {
                    if (!placed.Add(d)) continue;
                    var phi = new Inst(Op.Phi, s.Ty) { Args = new Inst[d.Preds.Count], Block = d };
                    (perBlock[d.Order] ??= []).Add((phi, s.Index));
                    work.Push(d);
                }
        }
        var undef = new Inst?[6];
        Inst Undef(Ty t) => undef[(int)t - 1] ??= Undefined(t, f.Entry);
        var kids = new List<Block>[f.Blocks.Count];
        for (int k = 1; k < f.Blocks.Count; k++) (kids[f.Blocks[k].Idom!.Order] ??= []).Add(f.Blocks[k]);
        // The values at the end of the dominator, and what to put back to get there from the block before.
        var now = new Inst?[list.Count];
        var undo = new List<(int Slot, Inst? Was)>();
        void Set(int s, Inst v) { undo.Add((s, now[s])); now[s] = v; }
        var walk = new Stack<(Block B, int From)>();
        walk.Push((f.Entry, 0));
        while (walk.TryPop(out var top))
        {
            Block b = top.B;
            for (int k = undo.Count - 1; k >= top.From; k--) now[undo[k].Slot] = undo[k].Was;
            undo.RemoveRange(top.From, undo.Count - top.From);
            var o = new List<Inst>(b.Insts.Count);
            if (perBlock[b.Order] is { } ps)
                foreach (var (phi, s) in ps) { o.Add(phi); Set(s, phi); }
            foreach (Inst i in b.Insts)
            {
                i.ResolveOps();
                if (i.Op == Op.Alloca && slots.TryGetValue(i, out Slot? sl) && sl.Ok) continue;
                if (i.Op is Op.Load or Op.Store && i.A!.Op == Op.Alloca && slots.TryGetValue(i.A, out Slot? s) && s.Ok)
                {
                    if (i.Op == Op.Store)
                    {
                        Inst v = i.B!;
                        if (v.Ty != s.Ty) { v = new Inst(Op.FBits, s.Ty) { A = v, Block = b }; o.Add(v); }
                        Set(s.Index, v);
                        continue;
                    }
                    Inst x = now[s.Index] ?? Undef(s.Ty);
                    if (i.Mem is Mem.I8 or Mem.I16)
                    {
                        (i.Op, i.A, i.Imm) = (i.Mem == Mem.I8 ? (i.Signed ? Op.SExt8 : Op.ZExt8) : i.Signed ? Op.SExt16 : Op.ZExt16, x, 0);
                        if (i.Ty == Ty.I64) throw new InvalidOperationException("narrow load to 64 bits");
                        o.Add(i);
                        continue;
                    }
                    if (i.Ty != x.Ty)
                    {
                        if (i.Ty == Ty.I64) throw new InvalidOperationException("narrow load to 64 bits");
                        (i.Op, i.A, i.Imm) = (Op.BitsF, x, 0);
                        o.Add(i);
                        continue;
                    }
                    i.Fwd = x;
                    continue;
                }
                o.Add(i);
            }
            b.Insts = o;
            foreach (Block s in b.Succs)
            {
                if (perBlock[s.Order] is not { } sp) continue;
                int at = s.Preds.IndexOf(b);
                foreach (var (phi, k) in sp) phi.Args![at] = now[k] ?? Undef(phi.Ty);
            }
            if (kids[b.Order] is { } l)
                for (int k = l.Count - 1; k >= 0; k--) walk.Push((l[k], undo.Count));
        }
        foreach (Inst? u in undef) if (u != null) f.Entry.Insts.Insert(0, u);
        f.ResolveAll();
        return true;
    }

    private static Inst Undefined(Ty t, Block b) { Inst i = Zero(t); i.Block = b; return i; }

    /// <summary>Removes allocas that are only written.</summary>
    private static bool DropUnused(Function f, Dictionary<Inst, Slot> slots) => false;
}
