using System.Runtime.InteropServices;
using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>Allocas to SSA values: first splits aggregates into the scalars that are read and written, then builds SSA
/// form for those whose address goes nowhere else.</summary>
public static class Promote
{
    private sealed class Info
    {
        public bool Ok = true;
        public int Align;
        public SortedList<long, int> Slots = [];        // offset -> size
        public List<(Inst Copy, long Off, bool Dest)> Copies = [];
        public Dictionary<long, Inst>? Parts;
        public List<(long Off, long Size)> Zeros = [];
        public List<(long Off, int Size)> All = [];
        public Dictionary<long, int>? Gain;             // of words that are read and written as a whole and in parts: what splitting costs more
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
        bool any = Pointed.Run(f);
        any |= Split(f);
        return Mem2Reg(f) | any;
    }

    private static bool AddSlot(Info i, long off, int size)
    {
        // False when it changes nothing; sets Ok to false on a partial overlap. Of an integer and its parts, the parts are the slots,
        // but for the words that are to stay whole.
        if (size < 8 && i.Gain != null && i.Gain.ContainsKey(off & ~7))
        {
            // From the other side of a copy.
            i.Gain.Remove(off & ~7);
            foreach (var (o, s) in i.All) if ((o & ~7) == (off & ~7)) AddSlot(i, o, s);
            AddSlot(i, off, size);
            return i.Ok;
        }
        if (i.Slots.TryGetValue(off, out int have) && have == size) return false;
        long from = off, to = off + size;
        int inside = 0;
        foreach (var (o, s) in i.Slots)
        {
            if (o >= off + size || off >= o + s) continue;
            if (s > 8 || size > 8) { i.Ok = false; return false; }
            if (o <= off && off + size <= o + s) (from, to) = (o, o + s);
            else if (o < off || o + s > off + size) { i.Ok = false; return false; }
            else inside++;
        }
        if (inside == 0 && from == off && to == off + size)
        {
            if (i.Slots.Count >= 48) { i.Ok = false; return false; }
            i.Slots.Add(off, size);
            return true;
        }
        bool more = false;
        if (inside == 0) { i.Slots.Remove(from); i.Slots.Add(off, size); more = true; }
        int parts = 0;
        for (long at = from; at < to; parts++)
        {
            if (i.Slots.TryGetValue(at, out int s)) { at += s; continue; }
            long limit = to;
            foreach (long so in i.Slots.Keys) if (so > at) { limit = Math.Min(limit, so); break; }
            int n = 4;
            while (n > limit - at || at % n != 0) n /= 2;
            i.Slots.Add(at, n);
            more = true;
            at += n;
        }
        i.Whole = false;
        if (parts > 4 || i.Slots.Count > 48) i.Ok = false;
        return more && i.Ok;
    }

    /// <summary>Whether a word is worth taking apart: an instruction or three for each use of the whole, or as many for each of a part.</summary>
    private static void Weigh(Info n)
    {
        if (n.Gain == null) return;
        foreach (var (word, gain) in n.Gain.ToArray())
        {
            bool whole = false, parts = false, cut = gain <= 0;
            foreach (var (o, s) in n.All)
            {
                if (o >= word + 8 || word >= o + s) continue;
                if (o == word && s == 8) whole = true; else parts = true;
                cut |= Cuts(o, s, word, 8);
            }
            foreach (var (copy, off, _) in n.Copies) cut |= Cuts(word, 8, off, copy.Imm);
            foreach (var (off, size) in n.Zeros) cut |= Cuts(word, 8, off, size);
            if (cut || !whole || !parts) n.Gain.Remove(word);
        }
        if (n.Gain.Count == 0) n.Gain = null; else n.Whole = false;
    }

    private static Ty IntTy(Ty t) => t switch { Ty.F64 => Ty.I64, Ty.F32 => Ty.I32, _ => t };

