using System.Runtime.InteropServices;

namespace Ftlc.IR;

/// <summary>Sums, products and bit operations of several values in an order that waits less (src/ir/reassoc.cpp): what a loop
/// carries around comes last, after the other values have been joined; elsewhere the value that is ready last.</summary>
public sealed class Reassoc
{
    private const int Most = 64;

    private struct Item { public Inst V; public int Key, Height; }

    private readonly Function _f;
    private readonly Dictionary<Inst, int> _pos = [], _height = [];
    private readonly Dictionary<Inst, Inst> _user = [];      // the last one that was seen, for values with one use
    private readonly List<Inst> _leaves = [], _inner = [];
    private readonly HashSet<Inst> _dead = [], _seen = [];
    private readonly List<(Inst V, int Key)> _made = [];
    private Block _b = null!;
    private int _steps;

    private Reassoc(Function f) { _f = f; }

    /// <summary>After Dominators and CountUses.</summary>
    public static bool Run(Function f)
    {
        bool any = false;
        Reassoc? r = null;
        foreach (Block b in f.Blocks)
        {
            if (!Candidate(b)) continue;
            r ??= new Reassoc(f);
            any |= r.InBlock(b);
        }
        return any;
    }

    private static bool Joins(Inst i) => i.Op is (Op.Add or Op.Mul or Op.And or Op.Or or Op.Xor) && (i.Ty is Ty.I32 or Ty.I64);
    private static bool Alike(Inst v, Inst n) => n.Op == v.Op && n.Ty == v.Ty && n.Block == v.Block;
    private static bool Compares(Inst i) => i.IsCmp || i.IsFCmp || i.Op == Op.ZExt && Compares(i.A!);
    private static bool Header(Inst phi) => phi.Block.LoopHead == phi.Block;

    private static bool Candidate(Block b)
    {
        foreach (Inst i in b.Insts)
            if (Joins(i) && !i.B!.IsConst && (Alike(i, i.A!) && !i.A!.B!.IsConst || Alike(i, i.B) && !i.B.B!.IsConst)) return true;
        return false;
    }

    private static Inst Operand(Inst i, int k)
    {
        if (i.A is { } a && k-- == 0) return a;
        if (i.B is { } b && k-- == 0) return b;
        if (i.C is { } c && k-- == 0) return c;
        return i.Args![k];
    }

    private static int Latency(Inst i) => i.Op switch { Op.Phi or Op.Const => 0, Op.Load => 4, Op.Mul => 3, Op.Call => 5, _ => 1 };

    private bool InBlock(Block b)
    {
        _b = b;
        _pos.Clear(); _height.Clear(); _user.Clear(); _dead.Clear(); _made.Clear();
        Span<Inst> all = CollectionsMarshal.AsSpan(b.Insts);
        for (int k = 0; k < all.Length; k++)
        {
            _pos[all[k]] = k;
            if (all[k].Op != Op.Phi && Joins(all[k])) { _user[all[k].A!] = all[k]; _user[all[k].B!] = all[k]; }
        }
        bool any = false;
        foreach (Inst v in all)
        {
            int h = 0;
            if (v.Op != Op.Phi) for (int k = v.OpCount - 1; k >= 0; k--) if (Operand(v, k) is var o && o.Block == b) h = Math.Max(h, _height.GetValueOrDefault(o));
            _height[v] = v.Op == Op.Phi ? 0 : h + Latency(v);
            if (!Joins(v) || !Alike(v, v.A!) && !Alike(v, v.B!)) continue;
            if (v.Uses == 1 && _user.TryGetValue(v, out Inst? u) && Alike(v, u)) continue;      // not the last of its chain
            _leaves.Clear(); _inner.Clear();
            if (!Walk(v, v, 0) || _inner.Count == 0) continue;
            any |= Order(v);
        }
        if (!any) return false;
        // What is new goes behind the last of its operands.
        var was = new List<Inst>(b.Insts);
        b.Insts.Clear();
        _made.Sort((x, y) => x.Key != y.Key ? x.Key.CompareTo(y.Key) : _height[x.V].CompareTo(_height[y.V]));
        int m = 0;
        for (; m < _made.Count && _made[m].Key < 0; m++) b.Insts.Add(_made[m].V);
        for (int k = 0; k < was.Count; k++)
        {
            if (!_dead.Contains(was[k])) b.Insts.Add(was[k]);
            for (; m < _made.Count && _made[m].Key == k; m++) b.Insts.Add(_made[m].V);
        }
        return true;
    }

    private bool Walk(Inst root, Inst n, int depth)
    {
        if (depth > 0 && !(Alike(root, n) && n.Uses == 1))
        {
            _leaves.Add(n);
            return _leaves.Count <= Most;
        }
        if (depth > 0) _inner.Add(n);
        return Walk(root, n.A!, depth + 1) && Walk(root, n.B!, depth + 1);
    }

