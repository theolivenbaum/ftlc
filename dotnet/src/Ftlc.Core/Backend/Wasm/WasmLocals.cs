using Ftlc.IR;

namespace Ftlc.Backend.Wasm;

/// <summary>Decides which values are computed where they are used, on the operand stack, and gives the others locals.</summary>
public sealed class WasmLocals
{
    private const int MaxDepth = 100;
    private readonly Function _f;
    private readonly bool[] _deferred;
    private readonly int[] _local;
    private readonly List<char> _types = [];

    /// <summary>The types of all locals; the first are the parameters.</summary>
    public List<char> Types => _types;

    public bool IsDeferred(Inst i) => _deferred[i.Id];
    public int Of(Inst i) => _local[i.Id];

    public static bool Remat(Inst i) => i.Op is Op.Const or Op.FConst or Op.GlobalAddr or Op.FuncAddr or Op.TlsAddr or Op.LabelAddr or Op.Alloca;

    /// <summary>Nothing needs it to run.</summary>
    public static bool Skipped(Inst i) => i.Op == Op.Phi || Remat(i) || i.Op == Op.Arg || (i.Uses == 0 && !i.HasEffect);

    public WasmLocals(Function f, bool shared)
    {
        _f = f;
        f.Renumber();
        f.CountUses();
        int n = 0;
        foreach (Block b in f.Blocks) n += b.Insts.Count;
        _deferred = new bool[n];
        _local = new int[n];
        Array.Fill(_local, -1);
        foreach (Ty t in f.Params) _types.Add(Wop.Char(t));
        foreach (Block b in f.Blocks) Defer(b);
        if (shared) Share(n);
        else
            foreach (Block b in f.Blocks)
                foreach (Inst i in b.Insts)
                    if (i.Op == Op.Arg) _local[i.Id] = (int)i.Imm;
                    else if (Wants(i)) _local[i.Id] = Add(Wop.Char(i.Ty));
    }

    public int Add(char type) { _types.Add(type); return _types.Count - 1; }

    private bool Wants(Inst i) => i.Uses > 0 && i.Ty != Ty.None && !Remat(i) && !_deferred[i.Id];

    // ---- the operand stack ----

    /// <summary>A value with one use in its block moves there, unless it is a load and something is written in between.</summary>
    private void Defer(Block b)
    {
        List<Inst> l = b.Insts;
        // For an instruction from its user on: the index of the one at the root of the expression, and the depth in it.
        var root = new int[l.Count];
        var depth = new int[l.Count];
        int first = l[0].Id;
        var user = new int[l.Count];
        Array.Fill(user, -1);
        int nextWrite = l.Count;
        void Use(Inst? x, int by) { if (x != null && x.Block == b && x.Uses == 1) user[x.Id - first] = by; }
        foreach (Block s in b.Succs)
        {
            int at = -1;
            foreach (Inst p in s.Insts)
            {
                if (p.Op != Op.Phi) break;
                if (at < 0) at = s.Preds.IndexOf(b);
                if (p.Uses > 0) Use(p.Args![at], l.Count - 1);
            }
        }
        for (int k = l.Count - 1; k >= 0; k--)
        {
            Inst i = l[k];
            root[k] = k;
            if (i.Op == Op.Phi) break;
            int u = user[k];
            if (u >= 0 && !Remat(i) && (i.IsPure || i is { Op: Op.Load, Volatile: false }) && depth[u] < MaxDepth
                && (i.Op != Op.Load || nextWrite >= root[u]))
            {
                _deferred[i.Id] = true;
                root[k] = root[u];
                depth[k] = depth[u] + 1;
            }
            if (i.WritesMemory) nextWrite = k;
            Use(i.A, k);
            Use(i.B, k);
            Use(i.C, k);
            if (i.Args != null) foreach (Inst a in i.Args) Use(a, k);
        }
    }

    /// <summary>The values that an instruction reads from locals, through the expressions computed for it.</summary>
    private void Leaves(Inst i, Action<Inst> visit)
    {
        void One(Inst? x)
        {
            if (x == null || Remat(x)) return;
            if (_deferred[x.Id]) Leaves(x, visit); else visit(x);
        }
        One(i.A);
        One(i.B);
        One(i.C);
        if (i.Args != null && i.Op != Op.Phi) foreach (Inst a in i.Args) One(a);
    }

    // ---- sharing ----

