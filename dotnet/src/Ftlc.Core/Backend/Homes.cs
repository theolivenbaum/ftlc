using System.Numerics;
using System.Runtime.InteropServices;
using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>A stretch of one block in which a value that lives in a slot is in a register too: from before instruction
/// <paramref name="From"/> to after instruction <paramref name="To"/>.</summary>
/// <param name="Load">It is read from the slot at the beginning.</param>
/// <param name="Top">It is there already when the block begins: the blocks before have it, or load it at their ends.</param>
/// <param name="Bottom">It is there when the block ends.</param>
public readonly record struct Home(Interval Of, int Reg, int From, int To, bool Load, bool Top, bool Bottom);

/// <summary>Values without a register get one for a part of their lives, wherever one is left: over as many blocks as it pays
/// for. The slot always has the value (it is stored where it is made), so that nothing needs to be done where such a part ends.</summary>
public sealed partial class RegAlloc
{
    /// <summary>By block, in order; <see cref="HomesAt"/> says where each block's begin.</summary>
    public List<Home> Homes = [];
    public int[] HomesAt = [];

    /// <summary>An instruction that reads the value so many times, or makes it, or both. What it reads it needs at 2n, what it makes
    /// is there from 2n + 1 on.</summary>
    private readonly record struct Access(int At, int Reads, bool Def, double Freq)
    {
        public int Begin => Reads > 0 ? 2 * At : 2 * At + 1;
        public int End => Def ? 2 * At + 2 : 2 * At + 1;
    }


    // A part of a block's stretch in which the register is free.
    private struct Node
    {
        public int Block, From, To;         // the first and last instruction that it is needed for
        public double Uses;                 // what is saved
        public bool Def;                    // begins with the instruction that makes the value
        public bool Top, Bottom;            // free (and wanted) from the start, to the end of the block
        public bool In, Late;               // still chosen; loads it before the first use
        public double Cost;
    }

    private sealed class Tables
    {
        [ThreadStatic] private static Tables? _mine;
        public static Tables Mine => _mine ??= new();
        public readonly List<Access> All = [];
        public readonly List<Node> Nodes = [], Best = [];
        public int[] First = [], Last = [];             // by block: its node at the top, at the bottom; -1
        public readonly List<int> Blocks = [];
        public readonly List<(int From, int To)> Mine2 = [];
        public readonly List<(int Block, Home H)> Found = [];
        public readonly Stack<int> Work = new();
    }

    private int _budget;
    private const double Least = 1.0 / 16;     // that much is saved for each call of the function, or it is not worth looking

    /// <summary>After <see cref="Run"/>, for a code generator that looks at <see cref="Homes"/>.</summary>
    public void FindHomes()
    {
        Homes.Clear();
        Interval[] spilled = [.. _webs.Where(v => v.Reg < 0 && v.Slot >= 0 && v.Web == null && v.V.Ty < Ty.V128)];
        if (spilled.Length == 0 || f.NoPromote) return;
        int blocks = f.Blocks.Count;
        // Whoever moved in with a web.
        var members = new Dictionary<Interval, List<Interval>>();
        foreach (Interval v in spilled) members[v] = [];
        foreach (Interval? v in Of.AsSpan(0, Count))
        {
            if (v == null) continue;
            Interval w = v.Web ?? v;
            if (members.TryGetValue(w, out var l)) l.Add(v);
        }
        Tables t = Tables.Mine;
        if (t.First.Length < blocks) (t.First, t.Last) = (new int[blocks + blocks / 4], new int[blocks + blocks / 4]);
        Array.Fill(t.First, -1, 0, blocks);
        Array.Fill(t.Last, -1, 0, blocks);
        t.Found.Clear();
        _budget = 3_000_000;
        Array.Sort(spilled, (x, y) => x.Weight != y.Weight ? y.Weight.CompareTo(x.Weight) : x.V.Num.CompareTo(y.V.Num));
        foreach (Interval w in spilled)
        {
            if (_budget < 0) break;
            One(t, w, members[w]);
        }
        if (t.Found.Count == 0) return;
        foreach (var (w, l) in members) foreach (Interval v in l) Of[v.V.Num] = w;
        // By block, then by where they begin.
        HomesAt = new int[blocks + 1];
        Home[] all = [.. t.Found.Select(x => x.H)];
        int[] keys = [.. all.Select(h => h.From)];
        Array.Sort(keys, all, Comparer<int>.Default);
        // (Two that begin at one instruction are of different values: any order will do, but always the same.)
        for (int a = 0; a < all.Length;)
        {
            int b = a + 1;
            while (b < all.Length && all[b].From == all[a].From) b++;
            if (b - a > 1) Array.Sort(all, a, b - a, Comparer<Home>.Create((x, y) => x.Reg.CompareTo(y.Reg)));
            a = b;
        }
        Homes.AddRange(all);
        int at = 0;
        for (int k = 0; k < blocks; k++)
        {
            HomesAt[k] = at;
            while (at < all.Length && all[at].From <= _s.Last[k]) at++;
        }
        HomesAt[blocks] = at;
    }

