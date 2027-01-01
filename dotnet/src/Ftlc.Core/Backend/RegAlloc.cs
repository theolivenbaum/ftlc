using System.Numerics;
using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>Where a value lives: a register, or a slot of the frame. Folded values live nowhere: their users compute
/// them.</summary>
public sealed class Interval
{
    public Inst V = null!;
    public List<(int From, int To)> Ranges = [];    // sorted, disjoint
    public double Weight;
    public int Reg = -1;
    public int Slot = -1;
    public bool Float;
    public uint Forbidden;
    public List<(Interval? Other, int Reg, double Weight)> Hints = [];

    /// <summary>The interval that decides for this one: a phi and what flows into it share a place when they never live
    /// together.</summary>
    public Interval? Web;

    /// <summary>One to begin with, in the place of one that is not needed any more.</summary>
    internal Interval Fresh(Inst v, bool isFloat)
    {
        (V, Float, Weight, Reg, Slot, Forbidden, Web) = (v, isFloat, 0, -1, -1, 0, null);
        Ranges.Clear();
        Hints.Clear();
        return this;
    }

    public int Start => Ranges[0].From;
    public int End => Ranges[^1].To;

    public bool Covers(int p)
    {
        int lo = 0, hi = Ranges.Count - 1;
        while (lo <= hi)
        {
            int m = (lo + hi) >> 1;
            if (p < Ranges[m].From) hi = m - 1;
            else if (p >= Ranges[m].To) lo = m + 1;
            else return true;
        }
        return false;
    }
}

/// <summary>Priority register allocation over live intervals with holes: the values used most per unit of length choose
/// first; what finds no register lives in memory.</summary>
public sealed partial class RegAlloc(Function f, Folding fold, RegFile file)
{
    public const uint CallerSaved = 1u << R.Rax | 1u << R.Rcx | 1u << R.Rdx | 1u << R.Rsi | 1u << R.Rdi | 1u << R.R8 | 1u << R.R9;
    public const uint Allocatable = 0xFFFF & ~(1u << R.Rsp | 1u << R.R10 | 1u << R.R11);
    public const uint AllocatableFloat = 0x3FFF;

    public Interval?[] Of = [];
    public int Slots;               // units of 8 bytes; a vector takes two or four
    public uint Reserved;           // not to be used
    public uint UsedSaved, UsedSavedFloat;      // callee-saved registers that are used
    public int Count;

    /// <summary>What an allocation needs, once for each thread: the next one there takes it over.</summary>
    private sealed class Scratch
    {
        [ThreadStatic] private static Scratch? _mine;
        public static Scratch Mine => _mine ??= new();
        private readonly List<Interval> _intervals = [];
        public int Used;
        public Interval?[] Of = [];
        public int[] Start = [], Fill = [], End = [], First = [], Last = [];
        public (int Pos, int Block)[] Uses = [];
        public readonly List<(int V, int Pos, int Block)> At = [];
        public readonly List<int> Touched = [];
        public readonly Stack<int> Work = new();
        public readonly List<(int At, uint Int, uint Float)> Clobbers = [];
        public readonly List<(int From, int To)>[] Taken = [.. Enumerable.Range(0, 64).Select(_ => new List<(int, int)>())];
        public readonly List<List<(int, int)>> Slots = [];

        public Interval New(Inst v, bool isFloat)
        {
            if (Used == _intervals.Count) _intervals.Add(new Interval());
            return _intervals[Used++].Fresh(v, isFloat);
        }

        /// <summary>An array of at least so many, all zero.</summary>
        public static T[] Zero<T>(ref T[] a, int n)
        {
            if (a.Length < n) a = new T[n + n / 4]; else Array.Clear(a, 0, n);
            return a;
        }
    }

    private readonly Scratch _s = Scratch.Mine;

    /// <summary>Lives in a vector register.</summary>
    public static bool IsFloat(Ty t) => t >= Ty.F32;