    /// <summary>Where a value is needed, as pieces of the numbered code: reads have even numbers, writes odd ones.</summary>
    private sealed class Range
    {
        public Inst Value = null!;
        public Range? Same;                 // merged into
        public List<(int From, int To)> Parts = [];
        public int From => Parts[0].From;
        public int To => Parts[^1].To;
        public Range Find() { Range r = this; while (r.Same != null) r = r.Same; return r; }
    }

    private void Share(int count)
    {
        int blocks = _f.Blocks.Count, words = 0;
        var range = new Range?[count];
        var ranges = new List<Range>();
        var number = new int[count];                    // of the values that live across blocks, from 1
        var across = new List<Inst>();
        var start = new int[blocks + 1];
        for (int k = 0; k < blocks; k++) start[k + 1] = start[k] + 2 * _f.Blocks[k].Insts.Count + 2;
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                if (Wants(i)) ranges.Add(range[i.Id] = new Range { Value = i });

        // Which values cross blocks. A phi is written at the end of every predecessor, an operand of one is read there.
        void Cross(Inst x) { if (number[x.Id] == 0) { across.Add(x); number[x.Id] = across.Count; } }
        foreach (Block b in _f.Blocks)
        {
            foreach (Inst i in b.Insts)
            {
                if (i.Op == Op.Phi) { if (i.Uses > 0) Cross(i); continue; }
                if (!Skipped(i) && !_deferred[i.Id]) Leaves(i, x => { if (x.Block != b) Cross(x); });
            }
            Copies(b, (_, a) => Read(a, x => { if (x.Block != b) Cross(x); }));
        }
        words = (across.Count + 64) / 64;
        var live = new ulong[blocks][];                 // on entry
        var after = new ulong[blocks][];                // on exit
        var reads = new ulong[blocks][];
        var writes = new ulong[blocks][];
        for (int k = 0; k < blocks; k++) { live[k] = new ulong[words]; after[k] = new ulong[words]; reads[k] = new ulong[words]; writes[k] = new ulong[words]; }
        foreach (Block b in _f.Blocks)
        {
            ulong[] r = reads[b.Order], w = writes[b.Order];
            void Up(Inst x) { int n = number[x.Id]; if (n > 0 && (w[n >> 6] >> n & 1) == 0) r[n >> 6] |= 1UL << n; }
            foreach (Inst i in b.Insts)
            {
                if (i.Op == Op.Phi) continue;           // read on, as it was written before
                if (!Skipped(i) && !_deferred[i.Id]) Leaves(i, Up);
                if (number[i.Id] is > 0 and var n) w[n >> 6] |= 1UL << n;
            }
            Copies(b, (_, a) => Read(a, Up));
            Copies(b, (p, _) => { int n = number[p.Id]; w[n >> 6] |= 1UL << n; });
        }
        for (bool changed = true; changed;)
        {
            changed = false;
            for (int k = blocks - 1; k >= 0; k--)
            {
                ulong[] o = after[k], l = live[k], r = reads[k], w = writes[k];
                foreach (Block s in _f.Blocks[k].Succs)
                {
                    ulong[] sl = live[s.Order];
                    for (int j = 0; j < words; j++) o[j] |= sl[j];
                }
                for (int j = 0; j < words; j++)
                {
                    ulong v = r[j] | (o[j] & ~w[j]);
                    if (v != l[j]) { l[j] = v; changed = true; }
                }
            }
        }

        // The pieces, block by block, each from its end.
        var open = new int[count];                      // the end of the piece being made, + 1
        foreach (Block b in _f.Blocks)
        {
            int from = start[b.Order], to = start[b.Order + 1];
            var active = new List<Inst>();
            ulong[] o = after[b.Order];
            void Reaches(Inst x, int at) { if (open[x.Id] == 0) { open[x.Id] = at + 1; active.Add(x); } }
            void Written(Inst x, int at)
            {
                int end = open[x.Id] != 0 ? open[x.Id] - 1 : at + 1;
                open[x.Id] = 0;
                Append(range[x.Id]!, at, end);
            }
            for (int j = 0; j < words; j++)
                for (ulong v = o[j]; v != 0; v &= v - 1) Reaches(across[(j << 6) + System.Numerics.BitOperations.TrailingZeroCount(v) - 1], to);
            int last = to - 2;
            Copies(b, (p, _) => Written(p, last + 1));
            Copies(b, (_, a) => Read(a, x => Reaches(x, last)));
            for (int k = b.Insts.Count - 1; k >= 0; k--)
            {
                Inst i = b.Insts[k];
                if (i.Op == Op.Phi) break;
                int at = from + 2 + 2 * k;
                if (range[i.Id] != null) Written(i, i.Op == Op.Arg ? 0 : at + 1);
                if (!Skipped(i) && !_deferred[i.Id]) Leaves(i, x => Reaches(x, at));
            }
            foreach (Inst x in active)
                if (open[x.Id] != 0) { Append(range[x.Id]!, from, open[x.Id] - 1); open[x.Id] = 0; }
        }

        // A phi takes the local of an operand when they are never needed at the same time.
        foreach (Block b in _f.Blocks)
            Copies(b, (p, a) =>
            {
                if (Remat(a) || _deferred[a.Id]) return;
                Range x = range[p.Id]!.Find(), y = range[a.Id]!.Find();
                if (x == y || x.Parts.Count == 0 || y.Parts.Count == 0 || (x.Value.Op == Op.Arg && y.Value.Op == Op.Arg) || Overlap(x.Parts, y.Parts)) return;
                if (y.Value.Op == Op.Arg) (x, y) = (y, x);
                x.Parts = Union(x.Parts, y.Parts);
                y.Same = x;
            });

        var pool = new Dictionary<char, PriorityQueue<int, int>>();
        foreach (char t in "ilfdv") pool[t] = new();
        var used = new HashSet<int>();
        var order = ranges.FindAll(r => r.Same == null && r.Parts.Count > 0);
        foreach (Range r in order)
            if (r.Value.Op == Op.Arg)
            {
                if (!used.Add((int)r.Value.Imm)) throw new InvalidOperationException($"{_f.Name}: two values for one parameter");
                _local[r.Value.Id] = (int)r.Value.Imm;
                pool[_types[(int)r.Value.Imm]].Enqueue((int)r.Value.Imm, r.To);
            }
        for (int k = 0; k < _f.Params.Length; k++) if (!used.Contains(k)) pool[_types[k]].Enqueue(k, 0);
        order.Sort((x, y) => x.From != y.From ? x.From.CompareTo(y.From) : x.Value.Id.CompareTo(y.Value.Id));
        foreach (Range r in order)
        {
            if (_local[r.Value.Id] >= 0) continue;
            char t = Wop.Char(r.Value.Ty);
            int l = pool[t].TryPeek(out _, out int end) && end <= r.From ? pool[t].Dequeue() : Add(t);
            _local[r.Value.Id] = l;
            pool[t].Enqueue(l, r.To);
        }
        foreach (Range r in ranges) if (r.Same != null) _local[r.Value.Id] = _local[r.Find().Value.Id];
    }

