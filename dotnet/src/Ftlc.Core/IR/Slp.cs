namespace Ftlc.IR;

/// <summary>Straight-line vectors: stores next to each other whose values are computed alike become one vector store, and so on
/// backwards through what the values are made of. Each vector instruction stands where the last of its lanes was.</summary>
public sealed class Slp
{
    private enum Kind : byte { Inst, Load, Blend, Splat, Const, Gather }

    private sealed class Node
    {
        public Kind Kind;
        public Inst[] Lanes = null!;
        public Node?[] Kids = [];
        public Op Other;                // Blend: the lanes that do this instead of the first lane's operation
        public Inst? Vec;
        public bool Reversed;
        public int Pos => Lanes.Max(l => l.Id);
    }

    private readonly Function _f;
    private Alias? _alias;                               // until the next change
    private readonly HashSet<Inst> _elsewhere;           // values that other blocks, or phis, use
    private Dictionary<Inst, List<Inst>> _users = [];    // in this block
    private Block _b = null!;
    private Mem _m;
    private int _n;
    private Inst[] _stores = [];
    private readonly List<Node> _nodes = [];

    private Slp(Function f) => (_f, _elsewhere) = (f, UsedElsewhere(f));

    public static bool Run(Function f)
    {
        if (Target.Current.VectorBytes < 16) return false;
        // Loops of one block that were made into vectors have nothing left here.
        if (!f.Blocks.Any(b => b.Insts.Count(i => i.Op == Op.Store && !i.Volatile) >= 2)) return false;
        bool bits = false;
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                // The bits of a float, stored as an integer.
                if (i is { Op: Op.Store, Volatile: false, B: { Op: Op.FBits } x } && Size(i.Mem) == Vec.Bytes(x.A!.Ty)) (i.B, i.Mem, bits) = (x.A, Vec.MemOf(x.A.Ty), true);
        if (bits) Passes.Dce(f);
        f.Renumber();
        var s = new Slp(f);
        bool any = false;
        foreach (Block b in f.Blocks)
            for (int budget = 32; budget > 0 && b.Insts.Count < 4000 && s.One(b); budget--) any = true;
        return any;
    }

    private static int Size(Mem m) => Passes.SizeOf(m);
    private static (Inst Base, long Off) At(Inst i) => Alias.Strip(i.A!) is var (at, off) && at.Op == Op.GlobalAddr ? (at, off + at.Imm + i.Imm) : (at, off + i.Imm);
    private static bool SameBase(Inst a, Inst b) => a == b || a.Op == Op.GlobalAddr && b.Op == Op.GlobalAddr && a.Sym == b.Sym;

    private readonly HashSet<(Inst, int)> _tried = [];

    private bool One(Block b)
    {
        _b = b;
        var groups = new List<List<(Inst Store, long Off)>>();
        var bases = new List<(Mem, Inst)>();     // of each group
        foreach (Inst i in b.Insts)
        {
            if (i.Op != Op.Store || i.Volatile || i.Mem >= Mem.V128 || i.B!.IsVec) continue;
            var (at, off) = At(i);
            List<(Inst Store, long Off)>? g = null;
            for (int k = 0; k < groups.Count; k++) if (bases[k] is var (mem, there) && mem == i.Mem && SameBase(there, at)) { g = groups[k]; break; }
            if (g == null) { groups.Add(g = []); bases.Add((i.Mem, at)); }
            // The same place twice: the second starts another group's life, once the first is done.
            bool twice = false;
            foreach (var (_, o) in g) twice |= o == off;
            if (!twice) g.Add((i, off));
        }
        foreach (var g in groups)
        {
            if (g.Count < 2) continue;
            int size = Size(g[0].Store.Mem);
            g.Sort((x, y) => x.Off.CompareTo(y.Off));
            for (int bytes = Target.Current.VectorBytes; bytes >= 16; bytes /= 2)
            {
                int n = bytes / size;
                for (int k = 0; k + n <= g.Count; k++)
                {
                    if (g[k + n - 1].Off - g[k].Off != (n - 1) * size || !_tried.Add((g[k].Store, bytes))) continue;
                    if (Try([.. g.GetRange(k, n).Select(x => x.Store)])) return true;
                }
            }
        }
        return false;
    }

    // ---- which memory operations may change places ----

    private bool Overlap(Inst i, Inst at)
    {
        if (i.Op is not (Op.Load or Op.Store) || i.Volatile) return true;
        _alias ??= new Alias(_f);
        // Types speak only for a load that comes before a store that was in front of it: a store may change the type of memory.
        return _alias.MayOverlap(Alias.Place.Of(i), Alias.Place.Of(at), types: i.Op == Op.Load);
    }