    /// <summary>Registers an instruction destroys, besides writing its result.</summary>
    public static (uint Int, uint Float) Clobbers(Inst i) => i.Op switch
    {
        Op.Call => (CallerSaved, 0xFFFF),
        Op.AsmOp => ((int)(i.Imm & 255) == Front.AsmKind.Barrier ? 0 : CallerSaved, 0),
        Op.Syscall => (CallerSaved, 0),
        Op.Rotl when !i.B!.IsConst => (1u << R.Rcx, 0),
        Op.SDiv or Op.UDiv or Op.SRem or Op.URem or Op.MulHS or Op.MulHU => (1u << R.Rax | 1u << R.Rdx, 0),
        _ => (0, 0),
    };

    private List<Interval> _webs = [];

    public void Run()
    {
        Frequencies.Find(f);
        // Numbers: instruction n reads at 2n and writes at 2n + 1.
        int n = 0;
        int[] first = Scratch.Zero(ref _s.First, f.Blocks.Count), last = Scratch.Zero(ref _s.Last, f.Blocks.Count);
        for (int k = 0; k < f.Blocks.Count; k++)
        {
            first[k] = n;
            foreach (Inst i in f.Blocks[k].Insts) i.Num = n++;
            last[k] = n - 1;
        }
        Count = n;
        _s.Used = 0;
        Of = Scratch.Zero(ref _s.Of, n);
        var values = new List<Interval>();
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Ty != Ty.None && !fold.IsFolded(i)) values.Add(Of[i.Num] = _s.New(i, IsFloat(i.Ty)));

        Live(values, first, last);