    private void Read(Inst a, Action<Inst> visit)
    {
        if (Remat(a)) return;
        if (_deferred[a.Id]) Leaves(a, visit); else visit(a);
    }

    /// <summary>The moves at the end of a block: a phi of the block after it, and its operand from here.</summary>
    public static void Copies(Block b, Action<Inst, Inst> visit)
    {
        if (b.Term.Op != Op.Br) return;
        Block s = b.Succs[0];
        if (s.Insts[0].Op != Op.Phi) return;
        int at = s.Preds.IndexOf(b);
        foreach (Inst p in s.Insts)
        {
            if (p.Op != Op.Phi) break;
            if (p.Uses > 0) visit(p, p.Args![at]);
        }
    }

    private static void Append(Range r, int from, int to)
    {
        // Blocks come in order, the pieces of one block from its end.
        int k = r.Parts.Count;
        while (k > 0 && r.Parts[k - 1].From > from) k--;
        r.Parts.Insert(k, (from, to));
    }

    private static bool Overlap(List<(int From, int To)> x, List<(int From, int To)> y)
    {
        for (int i = 0, j = 0; i < x.Count && j < y.Count;)
        {
            if (x[i].To <= y[j].From) i++;
            else if (y[j].To <= x[i].From) j++;
            else return true;
        }
        return false;
    }

    private static List<(int From, int To)> Union(List<(int From, int To)> x, List<(int From, int To)> y)
    {
        var u = new List<(int From, int To)>(x.Count + y.Count);
        for (int i = 0, j = 0; i < x.Count || j < y.Count;)
        {
            var p = j == y.Count || (i < x.Count && x[i].From <= y[j].From) ? x[i++] : y[j++];
            if (u.Count > 0 && u[^1].To == p.From) u[^1] = (u[^1].From, p.To); else u.Add(p);
        }
        return u;
    }
}