    private bool StoresCanWait()
    {
        int last = _stores.Max(s => s.Id), first = _stores.Min(s => s.Id);
        foreach (Inst i in _b.Insts)
        {
            if (i.Id <= first || i.Id >= last || !i.TouchesMemory || _stores.Contains(i)) continue;
            foreach (Inst s in _stores) if (s.Id < i.Id && Overlap(i, s)) return false;
        }
        return true;
    }

    private bool LoadsCanWait(Inst[] l)
    {
        int last = l.Max(s => s.Id), first = l.Min(s => s.Id);
        foreach (Inst i in _b.Insts)
        {
            if (i.Id <= first || i.Id >= last || !i.WritesMemory || _stores.Contains(i)) continue;
            foreach (Inst s in l) if (s.Id < i.Id && Overlap(i, s)) return false;
        }
        return true;
    }

    // ---- the tree ----

    private Node Make(Kind k, Inst[] lanes, params Node?[] kids)
    {
        var n = new Node { Kind = k, Lanes = lanes, Kids = kids };
        _nodes.Add(n);
        return n;
    }

    private Node Build(Inst[] l, int depth)
    {
        Inst x = l[0];
        if (l.All(i => i.Op is Op.Const or Op.FConst)) return Make(Kind.Const, l);
        if (l.All(i => i == x)) return Make(Kind.Splat, l);
        if (_nodes.Find(n => n.Kind <= Kind.Blend && n.Lanes.AsSpan().SequenceEqual(l)) is { } have) return have;
        Ty t = Vec.ScalarOf(_m);
        if (depth > 12 || _nodes.Count > 60 || l.Any(i => i.Block != _b || i.Ty != t) || l.Distinct().Count() != _n) return Make(Kind.Gather, l);
        if (l.All(i => i.Op == Op.Load && !i.Volatile && i.Mem == _m))
        {
            var (at, off) = At(x);
            int step = 0;
            for (int k = 1; k < _n; k++)
            {
                var (a, o) = At(l[k]);
                int s = !SameBase(a, at) ? 0 : o - off == (long)k * Size(_m) ? 1 : o - off == -(long)k * Size(_m) ? -1 : 0;
                if (s == 0 || k > 1 && s != step) return Make(Kind.Gather, l);
                step = s;
            }
            if (step < 0 && _m is Mem.I8 or Mem.I16 && _n * Size(_m) == 32 || !LoadsCanWait(l)) return Make(Kind.Gather, l);
            Node r = Make(Kind.Load, l);
            r.Reversed = step < 0;
            return r;
        }
        Op other = x.Op;
        foreach (Inst i in l) if (i.Op != x.Op) { other = i.Op; break; }
        if (other != x.Op && !((x.Op, other) is (Op.FAdd, Op.FSub) or (Op.FSub, Op.FAdd) or (Op.Add, Op.Sub) or (Op.Sub, Op.Add))) return Make(Kind.Gather, l);
        if (!l.All(i => i.Op == x.Op || i.Op == other) || l.Any(i => i.Imm != x.Imm) || !Can(x, l)) return Make(Kind.Gather, l);
        Node node = Make(other == x.Op ? Kind.Inst : Kind.Blend, l);
        node.Other = other;
        var a0 = new Inst[_n];
        var b0 = x.B != null ? new Inst[_n] : null;
        for (int k = 0; k < _n; k++)
        {
            (Inst p, Inst? q) = (l[k].A!, l[k].B);
            if (k > 0 && l[k].Op is Op.Add or Op.Mul or Op.And or Op.Or or Op.Xor or Op.FAdd or Op.FMul && Alike(a0[0], q!, k) + Alike(b0![0], p, k) > Alike(a0[0], p, k) + Alike(b0[0], q!, k)) (p, q) = (q!, p);
            a0[k] = p;
            if (b0 != null) b0[k] = q!;
        }
        node.Kids =
        [
            Build(a0, depth + 1),
            b0 == null || x.Op is Op.Shl or Op.Shr or Op.Sar ? null : Build(b0, depth + 1),
            x.C != null ? Build([.. l.Select(i => i.C!)], depth + 1) : null,
        ];
        return node;
    }