    private void One(Tables t, Interval w, List<Interval> members)
    {
        // Where the value is read and made.
        List<Access> all = t.All;
        all.Clear();
        double most = 0;
        foreach (Interval m in members)
        {
            Inst i = m.V;
            if (i.Op is not (Op.Phi or Op.Arg) && (i.Uses > 0 || i.HasEffect) && !(i.Op == Op.Copy && Same(i.A!))) all.Add(new Access(i.Num, 0, true, 0));
            for (int k = _s.Start[i.Num]; k < _s.Start[i.Num + 1]; k++)
            {
                var (pos, block) = _s.Uses[k];
                Inst u = f.Blocks[block].Insts[(pos >> 1) - _s.First[block]];
                if (u.Op == Op.Copy && Of[u.Num] is { } c && (c.Web ?? c) == w) continue;
                all.Add(new Access(pos >> 1, 1, false, f.Blocks[block].Freq));
                most += f.Blocks[block].Freq;
            }
        }
        if (most <= Least) return;
        all.Sort((x, y) => x.At.CompareTo(y.At));
        int n = 0;
        foreach (Access x in CollectionsMarshal.AsSpan(all))
            if (n > 0 && all[n - 1].At == x.At) all[n - 1] = new Access(x.At, all[n - 1].Reads + x.Reads, all[n - 1].Def | x.Def, all[n - 1].Freq + x.Freq);
            else all[n++] = x;
        all.RemoveRange(n, all.Count - n);
        t.Mine2.Clear();
        t.Blocks.Clear();
        bool Same(Inst a) { a = fold.Value(a); return !fold.IsFolded(a) && Of[a.Num] is { } c && (c.Web ?? c) == w; }
        // What a register can bring at most: what it did the last time, since there is less to gain and less room with each round.
        Span<double> bound = stackalloc double[32];
        bound.Fill(most);
        for (int round = 0; round < 5 && _budget > 0; round++)
        {
            double top = Least;
            int reg = -1;
            t.Best.Clear();
            uint can = w.Float ? file.AllocatableFloat : file.Allocatable & ~Reserved, saved = ~(w.Float ? file.CallerSavedFloat : file.CallerSaved);
            uint used = w.Float ? UsedSavedFloat : UsedSaved;
            for (uint m = can; m != 0; m &= m - 1)
                if (BitOperations.TrailingZeroCount(m) is var q && bound[q] > top) bound[q] = Math.Min(bound[q], Most(t, w, q));
            for (uint m = can; m != 0; )
            {
                // The most promising first.
                int r = BitOperations.TrailingZeroCount(m);
                for (uint o = m & m - 1; o != 0; o &= o - 1) if (BitOperations.TrailingZeroCount(o) is var q && bound[q] > bound[r]) r = q;
                m &= ~(1u << r);
                if (bound[r] <= top) break;
                bool fresh = (saved >> r & 1) != 0 && (used >> r & 1) == 0;
                if (fresh && bound[r] - 2.5 <= top) continue;
                double gain = bound[r] = Try(t, w, r);
                if (fresh) gain -= 2.5;
                if (gain <= top + (reg < 0 ? 0 : 1e-9 * top)) continue;
                (top, reg) = (gain, r);
                t.Best.Clear();
                foreach (Node x in t.Nodes) if (x.In) t.Best.Add(x);
            }
            if (reg < 0) return;
            if (w.Float) UsedSavedFloat |= saved & 1u << reg; else UsedSaved |= saved & 1u << reg;
            Take(t, w, reg);
            if (all.Count == 0) return;
        }
    }

    /// <summary>What it could save at most: the reads where the register is free.</summary>
    private double Most(Tables t, Interval w, int r)
    {
        ReadOnlySpan<(int From, int To)> busy = CollectionsMarshal.AsSpan(_s.Taken[(w.Float ? 32 : 0) + r]);
        double sum = 0;
        int k = After(_s.Taken[(w.Float ? 32 : 0) + r], w.Start);
        foreach (Access x in CollectionsMarshal.AsSpan(t.All))
        {
            while (k < busy.Length && busy[k].To <= x.Begin) k++;
            if (x.Reads > 0 && (k >= busy.Length || busy[k].From >= x.End)) sum += x.Freq;
        }
        return sum;
    }