    /// <summary>A load of several slots: puts their values together. The instruction itself makes the result.</summary>
    private static void Together(Inst i, Info n, long off, Func<Inst, Inst> put)
    {
        Ty t = IntTy(i.Ty);
        int size = SizeOf(i.Mem), full = t == Ty.I64 ? 8 : 4;
        Inst? all = null;
        for (int at = 0; at < size;)
        {
            int s = n.Slots[off + at];
            bool signed = i.Signed && at + s == size && size < full;
            Inst v = put(new Inst(Op.Load, Ty.I32) { A = n.Parts![off + at], Mem = IntMem(s), Signed = signed });
            if (t == Ty.I64) v = put(new Inst(signed ? Op.SExt : Op.ZExt, t) { A = v });
            if (at > 0) v = put(new Inst(Op.Shl, t) { A = v, B = put(new Inst(Op.Const, Ty.I32) { Imm = at * 8 }) });
            at += s;
            if (all == null) { all = v; continue; }
            if (at < size || t != i.Ty) { all = put(new Inst(Op.Or, t) { A = all, B = v }); continue; }
            (i.Op, i.A, i.B) = (Op.Or, all, v);
        }
        if (i.Op == Op.Load) (i.Op, i.A) = (Op.BitsF, all);
        (i.Mem, i.Imm, i.Signed, i.Tag) = (default, 0, false, 0);
        put(i);
    }

    /// <summary>A load of a part of a slot.</summary>
    private static void Part(Inst i, Inst slot, int at, Func<Inst, Inst> put)
    {
        Inst v = put(new Inst(Op.Load, Ty.I64) { A = slot, Mem = Mem.I64 });
        if (at > 0) v = put(new Inst(Op.Shr, Ty.I64) { A = v, B = put(new Inst(Op.Const, Ty.I32) { Imm = at * 8 }) });
        if (i.Mem != Mem.I32) v = put(new Inst(Op.Trunc, Ty.I32) { A = v });
        (i.Op, i.A) = (i.Mem switch { Mem.I8 => i.Signed ? Op.SExt8 : Op.ZExt8, Mem.I16 => i.Signed ? Op.SExt16 : Op.ZExt16, Mem.F32 => Op.BitsF, _ => Op.Trunc }, v);
        (i.Mem, i.Imm, i.Signed, i.Tag) = (default, 0, false, 0);
        put(i);
    }

    /// <summary>A store to a part of a slot.</summary>
    private static void Into(Inst i, Inst slot, int at, Func<Inst, Inst> put)
    {
        Inst v = i.B!;
        if (i.Mem == Mem.F32) v = put(new Inst(Op.FBits, Ty.I32) { A = v });
        else if (i.Mem is Mem.I8 or Mem.I16) v = put(new Inst(i.Mem == Mem.I8 ? Op.ZExt8 : Op.ZExt16, Ty.I32) { A = v });
        v = put(new Inst(Op.ZExt, Ty.I64) { A = v });
        if (at > 0) v = put(new Inst(Op.Shl, Ty.I64) { A = v, B = put(new Inst(Op.Const, Ty.I32) { Imm = at * 8 }) });
        Inst old = put(new Inst(Op.Load, Ty.I64) { A = slot, Mem = Mem.I64 });
        ulong mask = (1ul << SizeOf(i.Mem) * 8) - 1;
        old = put(new Inst(Op.And, Ty.I64) { A = old, B = put(new Inst(Op.Const, Ty.I64) { Imm = (long)~(mask << at * 8) }) });
        put(new Inst(Op.Store, Ty.None) { A = slot, B = put(new Inst(Op.Or, Ty.I64) { A = old, B = v }), Mem = Mem.I64 });
    }

    /// <summary>A store to several slots.</summary>
    private static void Apart(Inst i, Info n, long off, Func<Inst, Inst> put)
    {
        Inst v = i.B!;
        Ty t = IntTy(v.Ty);
        if (t != v.Ty) v = put(new Inst(Op.FBits, t) { A = v });
        int size = SizeOf(i.Mem);
        for (int at = 0; at < size;)
        {
            int s = n.Slots[off + at];
            Inst x = at == 0 ? v : put(new Inst(Op.Shr, t) { A = v, B = put(new Inst(Op.Const, Ty.I32) { Imm = at * 8 }) });
            if (t == Ty.I64) x = put(new Inst(Op.Trunc, Ty.I32) { A = x });
            put(new Inst(Op.Store, Ty.None) { A = n.Parts![off + at], B = x, Mem = IntMem(s) });
            at += s;
        }
    }