    private int Alike(Inst a, Inst b, int k)
    {
        if (a == b) return 3;
        if (a.Op == Op.Load && b.Op == Op.Load)
        {
            var (p, o) = At(a);
            var (q, r) = At(b);
            return SameBase(p, q) ? Math.Abs(r - o) == (long)k * Size(_m) ? 4 : 1 : 0;
        }
        return a.Op == b.Op ? 2 : 0;
    }

    /// <summary>Whether there is a vector instruction for it. Narrow lanes are what a store of the low bits would leave.</summary>
    private bool Can(Inst x, Inst[] l)
    {
        switch (x.Op)
        {
            case Op.Add or Op.Sub or Op.And or Op.Or or Op.Xor or Op.Not or Op.Neg or Op.FAdd or Op.FSub or Op.FMul or Op.FDiv or Op.FSqrt or Op.FNeg or Op.FAbs or Op.Fma or Op.FMin or Op.FMax: return true;
            case Op.Mul: return _m is Mem.I32 or Mem.I16;
            case Op.Shl or Op.Shr or Op.Sar:
                return x.B is { IsConst: true } c && l.All(i => i.B is { IsConst: true } d && d.Imm == c.Imm) && c.Imm >= 0 && c.Imm < 8 * Size(_m)
                    && (_m is Mem.I32 || _m is Mem.I64 && x.Op != Op.Sar || _m is Mem.I16 && x.Op == Op.Shl);
            default: return false;
        }
    }

    // ---- what it costs ----

    private static double Weight(Inst i) => i.Op is Op.FDiv or Op.FSqrt ? 4 : 1;

    private double Cost(Node n)
    {
        bool wide = _n * Size(_m) == 32;
        switch (n.Kind)
        {
            case Kind.Const: return n.Lanes.All(i => i.Imm == 0) ? 0 : 0.6;
            case Kind.Splat: return Vec.IsFloat(_m) || n.Lanes[0].Op == Op.Load ? 1 : 2;
            case Kind.Gather: return (Vec.IsFloat(_m) ? _n - 1 : _n) + (wide ? 1 : 0);
            case Kind.Load:
            {
                double c = n.Reversed ? 2 : 1;
                // A load of what narrower stores have just written waits for them all.
                int first = n.Lanes.Min(l => l.Id);
                foreach (Inst i in _b.Insts)
                    if (i.Id < first && i.Op == Op.Store && !_stores.Contains(i) && Size(i.Mem) < _n * Size(_m) && SameBase(At(i).Base, At(n.Lanes[0]).Base) && n.Lanes.Any(l => Overlap(i, l))) return c + 8;
                return c;
            }
            default: return (n.Kind == Kind.Blend ? 3 : 1) * Weight(n.Lanes[0]) * (wide && Weight(n.Lanes[0]) > 1 ? 2 : 1);
        }
    }

    private void FindUsers()
    {
        _users = [];
        foreach (Inst i in _b.Insts)
        {
            void Use(Inst? v)
            {
                if (v == null || v.Block != _b || i.Op == Op.Phi) return;
                if (!_users.TryGetValue(v, out var l)) _users[v] = l = [];
                if (l.Count == 0 || l[^1] != i) l.Add(i);
            }
            Use(i.A); Use(i.B); Use(i.C);
            if (i.Args != null) foreach (Inst a in i.Args) Use(a);
        }
    }