    /// <summary>What it saves to have the value in a register wherever that is free and worth it.</summary>
    private double Try(Tables t, Interval w, int r)
    {
        List<Node> nodes = t.Nodes;
        nodes.Clear();
        List<(int From, int To)> taken = _s.Taken[(w.Float ? 32 : 0) + r];
        List<(int At, uint Int, uint Float)> clobbers = _s.Clobbers;
        List<Access> all = t.All;
        // (It is asked from the front to the back.)
        int next = 0, busyAt = After(taken, w.Start), mineAt = 0, cl = Lower(clobbers, w.Start);
        bool Free(int from, int to)
        {
            _budget--;
            Span<(int From, int To)> busy = CollectionsMarshal.AsSpan(taken), mine = CollectionsMarshal.AsSpan(t.Mine2);
            while (busyAt < busy.Length && busy[busyAt].To <= from) busyAt++;
            if (busyAt < busy.Length && busy[busyAt].From < to) return false;
            while (mineAt < mine.Length && mine[mineAt].To <= from) mineAt++;
            return mineAt >= mine.Length || mine[mineAt].From >= to;
        }
        int block = -1;
        foreach (var (from, to) in w.Ranges)
        {
            // By block.
            if (block < 0 || 2 * _s.Last[block] + 2 <= from) block = BlockAt(from);
            for (int at = from; at < to; block++)
            {
                int start = 2 * _s.First[block], end = 2 * _s.Last[block] + 2, stop = Math.Min(to, end);
                bool above = at == start, below = to >= end;
                // By the instructions that destroy the register.
                while (cl < clobbers.Count && clobbers[cl].At < at) cl++;
                int c = cl;
                int a = at;
                while (a < stop)
                {
                    int cut = stop;
                    for (; c < clobbers.Count && clobbers[c].At < stop; c++)
                    {
                        if (((w.Float ? clobbers[c].Float : clobbers[c].Int) >> r & 1) == 0) continue;
                        if (clobbers[c].At + 1 >= stop) continue;       // read by it for the last time
                        if (clobbers[c].At < a) continue;
                        cut = clobbers[c].At + 1;
                        c++;
                        break;
                    }
                    Piece(a, cut, above && a == at, below && cut == stop);
                    a = cut;
                }
                at = stop;
                if (at >= end) continue;
                break;
            }
        }
        return Choose(t);

        void Piece(int a, int b, bool above, bool below)
        {
            while (next < all.Count && all[next].Begin < a) next++;
            int first = next;
            while (next < all.Count && all[next].Begin < b) next++;
            double freq = f.Blocks[block].Freq;
            if (first == next)
            {
                if (above && below && Free(a, b)) Add(new Node { Block = block, From = _s.First[block], To = _s.Last[block], Top = true, Bottom = true });
                return;
            }
            for (int k = first; k < next;)
            {
                int from = all[k].Begin;
                bool up = k == first && above && Free(a, all[k].End);
                if (!up && !Free(from, all[k].End)) { k++; continue; }
                int e = k + 1, reads = all[k].Reads;
                while (e < next && Free(from, all[e].End)) reads += all[e++].Reads;
                bool down = e == next && below && Free(from, b);
                Add(new Node { Block = block, From = up ? _s.First[block] : all[k].At, To = down ? _s.Last[block] : all[e - 1].At, Uses = reads * freq, Def = all[k].Reads == 0, Top = up, Bottom = down });
                k = e;
            }
        }

        void Add(in Node n) { nodes.Add(n with { In = true }); }
    }

    private int BlockAt(int pos)
    {
        int lo = 0, hi = f.Blocks.Count - 1;
        while (lo < hi)
        {
            int m = (lo + hi) >> 1;
            if (2 * _s.Last[m] + 2 <= pos) lo = m + 1; else hi = m;
        }
        return lo;
    }