    /// <summary>Marks the locals that are not only read and written as a whole.</summary>
    private static bool Pieces(Function f)
    {
        foreach (Inst i in f.Entry.Insts) if (i.Op == Op.Alloca) (i.Mark, i.Num) = (false, 0);
        bool any = false;
        void Other(Inst? x) { if (x is { Op: Op.Alloca }) any = x.Mark = true; }
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op is not (Op.Load or Op.Store) || i.Imm != 0) Other(i.A);
                else if (i.A is { Op: Op.Alloca } a0)
                {
                    int size = SizeOf(i.Mem);
                    if (a0.Num == 0) a0.Num = size; else if (a0.Num != size) Other(a0);
                }
                Other(i.B); Other(i.C);
                if (i.Args != null) foreach (Inst a in i.Args) Other(a);
            }
        return any;
    }

    private static bool Split(Function f)
    {
        if (!Pieces(f)) return false;
        var infos = new Dictionary<Inst, Info>();
        foreach (Inst i in f.Entry.Insts)
            if (i.Op == Op.Alloca && i.Mark) infos[i] = new Info { Ok = i.Imm is > 0 and <= 1024, Align = i.Align };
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
                        int size = SizeOf(i.Mem);
                        if (!n.All.Contains((off, size))) n.All.Add((off, size));
                        if (size <= 8 && (size < 8 || (off & 7) == 0))
                        {
                            n.Gain ??= [];
                            n.Gain[off & ~7] = n.Gain.GetValueOrDefault(off & ~7) + (size < 8 ? i.Op == Op.Load ? -1 : -4 : i.Op == Op.Load ? 3 : i.B!.IsConst ? 0 : 2);
                        }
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
        foreach (Info n in infos.Values)
        {
            Weigh(n);
            foreach (var (off, size) in n.All) if (n.Ok) AddSlot(n, n.Gain != null && size < 8 && n.Gain.ContainsKey(off & ~7) ? off & ~7 : off, n.Gain != null && n.Gain.ContainsKey(off & ~7) ? 8 : size);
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
                        // A variable of a vector type stays whole: its parts would meet again only in memory.
                        int size = n.Align >= 32 && Ftlc.Target.Current.Arch == Arch.X64 ? 32 : n.Align >= 16 && Ftlc.Target.Current.Arch is (Arch.X64 or Arch.A64) ? 16 : 8;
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
            var o = new InstList(b.Insts.Count + 8);
            Inst Put(Inst i) { i.Block = b; o.Add(i); return i; }
            foreach (Inst i in b.Insts)
            {
                switch (i.Op)
                {
                    case Op.Load or Op.Store when Of(i.A, out long off) is { Parts: { } parts } n:
                        if (n.Gain != null && SizeOf(i.Mem) < 8 && n.Gain.ContainsKey(off + i.Imm & ~7))
                        {
                            Inst word = parts[off + i.Imm & ~7];
                            if (i.Op == Op.Load) Part(i, word, (int)(off + i.Imm & 7), Put); else Into(i, word, (int)(off + i.Imm & 7), Put);
                            break;
                        }
                        if (n.Slots[off + i.Imm] != SizeOf(i.Mem))
                        {
                            if (i.Op == Op.Load) Together(i, n, off + i.Imm, Put); else Apart(i, n, off + i.Imm, Put);
                            break;
                        }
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
        public Inst Of = null!;
        public Ty Ty;
        public int Size;
        public bool Ok, F32, F64, Int, Vector;
        public int Index;
        public int Last;                // of the blocks that write it
    }

    /// <summary>Lists of numbers, one for each block, in arrays that are used again.</summary>
    private struct Chains()
    {
        private int[] _head = [], _tail = [];
        private readonly List<(int What, int Next)> _all = [];

        public void Clear(int n)
        {
            if (_head.Length < n) (_head, _tail) = (new int[n + n / 4], new int[n + n / 4]);
            Array.Fill(_head, -1, 0, n);
            _all.Clear();
        }

        public readonly void Add(int to, int what)
        {
            if (_head[to] < 0) _head[to] = _all.Count;
            else CollectionsMarshal.AsSpan(_all)[_tail[to]].Next = _all.Count;
            _tail[to] = _all.Count;
            _all.Add((what, -1));
        }

        public readonly int First(int of) => _head[of];
        public readonly int Last(int of) => _head[of] < 0 ? -1 : _all[_tail[of]].What;
        public readonly (int What, int Next) this[int at] => _all[at];
    }

    /// <summary>What <see cref="Mem2Reg"/> needs, once for each thread.</summary>
    private sealed class Scratch
    {
        [ThreadStatic] private static Scratch? _mine;
        public static Scratch Mine => _mine ??= new();
        public readonly List<Slot> Slots = [];
        public int Count;
        public Chains Defs = new(), Frontier = new(), Phis = new(), Kids = new();
        public readonly List<Inst> Phi = [];
        public readonly List<int> Of = [];
        public readonly Stack<int> Work = new();
        public int[] Placed = [];
        public Inst?[] Now = [];
        public readonly List<(int Slot, Inst? Was)> Undo = [];
        public readonly Stack<(Block B, int From)> Walk = new();

        public Slot? Get(Inst a) => (uint)a.Num < (uint)Count && Slots[a.Num] is var s && s.Of == a ? s : null;
    }

    private static bool Mem2Reg(Function f)
    {
        Scratch t = Scratch.Mine;
        t.Count = 0;
        foreach (Inst i in f.Entry.Insts)
            if (i.Op == Op.Alloca)
            {
                if (t.Count == t.Slots.Count) t.Slots.Add(new Slot());
                Slot s = t.Slots[i.Num = t.Count++];
                (s.Of, s.Ok, s.Size, s.F32, s.F64, s.Int, s.Vector, s.Last) = (i, true, 0, false, false, false, false, -1);
            }
        if (t.Count == 0) return false;
        t.Defs.Clear(t.Count);
        void Escape(Inst? x) { if (x is { Op: Op.Alloca } && t.Get(x) is { } s) s.Ok = false; }
        for (int n = 0; n < f.Blocks.Count; n++)
            foreach (Inst i in f.Blocks[n].Insts)
            {
                if (i.Op is Op.Load or Op.Store && i.A!.Op == Op.Alloca)
                {
                    Slot s = t.Get(i.A)!;
                    int size = SizeOf(i.Mem);
                    if (i.Volatile || i.Imm != 0 || (s.Size != 0 && s.Size != size)) s.Ok = false;
                    s.Size = size;
                    if ((i.Op == Op.Load ? i : i.B!).IsVec) s.Vector = true; else if (i.Mem == Mem.F32) s.F32 = true; else if (i.Mem == Mem.F64) s.F64 = true; else s.Int = true;
                    if (i.Op == Op.Store && s.Last != n) t.Defs.Add(i.A.Num, s.Last = n);
                    Escape(i.B);
                    continue;
                }
                Escape(i.A); Escape(i.B); Escape(i.C);
                if (i.Args != null) foreach (Inst a in i.Args) Escape(a);
            }
        int count = 0;
        for (int k = 0; k < t.Count; k++)
        {
            Slot s = t.Slots[k];
            if (!s.Ok || s.Size == 0 || s.Vector && s.Size < 16) { s.Ok = false; continue; }
            s.Ty = s.Vector ? TyOf(s.Size) : s.Int ? (s.Size == 8 ? Ty.I64 : Ty.I32) : s.F32 ? Ty.F32 : Ty.F64;
            s.Index = count++;
        }
        if (count == 0) return false;
        f.Dominators();
        int blocks = f.Blocks.Count;
        // Dominance frontiers.
        t.Frontier.Clear(blocks);
        foreach (Block b in f.Blocks)
        {
            if (b.Preds.Count < 2) continue;
            foreach (Block p in b.Preds)
                for (Block r = p; r != b.Idom; r = r.Idom!)
                    if (t.Frontier.Last(r.Order) != b.Order) t.Frontier.Add(r.Order, b.Order);       // (All of one b come together.)
        }
        t.Phis.Clear(blocks);
        t.Phi.Clear();
        t.Of.Clear();
        if (t.Placed.Length < blocks) t.Placed = new int[blocks + blocks / 4];
        Array.Clear(t.Placed, 0, blocks);
        for (int k = 0; k < t.Count; k++)
        {
            Slot s = t.Slots[k];
            if (!s.Ok) continue;
            for (int d = t.Defs.First(k); d >= 0; d = t.Defs[d].Next) t.Work.Push(t.Defs[d].What);
            while (t.Work.TryPop(out int b))
                for (int e = t.Frontier.First(b); e >= 0; e = t.Frontier[e].Next)
                {
                    int d = t.Frontier[e].What;
                    if (t.Placed[d] == k + 1) continue;
                    t.Placed[d] = k + 1;
                    t.Phis.Add(d, t.Phi.Count);
                    t.Phi.Add(new Inst(Op.Phi, s.Ty) { Args = new Inst[f.Blocks[d].Preds.Count], Block = f.Blocks[d] });
                    t.Of.Add(s.Index);
                    t.Work.Push(d);
                }
        }
        var undef = new Inst?[6];
        Inst Undef(Ty ty) => undef[(int)ty - 1] ??= Undefined(ty, f.Entry);
        t.Kids.Clear(blocks);
        for (int k = blocks - 1; k > 0; k--) t.Kids.Add(f.Blocks[k].Idom!.Order, k);
        // The values at the end of the dominator, and what to put back to get there from the block before.
        if (t.Now.Length < count) t.Now = new Inst?[count + count / 4];
        Inst?[] now = t.Now;
        Array.Clear(now, 0, count);
        List<(int Slot, Inst? Was)> undo = t.Undo;
        undo.Clear();
        void Set(int s, Inst v) { undo.Add((s, now[s])); now[s] = v; }
        t.Walk.Push((f.Entry, 0));
        while (t.Walk.TryPop(out var top))
        {
            Block b = top.B;
            for (int k = undo.Count - 1; k >= top.From; k--) now[undo[k].Slot] = undo[k].Was;
            undo.RemoveRange(top.From, undo.Count - top.From);
            int phis = 0;
            for (int e = t.Phis.First(b.Order); e >= 0; e = t.Phis[e].Next, phis++) Set(t.Of[t.Phis[e].What], t.Phi[t.Phis[e].What]);
            // In place: what goes is at least as much as what comes.
            Span<Inst> l = CollectionsMarshal.AsSpan(b.Insts);
            int to = 0;
            foreach (Inst i in l)
            {
                i.ResolveOps();
                if (i.Op == Op.Alloca && t.Get(i) is { Ok: true }) continue;
                if (i.Op is Op.Load or Op.Store && i.A!.Op == Op.Alloca && t.Get(i.A) is { Ok: true } s)
                {
                    if (i.Op == Op.Store)
                    {
                        Inst v = i.B!;
                        if (v.Ty != s.Ty) l[to++] = v = new Inst(Op.FBits, s.Ty) { A = v, Block = b };
                        Set(s.Index, v);
                        continue;
                    }
                    Inst x = now[s.Index] ?? Undef(s.Ty);
                    if (i.Mem is Mem.I8 or Mem.I16)
                    {
                        (i.Op, i.A, i.Imm) = (i.Mem == Mem.I8 ? (i.Signed ? Op.SExt8 : Op.ZExt8) : i.Signed ? Op.SExt16 : Op.ZExt16, x, 0);
                        if (i.Ty == Ty.I64) throw new InvalidOperationException("narrow load to 64 bits");
                        l[to++] = i;
                        continue;
                    }
                    if (i.Ty != x.Ty)
                    {
                        if (i.Ty == Ty.I64) throw new InvalidOperationException("narrow load to 64 bits");
                        (i.Op, i.A, i.Imm) = (Op.BitsF, x, 0);
                        l[to++] = i;
                        continue;
                    }
                    i.Fwd = x;
                    continue;
                }
                l[to++] = i;
            }
            b.Insts.RemoveRange(to, l.Length - to);
            if (phis > 0)
            {
                CollectionsMarshal.SetCount(b.Insts, to + phis);
                l = CollectionsMarshal.AsSpan(b.Insts);
                l[..to].CopyTo(l[phis..]);
                int k = 0;
                for (int e = t.Phis.First(b.Order); e >= 0; e = t.Phis[e].Next) l[k++] = t.Phi[t.Phis[e].What];
            }
            foreach (Block s in b.Succs)
            {
                if (t.Phis.First(s.Order) is var e && e < 0) continue;
                int at = s.Preds.IndexOf(b);
                for (; e >= 0; e = t.Phis[e].Next) t.Phi[t.Phis[e].What].Args![at] = now[t.Of[t.Phis[e].What]] ?? Undef(t.Phi[t.Phis[e].What].Ty);
            }
            for (int e = t.Kids.First(b.Order); e >= 0; e = t.Kids[e].Next) t.Walk.Push((f.Blocks[t.Kids[e].What], undo.Count));
        }
        foreach (Inst? u in undef) if (u != null) f.Entry.Insts.Insert(0, u);
        f.ResolveAll();
        return true;
    }

    private static Inst Undefined(Ty t, Block b) { Inst i = Zero(t); i.Block = b; return i; }
}