    private static HashSet<Inst> UsedElsewhere(Function f)
    {
        var s = new HashSet<Inst>();
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                void Use(Inst? v) { if (v != null && (v.Block != b || i.Op == Op.Phi)) s.Add(v); }
                Use(i.A); Use(i.B); Use(i.C);
                if (i.Args != null) foreach (Inst a in i.Args) Use(a);
            }
        return s;
    }

    /// <summary>Whether a user can read the lane of a vector that stands at <paramref name="pos"/>.</summary>
    private bool After(Inst user, int pos) => user.Block != _b || user.Op == Op.Phi || user.Id > pos;

    private bool Try(Inst[] stores)
    {
        (_stores, _m, _n) = (stores, stores[0].Mem, stores.Length);
        _nodes.Clear();
        if (stores.Any(s => s.B!.Ty != Vec.ScalarOf(_m)) || !StoresCanWait()) return false;
        Node root = Build([.. stores.Select(s => s.B!)], 0);
        if (root.Kind is Kind.Gather or Kind.Splat) return false;
        if (root.Kind == Kind.Const) { if (stores.Length - 1 - Cost(root) < 0.3) return false; Emit(root, stores, [], []); return true; }
        FindUsers();
        // What becomes of the scalars: last ones first, for these use the others.
        var dead = new HashSet<Inst>(stores);
        var lane = new Dictionary<Inst, (Node Node, int Lane)>();
        foreach (Node n in _nodes) if (n.Kind <= Kind.Blend) for (int k = 0; k < _n; k++) lane.TryAdd(n.Lanes[k], (n, k));
        var gathered = new Dictionary<Inst, int>();     // the first gather that wants it
        foreach (Node n in _nodes)
            foreach (Node? kid in n.Kids)
                if (kid is { Kind: Kind.Gather or Kind.Splat })
                    foreach (Inst v in kid.Lanes) gathered[v] = Math.Min(gathered.GetValueOrDefault(v, int.MaxValue), n.Pos);
        double saved = stores.Length, cost = 1;
        var taken = new List<Inst>();
        foreach (Inst x in lane.Keys.OrderByDescending(i => i.Id))
        {
            int pos = lane[x].Node.Pos;
            List<Inst> others = [.. _users.GetValueOrDefault(x, []).Where(u => !dead.Contains(u))];
            bool wanted = gathered.TryGetValue(x, out int g), elsewhere = _elsewhere.Contains(x);
            if (others.Any(u => !After(u, pos)) || wanted && g <= pos) continue;
            bool read = others.Count > 0 || wanted || elsewhere;
            // A narrow lane is not all that the scalar was.
            if (read && Size(_m) < 4) continue;
            dead.Add(x);
            saved += Weight(x);
            if (!read) continue;
            taken.Add(x);
            int k = lane[x].Lane;
            cost += Vec.IsFloat(_m) && k == 0 ? 0.2 : k * Size(_m) >= 16 ? 2 : 1;
        }
        foreach (Node n in _nodes) cost += Cost(n);
        if (saved - cost < 1) return false;
        Emit(root, stores, lane, taken);
        return true;
    }

    // ---- the code ----

    private void Emit(Node root, Inst[] stores, Dictionary<Inst, (Node Node, int Lane)> lane, List<Inst> taken)
    {
        Ty t = _n * Size(_m) == 32 ? Ty.V256 : Ty.V128;
        var after = new Dictionary<int, List<Inst>>();
        List<Inst> list = null!;
        void Point(int pos) { if (!after.TryGetValue(pos, out list!)) after[pos] = list = []; }
        Inst Put(Inst i) { i.Block = _b; list.Add(i); return i; }
        Inst V(Op op, Ty ty, Mem m, Inst? a = null, Inst? b = null, Inst? c = null, long imm = 0, bool signed = false) =>
            Put(new Inst(op, ty) { Mem = m, A = a, B = b, C = c, Imm = imm, Signed = signed });
        Inst Bits(Func<int, long> of)
        {
            Span<byte> x = stackalloc byte[32];
            x.Clear();
            for (int k = 0; k < _n; k++)
            {
                long v = of(k);
                for (int j = 0; j < Size(_m); j++) x[k * Size(_m) + j] = (byte)(v >> 8 * j);
            }
            var l = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, long>(x);
            return Put(Vec.Const(t, new VecBits(l[0], l[1], l[2], l[3])));
        }

        var scalars = new Dictionary<Inst, Inst>();
        // The lanes that others read, where the vectors are; so they are there for whatever stands later.
        foreach (Node n in _nodes.Where(n => n.Kind <= Kind.Blend).OrderBy(n => n.Pos))
        {
            Point(n.Pos);
            Inst? a = n.Kind == Kind.Load ? null : Kid(n.Kids[0]!), b = n.Kids.Length > 1 && n.Kids[1] != null ? Kid(n.Kids[1]!) : null, c = n.Kids.Length > 2 && n.Kids[2] != null ? Kid(n.Kids[2]!) : null;
            Inst x = n.Lanes[0];
            if (n.Kind == Kind.Load)
            {
                Inst low = n.Reversed ? n.Lanes[^1] : x;
                n.Vec = Put(new Inst(Op.Load, t) { Mem = Vec.MemOf(t), A = low.A, Imm = low.Imm });
                if (n.Reversed) n.Vec = V(Op.VReverse, t, _m, n.Vec);
            }
            else if (n.Kind == Kind.Blend)
                n.Vec = V(Op.VSelect, t, _m, Bits(k => n.Lanes[k].Op == n.Other ? -1 : 0), Do(n.Other, x, a!, b, null), Do(x.Op, x, a!, b, null));
            else n.Vec = Do(x.Op, x, a!, b, c);
            for (int k = 0; k < _n; k++)
                if (taken.Contains(n.Lanes[k]) && lane[n.Lanes[k]].Node == n) scalars[n.Lanes[k]] = Lane(n.Vec, k);
        }
        Point(stores.Max(s => s.Id));
        Put(new Inst(Op.Store, Ty.None) { Mem = Vec.MemOf(t), A = stores[0].A, Imm = stores[0].Imm, B = root.Vec ?? Kid(root) });

        // The addresses of the first lane may be computed later than the place of the vector: only where it is needed.
        bool far = taken.Any(_elsewhere.Contains);
        foreach (Inst x in taken) if (_elsewhere.Contains(x)) _elsewhere.Add(scalars[x]);
        foreach (Block b in far ? _f.Blocks : [_b])
            foreach (Inst i in b.Insts)
            {
                Inst? Now(Inst? v) => v != null && scalars.TryGetValue(v, out Inst? s) && After(i, lane[v].Node.Pos) ? s : v;
                if (scalars.Count == 0) break;
                i.A = Now(i.A); i.B = Now(i.B); i.C = Now(i.C);
                if (i.Args != null) for (int k = 0; k < i.Args.Length; k++) i.Args[k] = Now(i.Args[k])!;
            }
        var r = new InstList(_b.Insts.Count + 16);
        foreach (Inst i in _b.Insts)
        {
            if (!stores.Contains(i)) r.Add(i);
            if (after.TryGetValue(i.Id, out var l)) r.AddRange(l);
        }
        _b.Insts = r;
        _f.Renumber();
        _alias = null;

        Inst Lane(Inst v, int k)
        {
            if (k * Size(_m) >= 16) (v, k) = (V(Op.VHigh, Ty.V128, _m, v), k - 16 / Size(_m));
            else if (t == Ty.V256) v = V(Op.VLow, Ty.V128, _m, v);
            return V(Op.VExtract, Vec.ScalarOf(_m), _m, v, imm: k);
        }

        Inst Kid(Node n)
        {
            if (n.Vec != null) return n.Vec;
            // Where the list is: just before what uses it.
            Inst Scalar(Inst v) => scalars.GetValueOrDefault(v, v);
            switch (n.Kind)
            {
                case Kind.Const: return Bits(k => n.Lanes[k].Imm);
                case Kind.Splat: return V(Op.VSplat, t, _m, Scalar(n.Lanes[0]));
                default:
                {
                    int half = 16 / Size(_m);
                    Inst Half(int from)
                    {
                        Inst v = V(Op.VScalar, Ty.V128, _m, Scalar(n.Lanes[from]));
                        for (int k = 1; k < half; k++) v = V(Op.VInsert, Ty.V128, _m, v, Scalar(n.Lanes[from + k]), imm: k);
                        return v;
                    }
                    Inst low = Half(0);
                    return t == Ty.V128 ? low : V(Op.VConcat, t, _m, low, Half(half));
                }
            }
        }

        Inst Do(Op op, Inst x, Inst a, Inst? b, Inst? c)
        {
            long top = 1L << (8 * Size(_m) - 1);
            return op switch
            {
                Op.Add or Op.FAdd => V(Op.VAdd, t, _m, a, b),
                Op.Sub or Op.FSub => V(Op.VSub, t, _m, a, b),
                Op.Mul or Op.FMul => V(Op.VMul, t, _m, a, b),
                Op.And => V(Op.VAnd, t, _m, a, b),
                Op.Or => V(Op.VOr, t, _m, a, b),
                Op.Xor => V(Op.VXor, t, _m, a, b),
                Op.FDiv => V(Op.VDiv, t, _m, a, b),
                Op.FMin => V(Op.VMin, t, _m, a, b),
                Op.FMax => V(Op.VMax, t, _m, a, b),
                Op.FSqrt => V(Op.VSqrt, t, _m, a),
                Op.Fma => V(Op.VFma, t, _m, a, b, c),
                Op.Not => V(Op.VXor, t, _m, a, Bits(_ => -1)),
                Op.Neg => V(Op.VSub, t, _m, Bits(_ => 0), a),
                Op.FNeg => V(Op.VXor, t, _m, a, Bits(_ => top)),
                Op.FAbs => V(Op.VAnd, t, _m, a, Bits(_ => ~top)),
                _ => V(op switch { Op.Shl => Op.VShl, Op.Shr => Op.VShr, _ => Op.VSar }, t, _m, a, Put(new Inst(Op.Const, Ty.I32) { Imm = x.B!.Imm })),
            };
        }
    }
}