    private double Choose(Tables t)
    {
        Span<Node> nodes = CollectionsMarshal.AsSpan(t.Nodes);
        for (int k = 0; k < nodes.Length; k++)
        {
            if (nodes[k].Top) t.First[nodes[k].Block] = k;
            if (nodes[k].Bottom) t.Last[nodes[k].Block] = k;
            t.Work.Push(k);
        }
        // Drops what costs as much as it brings, until nothing changes.
        while (t.Work.TryPop(out int k))
        {
            ref Node n = ref nodes[k];
            if (!n.In) continue;
            Block b = f.Blocks[n.Block];
            double brings = n.Uses;
            bool below = false;
            if (n.Bottom)
                foreach (Block s in b.Succs)
                    if (t.First[s.Order] is >= 0 and var q && nodes[q].In) { below = true; brings += Edge(b, s); }
            Cost(t, nodes, ref n);
            if (brings > n.Cost || brings == n.Cost && n.Uses > 0 && below && n.Cost == 0) continue;
            n.In = false;
            if (n.Top) foreach (Block p in b.Preds) if (t.Last[p.Order] is >= 0 and var q && nodes[q].In) t.Work.Push(q);
            if (n.Bottom) foreach (Block s in b.Succs) if (t.First[s.Order] is >= 0 and var q && nodes[q].In) t.Work.Push(q);
        }
        double gain = 0;
        foreach (ref Node n in nodes)
            if (n.In)
            {
                Cost(t, nodes, ref n);
                // From the top only if some block before it has the value there; to the bottom only for one after it.
                gain += n.Uses - n.Cost;
            }
        foreach (ref Node n in nodes)
        {
            if (!n.In) continue;
            Block b = f.Blocks[n.Block];
            bool below = false;
            if (n.Bottom) foreach (Block s in b.Succs) below |= t.First[s.Order] is >= 0 and var q && nodes[q].In && !nodes[q].Late;
            n.Bottom = below;
        }
        foreach (Node n in nodes) t.First[n.Block] = t.Last[n.Block] = -1;
        return gain;
    }

    private static double Edge(Block p, Block s) => p.Succs.Length == 1 ? p.Freq : Math.Min(p.Freq, s.Freq);

    private void Cost(Tables t, ReadOnlySpan<Node> nodes, ref Node n)
    {
        Block b = f.Blocks[n.Block];
        double late = n.Def ? 0 : b.Freq;
        (n.Cost, n.Late) = (late, true);
        if (!n.Top) return;
        if (b == f.Entry) { (n.Cost, n.Late) = (0, false); return; }
        double sum = 0;
        bool some = false;
        foreach (Block p in b.Preds)
        {
            if (t.Last[p.Order] is >= 0 and var q && nodes[q].In) { some = true; continue; }
            if (p.Term.Op != Op.Br) return;     // no place for a load of its own
            sum += p.Freq;
        }
        if (some && (sum <= late || n.Uses == 0)) (n.Cost, n.Late) = (sum, false);
    }

    private void Take(Tables t, Interval w, int r)
    {
        List<(int From, int To)> taken = _s.Taken[(w.Float ? 32 : 0) + r];
        List<Access> all = t.All;
        foreach (Node n0 in t.Best)
        {
            Node n = n0;
            int first = _s.First[n.Block], last = _s.Last[n.Block], from = n.From, to = n.To;
            if (n.Late && n.Top || !n.Bottom && n.To == last)
            {
                // Only as far as it is needed.
                int lo = int.MaxValue, hi = -1;
                foreach (Access x in all) if (x.At >= first && x.At <= last && x.At >= n.From && x.At <= n.To) { lo = Math.Min(lo, x.At); hi = Math.Max(hi, x.At); }
                if (hi < 0 && !n.Bottom) continue;
                if (n.Late && n.Top && hi >= 0) from = lo;
                if (!n.Bottom) to = hi;
            }
            bool def = n.Late && Makes(from), top = !n.Late;
            bool Makes(int at) { foreach (Access x in all) if (x.At == at) return x.Reads == 0; return false; }
            t.Found.Add((n.Block, new Home(w, r, from, to, n.Late && !def, top, n.Bottom)));
            // (All of the first and the last instruction, as far as this value is concerned: it cannot be in two places in one.)
            int a = 2 * from + (def ? 1 : 0), b = n.Bottom ? 2 * last + 2 : End(to);
            InsertOne(taken, (a, b));
            InsertOne(t.Mine2, (2 * from, 2 * to + 2));
            int End(int at) { foreach (Access x in all) if (x.At == at) return x.End; return 2 * at + 1; }
        }
        int k = 0;
        for (int i = 0; i < all.Count; i++)
        {
            Access x = all[i];
            int p = 2 * x.At, q = After(t.Mine2, p);
            if (q >= t.Mine2.Count || t.Mine2[q].From > p) all[k++] = x;
        }
        all.RemoveRange(k, all.Count - k);
    }

    private static void InsertOne(List<(int From, int To)> l, (int From, int To) x)
    {
        int k = After(l, x.From);
        l.Insert(k, x);
    }
}