    private bool Order(Inst v)
    {
        Inst? constant = null, carried = null;
        int first = _pos[v], firstPhi = 0;
        foreach (Inst n in _inner) first = Math.Min(first, _pos[n]);
        foreach (Inst p in _b.Insts) { if (p.Op != Op.Phi) break; firstPhi++; }
        var items = new List<Item>(_leaves.Count);
        bool loops = false;
        foreach (Inst l in _leaves)
        {
            // (Sums of compares are counted in other ways.)
            if (v.Op == Op.Add && Compares(l)) return false;
            if (l.IsConst) { if (constant != null) return false; constant = l; continue; }
            if (l.Op == Op.Phi && Header(l))
            {
                loops = true;
                if (Around(l, v)) { if (carried != null) return false; carried = l; continue; }
            }
            bool here = l.Block == _b;
            items.Add(new Item { V = l, Key = Math.Max(Math.Max(here ? _pos[l] : -1, first - 1), firstPhi - 1), Height = here ? _height[l] : 0 });
        }
        if (carried != null)
        {
            // Already the last one?
            if (v.A == carried || v.B == carried || items.Count == 0 || items.Count + (constant != null ? 1 : 0) < 2) return false;
            _seen.Clear();
            _steps = 512;
            foreach (Item it in items) if (Carried(it.V, carried)) return false;
            items.Sort((x, y) => x.Key.CompareTo(y.Key));
            Item all = Chain(v, items);
            Finish(v, constant == null ? all : Make(v, all, new Item { V = constant, Key = constant.Block == _b ? _pos[constant] : -1 }), carried);
            return true;
        }
        if (loops || items.Count < 3) return false;
        items.Sort((x, y) => x.Key.CompareTo(y.Key));
        int late = 0;
        for (int k = 1; k < items.Count; k++) if (items[k].Height >= items[late].Height) late = k;
        Item last = items[late];
        items.RemoveAt(late);
        int one = Latency(v), h = items[0].Height;
        for (int k = 1; k < items.Count; k++) h = Math.Max(h, items[k].Height) + one;
        h = Math.Max(h, last.Height) + one;
        if (constant != null) h += one;
        if (h >= _height[v]) return false;
        Item rest = Chain(v, items);
        if (constant != null) { rest = Make(v, rest, last); Finish(v, rest, constant); }
        else Finish(v, rest, last.V);
        return true;
    }

    private Item Chain(Inst v, List<Item> items)
    {
        Item x = items[0];
        for (int k = 1; k < items.Count; k++) x = Make(v, x, items[k]);
        return x;
    }

    private Item Make(Inst v, Item x, Item y)
    {
        var n = new Inst(v.Op, v.Ty) { A = x.V, B = y.V, Block = _b, Pos = v.Pos, Uses = 1 };
        int h = Math.Max(x.Height, y.Height) + Latency(v), key = Math.Max(x.Key, y.Key);
        _height[n] = h;
        _made.Add((n, key));
        _pos[n] = key;
        return new Item { V = n, Key = key, Height = h };
    }

    private void Finish(Inst v, Item x, Inst last)
    {
        foreach (Inst n in _inner) _dead.Add(n);
        (v.A, v.B, v.Nsw) = (x.V, last, false);
        _height[v] = Math.Max(x.Height, last.Block == _b ? _height.GetValueOrDefault(last) : 0) + Latency(v);
    }

    /// <summary>The next value of the phi comes from v.</summary>
    private bool Around(Inst phi, Inst v)
    {
        for (int k = 0; k < phi.Args!.Length; k++)
        {
            if (!phi.Block.Dominates(phi.Block.Preds[k])) continue;
            _seen.Clear();
            _steps = 512;
            if (Reaches(phi.Args[k], v)) return true;
        }
        return false;
    }

    private bool Reaches(Inst x, Inst to)
    {
        if (x == to) return true;
        if (x.Op is Op.Phi or Op.Load || !_seen.Add(x) || --_steps < 0) return false;
        for (int k = x.OpCount - 1; k >= 0; k--) if (Reaches(Operand(x, k), to)) return true;
        return false;
    }

    /// <summary>The value waits for the last round itself.</summary>
    private bool Carried(Inst x, Inst phi)
    {
        if (x.Block != _b || !_seen.Add(x)) return false;
        if (--_steps < 0) return true;
        if (x.Op == Op.Phi) return x == phi || Header(x) && !Counts(x);
        if (x.Op is Op.Load or Op.Call) return false;
        for (int k = x.OpCount - 1; k >= 0; k--) if (Carried(Operand(x, k), phi)) return true;
        return false;
    }

    private static bool Counts(Inst q)
    {
        for (int k = 0; k < q.Args!.Length; k++)
        {
            Inst v = q.Args[k];
            if (v == q || !q.Block.Dominates(q.Block.Preds[k])) continue;
            if (!(v.Op is Op.Add or Op.Sub && v.A == q && (v.B!.IsConst || v.B.Block != v.Block))) return false;
        }
        return true;
    }
}