        // Registers that are destroyed while a value lives.
        List<(int At, uint Int, uint Float)> clobbers = _s.Clobbers;
        clobbers.Clear();
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                if (file.Clobbers(i) is var c && (c.Int | c.Float) != 0) clobbers.Add((2 * i.Num, c.Int, c.Float));
        foreach (Interval v in values)
        {
            int c = Lower(clobbers, v.Start);
            for (; c < clobbers.Count && clobbers[c].At < v.End; c++)
                if (v.Covers(clobbers[c].At) && v.Covers(clobbers[c].At + 1)) v.Forbidden |= v.V.IsVec ? file.VectorClobbers(clobbers[c].Float) : v.Float ? clobbers[c].Float : clobbers[c].Int;
        }
        AddHints();
        List<Interval> webs = f.NoPromote ? values : Coalesce(values);
        _webs = webs;
        Assign(webs);
        if (Copies) Share(values);
        AssignSlots(webs);
        foreach (Interval v in values) if (v.Web is { } w) (v.Reg, v.Slot) = (w.Reg, w.Slot);
    }

    /// <summary>Where values live. Each is followed from its uses back to where it is made (that is right in SSA form), so that the
    /// cost is that of the ranges, not of blocks times values.</summary>
    private void Live(List<Interval> values, int[] first, int[] last)
    {
        // The uses of all values, together by value: where they read, which is just before the end of a block for a phi's.
        int[] start = Scratch.Zero(ref _s.Start, Count + 1);
        List<(int V, int Pos, int Block)> at = _s.At;
        at.Clear();
        int pos = 0, block = 0;
        double weight = 0;
        Action<Inst> use = Use;
        foreach (Block b in f.Blocks)
        {
            double freq = b.Freq;
            foreach (Inst i in b.Insts)
            {
                if (Of[i.Num] is { } d) d.Weight += freq;
                if (i.Op == Op.Phi)
                {
                    for (int p = 0; p < i.Args!.Length; p++)
                    {
                        Block from = b.Preds[p];
                        (pos, block, weight) = (2 * last[from.Order] + 1, from.Order, from.Freq);
                        fold.VisitValue(i.Args[p], use);
                    }
                }
                else if (!fold.IsFolded(i))
                {
                    (pos, block, weight) = (2 * i.Num + 1, b.Order, freq);
                    fold.VisitUses(i, use);
                }
            }
        }
        void Use(Inst u)
        {
            Of[u.Num]!.Weight += weight;
            start[u.Num]++;
            at.Add((u.Num, pos, block));
        }
        for (int k = 0, sum = 0; k <= Count; k++) (start[k], sum) = (sum, sum + start[k]);
        if (_s.Uses.Length < at.Count) _s.Uses = new (int, int)[at.Count + at.Count / 4];
        (int Pos, int Block)[] uses = _s.Uses;
        int[] fill = Scratch.Zero(ref _s.Fill, Count + 1);
        start.AsSpan(0, Count + 1).CopyTo(fill);
        foreach (var (v, p, b) in at) uses[fill[v]++] = (p, b);

        // How far into each block the value lives; 0: not at all.
        int[] end = Scratch.Zero(ref _s.End, f.Blocks.Count);
        List<int> touched = _s.Touched;
        Stack<int> work = _s.Work;
        foreach (Interval v in values)
        {
            Inst i = v.V;
            int home = i.Block.Order, made = i.Op == Op.Phi ? 2 * first[home] : i.Op == Op.Arg ? 0 : 2 * i.Num + 1;
            touched.Clear();
            void Reach(int block, int pos)
            {
                if (end[block] == 0)
                {
                    touched.Add(block);
                    if (block != home) work.Push(block);
                }
                end[block] = Math.Max(end[block], pos);
            }
            for (int k = start[i.Num]; k < start[i.Num + 1]; k++) Reach(uses[k].Block, uses[k].Pos);
            while (work.TryPop(out int b)) foreach (Block p in f.Blocks[b].Preds) Reach(p.Order, 2 * last[p.Order] + 2);
            Reach(home, made + 1);
            touched.Sort();
            foreach (int b in touched)
            {
                int from = b == home ? made : 2 * first[b], to = end[b];
                end[b] = 0;
                if (v.Ranges.Count > 0 && v.Ranges[^1].To >= from) v.Ranges[^1] = (v.Ranges[^1].From, to); else v.Ranges.Add((from, to));
            }
        }
    }

    private static int Lower(List<(int At, uint, uint)> l, int p)
    {
        int lo = 0, hi = l.Count;
        while (lo < hi)
        {
            int m = (lo + hi) >> 1;
            if (l[m].At < p) lo = m + 1; else hi = m;
        }
        return lo;
    }

    public static readonly int[] IntArgs = [R.Rdi, R.Rsi, R.Rdx, R.Rcx, R.R8, R.R9];

    private void AddHints()
    {
        void Pair(Inst a, Inst b, double w)
        {
            (a, b) = (fold.Value(a), fold.Value(b));
            if (a == b || fold.IsFolded(a) || fold.IsFolded(b)) return;
            Interval x = Of[a.Num]!, y = Of[b.Num]!;
            if (x.Float != y.Float) return;
            x.Hints.Add((y, -1, w));
            y.Hints.Add((x, -1, w));
        }
        void Fixed(Inst a, int reg, double w) { a = fold.Value(a); if (!fold.IsFolded(a)) Of[a.Num]!.Hints.Add((null, reg, w)); }
        Span<Ty> types = stackalloc Ty[64];
        foreach (Block b in f.Blocks)
        {
            double freq = b.Freq;
            foreach (Inst i in b.Insts)
            {
                if (fold.IsFolded(i)) continue;
                switch (i.Op)
                {
                    case Op.Phi:
                        for (int k = 0; k < i.Args!.Length; k++) Pair(i, i.Args[k], b.Preds[k].Freq);
                        break;
                    case Op.Add or Op.Mul or Op.And or Op.Or or Op.Xor: Pair(i, i.A!, freq); Pair(i, i.B!, freq * 0.9); break;
                    case Op.Sub or Op.Shl or Op.Shr or Op.Sar or Op.Rotl or Op.Neg or Op.Not or Op.ZExt or Op.Trunc or Op.Bswap or Op.Copy or Op.AddC or Op.SubC: Pair(i, i.A!, freq); break;
                    case Op.Select: Pair(i, i.C!, freq); Pair(i, i.B!, freq * 0.9); break;
                    case Op.Arg:
                    {
                        int k = file.ArgReg(f.Params, (int)i.Imm);
                        if (k >= 0) Fixed(i, k, 1);
                        break;
                    }
                    case Op.Call:
                    {
                        Span<Ty> tys = i.Args!.Length <= 64 ? types[..i.Args.Length] : new Ty[i.Args.Length];
                        for (int k = 0; k < tys.Length; k++) tys[k] = i.Args[k].Ty;
                        for (int k = 0; k < tys.Length; k++) if (file.ArgReg(tys, k) is >= 0 and var r) Fixed(i.Args![k], r, freq);
                        if (i.Ty != Ty.None) Fixed(i, 0, freq);
                        break;
                    }
                    case Op.Ret: if (i.A != null) Fixed(i.A, 0, freq); break;
                    case Op.SDiv or Op.UDiv when file.FixedDivision: Fixed(i, R.Rax, freq); Fixed(i.A!, R.Rax, freq); break;
                    case Op.SRem or Op.URem or Op.MulHS or Op.MulHU when file.FixedDivision: Fixed(i, R.Rdx, freq); Fixed(i.A!, R.Rax, freq); break;
                }
            }
        }
    }

    /// <summary>Joins phis with their operands, those of inner loops first, so that a loop needs no copy (and no block for it)
    /// where it goes back.</summary>
    private List<Interval> Coalesce(List<Interval> values)
    {
        var pairs = new List<(double Freq, int Order, Interval A, Interval B)>();
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op != Op.Phi) break;
                if (i.Uses == 0 || fold.IsFolded(i)) continue;
                for (int k = 0; k < i.Args!.Length; k++)
                    if (fold.Value(i.Args[k]) is var a && !fold.IsFolded(a) && a != i) pairs.Add((-b.Preds[k].LoopDepth, pairs.Count, Of[i.Num]!, Of[a.Num]!));
            }
        if (pairs.Count == 0) return values;
        pairs.Sort((x, y) => x.Freq != y.Freq ? x.Freq.CompareTo(y.Freq) : x.Order.CompareTo(y.Order));
        static Interval Root(Interval v) { while (v.Web != null) v = v.Web; return v; }
        var merged = new List<Interval>();
        var webs = new HashSet<Interval>();
        foreach (var (_, _, a, b) in pairs)
        {
            // The members keep their own ranges: others ask them where they live.
            Interval x = Root(a), y = Root(b);
            if (x == y || x.Float != y.Float || Meet(x.Ranges, y.Ranges)) continue;
            // What a call would push out of its register does not take others along.
            uint all = x.Float ? file.AllocatableFloat : file.Allocatable;
            if ((all & ~(x.Forbidden | y.Forbidden)) == 0 && ((all & ~x.Forbidden) != 0 || (all & ~y.Forbidden) != 0)) continue;
            // The longer one takes the other in, so that long chains cost no more than their length.
            bool other = x.Ranges.Count < y.Ranges.Count;
            Interval w = other ? y : x, less = other ? x : y;
            if (!webs.Contains(w))
            {
                Interval of = w;
                w = _s.New(of.V, of.Float);
                (w.Weight, w.Forbidden) = (of.Weight, of.Forbidden);
                w.Ranges.AddRange(of.Ranges);
                w.Hints.AddRange(of.Hints);
                of.Web = w;
                webs.Add(w);
                merged.Add(w);
            }
            w.V = x.V;
            w.Weight += less.Weight;
            w.Forbidden |= less.Forbidden;
            w.Hints.AddRange(less.Hints);
            Absorb(w.Ranges, less.Ranges);
            less.Web = w;
        }
        if (merged.Count == 0) return values;
        foreach (Interval v in values) if (v.Web != null) v.Web = Root(v);
        merged.RemoveAll(w => w.Web != null);
        foreach (Interval v in (IEnumerable<Interval>)[.. values, .. merged])
            for (int k = 0; k < v.Hints.Count; k++)
                if (v.Hints[k].Other is { Web: not null } o) v.Hints[k] = (Root(o), -1, v.Hints[k].Weight);
        foreach (Interval w in merged) w.Hints.RemoveAll(h => h.Other == w);
        return [.. values.Where(v => v.Web == null), .. merged];
    }

    /// <summary>There are <see cref="Op.Copy"/>s in the function.</summary>
    public bool Copies;

    /// <summary>A copy without a register is the same value in the same slot as its source.</summary>
    private void Share(List<Interval> values)
    {
        static Interval Root(Interval v) => v.Web ?? v;
        foreach (Interval v in values)
        {
            if (v.V.Op != Op.Copy || v.Web != null || v.Reg >= 0 || v.V.Uses == 0) continue;
            Interval s = Of[fold.Value(v.V.A!).Num]!, r = Root(s);
            if (r.Reg >= 0 || r == v || r.V.Uses == 0 || (r != s && Overlap(v.Ranges, Others(r, s, values)))) continue;
            v.Web = r;
            v.Weight = 0;
            r.Ranges = Merge(r.Ranges, v.Ranges);
        }
        // Whatever leads to one that moved in leads on.
        foreach (Interval v in values) while (v.Web is { Web: { } w }) v.Web = w;
    }

    private static List<(int From, int To)> Others(Interval web, Interval but, List<Interval> values)
    {
        var l = new List<(int From, int To)>();
        foreach (Interval v in values) if (v.Web == web && v != but) l = Merge(l, v.Ranges);
        return l;
    }

    private static List<(int From, int To)> Merge(List<(int From, int To)> x, List<(int From, int To)> y)
    {
        var l = new List<(int From, int To)>(x.Count + y.Count);
        for (int a = 0, b = 0; a < x.Count || b < y.Count;)
        {
            var r = b == y.Count || (a < x.Count && x[a].From < y[b].From) ? x[a++] : y[b++];
            if (l.Count > 0 && l[^1].To >= r.From) l[^1] = (l[^1].From, Math.Max(l[^1].To, r.To)); else l.Add(r);
        }
        return l;
    }

    private static bool Overlap(List<(int From, int To)> x, List<(int From, int To)> y)
    {
        for (int a = 0, b = 0; a < x.Count && b < y.Count;)
            if (x[a].To <= y[b].From) a++;
            else if (y[b].To <= x[a].From) b++;
            else return true;
        return false;
    }

    /// <summary>The same, by searching the longer one.</summary>
    private static bool Meet(List<(int From, int To)> x, List<(int From, int To)> y)
    {
        if (x.Count > y.Count) (x, y) = (y, x);
        if (x.Count * 8 > y.Count) return Overlap(x, y);
        foreach (var (from, to) in x)
            if (After(y, from) is var k && k < y.Count && y[k].From < to) return true;
        return false;
    }

    /// <summary>The first range that ends after a position.</summary>
    private static int After(List<(int From, int To)> t, int at)
    {
        int lo = 0, hi = t.Count;
        while (lo < hi)
        {
            int m = (lo + hi) >> 1;
            if (t[m].To <= at) lo = m + 1; else hi = m;
        }
        return lo;
    }

    private static void Absorb(List<(int From, int To)> x, List<(int From, int To)> y)
    {
        foreach (var (from, to) in y)
        {
            int k = After(x, from);
            bool left = k > 0 && x[k - 1].To == from, right = k < x.Count && x[k].From == to;
            if (left && right) { x[k - 1] = (x[k - 1].From, x[k].To); x.RemoveAt(k); }
            else if (left) x[k - 1] = (x[k - 1].From, to);
            else if (right) x[k] = (from, x[k].To);
            else x.Insert(k, (from, to));
        }
    }

    /// <summary>The register that argument <paramref name="k"/> travels in; -1: the stack.</summary>
    public static int ArgReg(ReadOnlySpan<Ty> tys, int k)
    {
        int ints = 0, floats = 0;
        for (int n = 0; ; n++)
        {
            bool fl = tys[n] is Ty.F32 or Ty.F64;
            int r = fl ? (floats < 8 ? floats++ : -1) : ints < 6 ? IntArgs[ints++] : -1;
            if (n == k) return r;
        }
    }

    private void Assign(List<Interval> values)
    {
        List<(int From, int To)>[] taken = _s.Taken;
        foreach (var t in taken) t.Clear();
        var order = values.Where(v => v.V.Uses > 0 || v.V.HasEffect).ToList();
        static int Length(Interval v) { int n = 0; foreach (var (a, b) in v.Ranges) n += b - a; return n; }
        var keys = order.Select(v => -v.Weight / (Length(v) + 4)).ToArray();
        var sorted = order.ToArray();
        // Ties by position, so that the result does not depend on the sort.
        Array.Sort(keys, sorted);
        for (int a = 0; a < sorted.Length;)
        {
            int b = a + 1;
            while (b < sorted.Length && keys[b] == keys[a]) b++;
            if (b - a > 1) Array.Sort(sorted, a, b - a, Comparer<Interval>.Create((x, y) => x.V.Num.CompareTo(y.V.Num)));
            a = b;
        }
        Span<double> score = stackalloc double[32];
        foreach (Interval v in sorted)
        {
            uint free = (v.Float ? file.AllocatableFloat : file.Allocatable & ~Reserved) & ~v.Forbidden, saved = ~(v.Float ? file.CallerSavedFloat : file.CallerSaved);
            ref uint used = ref v.Float ? ref UsedSavedFloat : ref UsedSaved;
            int bank = v.Float ? 32 : 0;
            score.Clear();
            foreach (var (other, reg, w) in v.Hints)
            {
                int r = other == null ? reg : other.Reg;
                if (r >= 0) score[r] += w;
                else if (other != null)
                    // Not placed yet: what it would like is worth something too.
                    foreach (var (_, r2, w2) in other.Hints) if (r2 >= 0) score[r2] += Math.Min(w, w2) * 0.5;
            }
            int best = -1;
            double top = double.NegativeInfinity;
            for (uint m = free; m != 0; m &= m - 1)
            {
                int r = BitOperations.TrailingZeroCount(m);
                double s = score[r];
                if ((saved >> r & 1) != 0) s -= (used >> r & 1) != 0 ? 0.01 : 0.5;
                if (s <= top || !Fits(taken[bank + r], v)) continue;
                (best, top) = (r, s);
            }
            // A fresh callee-saved register costs a push and a pop: not for a value that is hardly used.
            if (best >= 0 && (saved & ~used & 1u << best) != 0 && v.Weight < 2.5) best = -1;
            if (best < 0) continue;
            v.Reg = best;
            used |= saved & 1u << best;
            Insert(taken[bank + best], v);
        }
    }

    private static bool Fits(List<(int From, int To)> t, Interval v)
    {
        foreach (var (from, to) in v.Ranges)
        {
            int lo = 0, hi = t.Count;
            while (lo < hi)
            {
                int m = (lo + hi) >> 1;
                if (t[m].To <= from) lo = m + 1; else hi = m;
            }
            if (lo < t.Count && t[lo].From < to) return false;
        }
        return true;
    }

    private static void Insert(List<(int From, int To)> t, Interval v)
    {
        foreach (var r in v.Ranges)
        {
            int lo = 0, hi = t.Count;
            while (lo < hi)
            {
                int m = (lo + hi) >> 1;
                if (t[m].From < r.From) lo = m + 1; else hi = m;
            }
            t.Insert(lo, r);
        }
    }

    private void AssignSlots(List<Interval> values)
    {
        // Slots are shared by values of one size that never live together; not after setjmp, which can come back. The largest come
        // first, so that all are aligned as far as the frame is.
        foreach (int units in (ReadOnlySpan<int>)[4, 2, 1])
        {
            int count = 0;
            foreach (Interval v in values)
            {
                if (v.Reg >= 0 || v.Web != null || (v.V.Uses == 0 && !v.V.HasEffect) || Vec.Bytes(v.V.Ty) != units * 8 && (units > 1 || v.V.IsVec)) continue;
                int s = f.NoPromote || count > 400 ? count : 0;
                while (s < count && !Fits(_s.Slots[s], v)) s++;
                if (s == count)
                {
                    if (count++ == _s.Slots.Count) _s.Slots.Add([]); else _s.Slots[s].Clear();
                }
                Insert(_s.Slots[s], v);
                v.Slot = Slots + s * units;
            }
            Slots += count * units;
        }
    }
}
