using System.Runtime.InteropServices;

namespace Ftlc.IR;

/// <summary>Stores that nothing reads, and stores that can be done together.</summary>
public static class Memory
{
    // ---- dead stores ----

    /// <summary>Drops stores that are overwritten on every way before anything reads them.</summary>
    public static bool DeadStores(Function f)
    {
        int stores = 0;
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) if (i.Op == Op.Store) stores++;
        if (stores < 2 || f.NoPromote) return false;
        f.Rebuild();
        var alias = new Alias(f);
        // At the start of a block: what is written from there on, before it is read.
        var at = new List<Alias.Place>?[f.Blocks.Count];
        bool any = false;
        for (int k = f.Blocks.Count - 1; k >= 0; k--)
        {
            Block b = f.Blocks[k];
            List<Alias.Place>? dead = null;
            bool first = true;
            foreach (Block s in b.Succs)
            {
                List<Alias.Place>? there = s.Order > k ? at[s.Order] : null;
                if (first) { dead = there == null ? null : [.. there]; first = false; }
                else if (there == null) dead = null;
                else if (dead != null) Both(alias, dead, there);
                if (dead == null) break;
            }
            List<Inst> l = b.Insts;
            bool some = false;
            for (int n = l.Count - 1; n >= 0; n--)
            {
                Inst i = l[n];
                switch (i.Op)
                {
                    case Op.Store when !i.Volatile:
                    {
                        Alias.Place p = Alias.Place.Of(i) with { Tag = 0 };
                        if (dead != null && Covered(alias, dead, p)) { i.Mark = some = any = true; continue; }
                        Add(p);
                        break;
                    }
                    case Op.MemZero or Op.MemCopy:
                        Add(new Alias.Place(i.A!, 0, i.Imm, 0));
                        // After that: a struct may be copied to itself.
                        if (i.Op == Op.MemCopy) dead!.RemoveAll(p => alias.Reads(i, p));
                        break;
                    default:
                        if (dead is not { Count: > 0 } || i.IsPure || i.Op == Op.Phi || (i.IsTerm && i.Op is not (Op.Ret or Op.Unreachable))) break;
                        Read(alias, dead, i);
                        break;
                }
                i.Mark = false;
            }
            if (some) l.RemoveAll(i => i.Mark);
            at[k] = dead;

            void Add(in Alias.Place p)
            {
                if (dead is { Count: >= 24 }) dead.RemoveAt(0);
                (dead ??= []).Add(p);
            }
        }
        alias.Done();
        return any;
    }

    private static bool Covered(Alias alias, List<Alias.Place> by, in Alias.Place p)
    {
        foreach (ref readonly Alias.Place q in CollectionsMarshal.AsSpan(by)) if (Covers(alias, q, p)) return true;
        return false;
    }

    private static void Both(Alias alias, List<Alias.Place> dead, List<Alias.Place> there) => dead.RemoveAll(p => !Covered(alias, there, p));
    private static void Read(Alias alias, List<Alias.Place> dead, Inst by) => dead.RemoveAll(p => alias.Reads(by, p));

    private static bool Covers(Alias alias, in Alias.Place all, in Alias.Place part) =>
        alias.Offset(part, all) is { } d && d >= 0 && d + part.Size <= all.Size;

    // ---- constants next to each other ----

    private readonly record struct Piece(long Off, int Size, long Value, Inst Store);

    /// <summary>Constants stored next to each other are stored at once.</summary>
    public static bool Merge(Function f)
    {
        Alias? alias = null;
        bool any = false;
        var run = new List<Piece>();
        var made = new List<(int Before, Inst New)>();
        foreach (Block b in f.Blocks)
        {
            Inst? root = null;
            run.Clear();
            made.Clear();
            List<Inst> l = b.Insts;
            for (int k = 0; k < l.Count; k++)
            {
                Inst i = l[k];
                if (i is { Op: Op.Store, Volatile: false } && i.B!.Op is Op.Const or Op.FConst)
                {
                    var (p, off) = Alias.Strip(i.A!);
                    if (p != root) { Flush(k); root = p; }
                    int size = Alias.SizeOf(i.Mem);
                    off += i.Imm;
                    foreach (Piece x in CollectionsMarshal.AsSpan(run)) if (x.Off < off + size && off < x.Off + x.Size) { Flush(k); root = p; break; }
                    run.Add(new Piece(off, size, i.B.Imm, i));
                    continue;
                }
                if (run.Count == 0 || (!i.TouchesMemory && !i.IsTerm && i.Op != Op.Trap)) continue;
                if (run.Count > 1 && !i.IsTerm && i.Op is Op.Load or Op.Store)
                {
                    alias ??= new Alias(f);
                    bool clear = !i.Volatile;
                    foreach (Piece x in run) clear = clear && !alias.MayOverlap(Alias.Place.Of(i), Alias.Place.Of(x.Store), types: false);
                    if (clear) continue;
                }
                Flush(k);
            }
            if (made.Count == 0) continue;
            any = true;
            var now = new InstList(l.Count + made.Count);
            int m = 0;
            for (int k = 0; k < l.Count; k++)
            {
                for (; m < made.Count && made[m].Before == k; m++) now.Add(made[m].New);
                if (l[k].Op != Op.Unreachable || l[k].IsTerm && k == l.Count - 1) now.Add(l[k]);
            }
            b.Insts = now;

            void Flush(int before)
            {
                if (run.Count > 1) Together(b, run, before, made);
                run.Clear();
                root = null;
            }
        }
        return any;
    }

    private static void Together(Block b, List<Piece> run, int before, List<(int, Inst)> made)
    {
        run.Sort((x, y) => x.Off.CompareTo(y.Off));
        for (int k = 0; k < run.Count;)
        {
            int n = k, bytes = 0, best = 0, take = 0;
            ulong v = 0, value = 0;
            while (n < run.Count && run[n].Off == run[k].Off + bytes && bytes + run[n].Size <= 8)
            {
                ulong x = (ulong)run[n].Value;
                if (run[n].Size < 8) x &= (1ul << (8 * run[n].Size)) - 1;
                v |= x << (8 * bytes);
                bytes += run[n++].Size;
                if (bytes is 2 or 4 or 8 && n - k > 1) (best, take, value) = (bytes, n - k, v);
            }
            if (best == 0) { k++; continue; }
            Ty ty = best == 8 ? Ty.I64 : Ty.I32;
            Inst s = run[k].Store;
            var c = new Inst(Op.Const, ty) { Imm = best switch { 8 => (long)value, 4 => (int)value, _ => (short)value }, Block = b };
            var all = new Inst(Op.Store, Ty.None) { A = s.A, B = c, Imm = s.Imm, Mem = best switch { 8 => Mem.I64, 4 => Mem.I32, _ => Mem.I16 }, Block = b };
            made.Add((before, c));
            made.Add((before, all));
            for (int j = k; j < k + take; j++) run[j].Store.Op = Op.Unreachable;      // dropped below
            k += take;
        }
    }
}
