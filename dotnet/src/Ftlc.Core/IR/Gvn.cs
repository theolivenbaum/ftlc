using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ftlc.IR;

/// <summary>Global value numbering: a value computed already on every way here is not computed again. Loads take the value that
/// an earlier load or store left, also when that differs from way to way (then a phi joins them).</summary>
public sealed class Gvn
{
    private readonly Function _f;
    private readonly Alias _alias;
    private Inst[] _mem = [];                       // what reads or writes memory, in order
    private readonly int[] _from;                   // by block: where its part begins
    private readonly List<Inst>?[] _phis;           // to insert
    private readonly List<Inst> _entry = [];        // constants found elsewhere
    private int[] _heads;
    private int _mask;
    private int[] _next;
    private Inst[] _items;
    // Of an earlier one on this thread.
    [ThreadStatic] private static (Inst[] Mem, int[] From, int[] Heads, int[] Next, Inst[] Items)? _old;
    private int _count;
    private bool _any;

    private Gvn(Function f)
    {
        _f = f;
        f.Dominators();
        _alias = new Alias(f);      // (Numbers the instructions. Hashes use that: those of new ones are all the same.)
        int blocks = f.Blocks.Count;
        (_mem, _from, _heads, _next, _items) = _old ?? ([], [], [], new int[64], new Inst[64]);
        _old = null;
        if (_from.Length <= blocks) _from = new int[blocks + blocks / 4 + 1];
        _phis = new List<Inst>?[blocks];
        int n = 16;
        while (n < f.Entry.Insts.Count + 8 * blocks) n *= 2;
        Heads(n);
    }

    public static bool Run(Function f)
    {
        var g = new Gvn(f);
        g.Twins();
        g.Number();
        g._alias.Done();
        _old = (g._mem, g._from, g._heads, g._next, g._items);
        return g._any;
    }

    private static bool Touches(Inst i) => i.Op == Op.Load || i.WritesMemory;

    private static bool Floats(Inst i) => i.Op is Op.Const or Op.FConst or Op.GlobalAddr or Op.FuncAddr or Op.TlsAddr or Op.LabelAddr;

    private void Number()
    {
        int count = _from[0] = 0;
        foreach (Block b in _f.Blocks)
        {
            foreach (Inst i in b.Insts) if (Touches(i)) count++;
            _from[b.Order + 1] = count;
        }
        if (_mem.Length < count) _mem = new Inst[count + count / 4];
        count = 0;
        foreach (Block b in _f.Blocks) foreach (Inst i in b.Insts) if (Touches(i)) _mem[count++] = i;
        foreach (Block b in _f.Blocks)
        {
            List<Inst> l = b.Insts;
            Span<Inst> s = CollectionsMarshal.AsSpan(l);
            int to = 0, at = 0;
            foreach (Inst i in s)
            {
                i.ResolveOps();
                bool touches = Touches(i);
                if (touches) at++;
                if (i.Op == Op.Load && !i.Volatile) { if (Load(b, i, at - 1)) continue; }
                else if (i.Op == Op.Store && !i.Volatile) { if (Stored(b, i, at - 1)) { _any = true; i.Op = Op.Unreachable; continue; } }
                if (i.IsPure || i.IsPureCall)
                {
                    if (Find(i, b) is { } found)
                    {
                        found.Nsw &= i.Nsw;
                        i.Fwd = found;
                        _any = true;
                        continue;
                    }
                    if (b != _f.Entry && Floats(i))
                    {
                        i.Block = _f.Entry;
                        _entry.Add(i);
                        continue;
                    }
                }
                s[to++] = i;
            }
            l.RemoveRange(to, l.Count - to);
        }
        for (int k = 0; k < _phis.Length; k++) if (_phis[k] is { } p) _f.Blocks[k].Insts.InsertRange(0, p);
        if (_entry.Count > 0) _f.Entry.Insts.InsertRange(0, _entry);
        if (_any) _f.ResolveAll();
    }

    // ---- phis that are always equal ----

    private const int Steps = 40;
    private readonly List<(Inst A, Inst B)> _equal = [];
    private int _steps;

    /// <summary>Counters that start and go on alike are one: two phis are equal if that follows from their being equal.</summary>
    private void Twins()
    {
        foreach (Block b in _f.Blocks)
        {
            List<Inst> l = b.Insts;
            for (int k = 1; k < l.Count && l[k].Op == Op.Phi && k < 48; k++)
                for (int j = 0; j < k; j++)
                {
                    Inst p = l[j], q = l[k];
                    if (p.Fwd != null || p.Ty != q.Ty || p.Args!.Length == 0 || p.Args[0].Resolve() != q.Args![0].Resolve() && p.Args[^1].Resolve() != q.Args[^1].Resolve()) continue;
                    _equal.Clear();
                    _steps = 0;
                    if (!Alike(p, q)) continue;
                    q.Fwd = p;
                    _any = true;
                    break;
                }
        }
        if (_any) foreach (Block b in _f.Blocks) b.Insts.RemoveAll(i => i is { Op: Op.Phi, Fwd: not null });
    }

    private bool Alike(Inst x, Inst y)
    {
        (x, y) = (x.Resolve(), y.Resolve());
        if (x == y || _equal.Contains((x, y))) return true;
        if (x.Op != y.Op || x.Ty != y.Ty || ++_steps > Steps) return false;
        if (x.Op == Op.Phi)
        {
            if (x.Block != y.Block) return false;
            _equal.Add((x, y));
            for (int k = 0; k < x.Args!.Length; k++) if (!Alike(x.Args[k], y.Args![k])) return false;
            return true;
        }
        if (!x.IsPure || x.Args != null || y.Args != null || x.Imm != y.Imm || x.Sym != y.Sym || x.Fn != y.Fn || x.Signed != y.Signed || x.Mem != y.Mem || !Equals(x.Bits, y.Bits)) return false;
        return Both(x.A, y.A) && Both(x.B, y.B) && Both(x.C, y.C);

        bool Both(Inst? a, Inst? b) => a == null || b == null ? a == b : Alike(a, b);
    }

    // ---- pure values ----

    private static bool Commutes(Op o) => o is Op.Add or Op.Mul or Op.And or Op.Or or Op.Xor or Op.Eq or Op.Ne or Op.MulHS or Op.MulHU or Op.FAdd or Op.FMul or Op.FEq or Op.FNe;

    private static int Hash(Inst i)
    {
        int a = i.A?.Id + 1 ?? 0, b = i.B?.Id + 1 ?? 0;
        if (Commutes(i.Op)) (a, b) = (Math.Min(a, b), Math.Max(a, b));
        uint h = (uint)i.Op * 31 + (uint)i.Ty;
        h = (h ^ (uint)a) * 0x9E3779B1;
        h = (h ^ (h >> 15) ^ (uint)b) * 0x85EBCA77;
        h = (h ^ (h >> 13) ^ (uint)(i.C?.Id ?? 0)) * 0xC2B2AE3D;
        h = (h ^ (h >> 16) ^ (uint)i.Imm ^ (uint)(i.Imm >> 32) ^ (uint)(i.Bits?.GetHashCode() ?? 0)) * 0x9E3779B1;
        // (By reference; no result depends on the order within a bucket but for equal values, which share it always.)
        if (((object?)i.Sym ?? i.Fn) is { } o) h = (h ^ (h >> 15) ^ (uint)RuntimeHelpers.GetHashCode(o)) * 0x9E3779B1;
        if (i.Args != null) foreach (Inst x in i.Args) h = (h ^ (h >> 15) ^ (uint)x.Id) * 0x9E3779B1;
        return (int)(h ^ (h >> 16));
    }

    private static bool Equal(Inst x, Inst y) => x.Op == y.Op && x.Ty == y.Ty && x.Imm == y.Imm && x.C == y.C && x.Sym == y.Sym && x.Fn == y.Fn
        && x.Signed == y.Signed && x.Mem == y.Mem && Equals(x.Bits, y.Bits) && (x.Args == y.Args || x.Args != null && y.Args != null && x.Args.AsSpan().SequenceEqual(y.Args)) && ((x.A == y.A && x.B == y.B) || (x.A == y.B && x.B == y.A && Commutes(x.Op)));

    private Inst? Find(Inst i, Block b)
    {
        // An instruction made here has no number of its own yet: it is compared all the same.
        int h = Hash(i) & _mask;
        bool floats = Floats(i);
        int tries = 100;            // among equal ones in blocks that do not lead here
        for (int k = _heads[h]; k != 0; k = _next[k])
        {
            Inst c = _items[k];
            if (!Equal(c, i)) continue;
            if (floats || c.Block == b || c.Block.Dominates(b)) return c;
            if (--tries == 0) break;
        }
        if (++_count == _items.Length) { Array.Resize(ref _items, 2 * _count); Array.Resize(ref _next, 2 * _count); }
        if (_count > 2 * (_mask + 1)) { Grow(); h = Hash(i) & _mask; }
        _items[_count] = i;
        _next[_count] = _heads[h];
        _heads[h] = _count;
        return null;
    }

    private void Heads(int n)
    {
        _mask = n - 1;
        if (_heads.Length < n) _heads = new int[n]; else Array.Clear(_heads, 0, n);
    }

    private void Grow()
    {
        Heads(4 * (_mask + 1));
        for (int k = 1; k < _count; k++)
        {
            int h = Hash(_items[k]) & _mask;
            _next[k] = _heads[h];
            _heads[h] = k;
        }
    }

    // ---- loads ----

    private const int Budget = 300;
    private int _budget;
    private Alias.Place _place;
    private Inst _root = null!;                         // of the address
    private Mem _want;
    private readonly Dictionary<int, Inst> _in = [];    // the value at the start of a block; phis that may turn out trivial
    private readonly List<Inst> _made = [], _spare = [];     // (Most searches find nothing: their phis are used again.)

    private bool Load(Block b, Inst i, int at)
    {
        _budget = Budget;
        _place = Alias.Place.Of(i);
        _want = i.Mem;
        _in.Clear();
        _made.Clear();
        _root = Alias.Strip(i.A!).Base;
        Inst? v = Out(b, at);
        if (v == null) { _spare.AddRange(_made); return false; }
        if (_made.Count > 0 && (v = Settle(v, i)) == null) return false;
        v = v.Resolve();
        if (v == i) return false;
        _any = true;
        if (i.Mem is Mem.I8 or Mem.I16)
        {
            if (!(v.Op == Op.Load && v.Signed == i.Signed && v.Mem == i.Mem))
            {
                Turn(i.Mem == Mem.I8 ? i.Signed ? Op.SExt8 : Op.ZExt8 : i.Signed ? Op.SExt16 : Op.ZExt16);
                return false;
            }
        }
        else if (v.Ty != i.Ty)
        {
            if (v.Ty >= Ty.V128 || i.Ty >= Ty.V128) return false;
            Turn(i.Ty is Ty.F32 or Ty.F64 ? Op.BitsF : Op.FBits);
            return false;
        }
        i.Fwd = v;
        return true;

        void Turn(Op o) => (i.Op, i.A, i.Imm, i.Signed, i.Tag, i.Mem) = (o, v, 0, false, 0, Mem.I8);
    }

    /// <summary>Whether a store writes what is there already.</summary>
    private bool Stored(Block b, Inst i, int at)
    {
        _budget = 24;
        _root = Alias.Strip(i.A!).Base;
        // A store of another type in between ends the object that was there: this one makes it anew.
        _place = Alias.Place.Of(i) with { Tag = 0 };
        _want = i.Mem;
        while (true)
        {
            if (Scan(b, at, out bool stop) is { } v) return v.Resolve() == i.B && v.Ty == i.B.Ty;
            if (stop || b.Preds.Count != 1 || Above(b)) return false;
            b = b.Preds[0];
            at = Touching(b);
        }
    }

    private int Touching(Block b) => _from[b.Order + 1] - _from[b.Order];

    /// <summary>The value at the end of a block, or before its access number <paramref name="at"/>.</summary>
    private Inst? Out(Block b, int at)
    {
        if (Scan(b, at, out bool stop) is { } v) return v;
        if (stop || --_budget < 0 || Above(b)) return null;
        if (_in.TryGetValue(b.Order, out Inst? have)) return have;
        if (b.Preds.Count == 1) return Out(b.Preds[0], Touching(b.Preds[0]));
        if (b.Preds.Count > 16 || _made.Count > 12) return null;
        Inst phi;
        if (_spare.Count == 0) phi = new Inst(Op.Phi, Ty.None);
        else { phi = _spare[^1]; _spare.RemoveAt(_spare.Count - 1); }
        phi.Block = b;
        if (phi.Args?.Length != b.Preds.Count) phi.Args = new Inst[b.Preds.Count];
        _in[b.Order] = phi;
        _made.Add(phi);
        for (int k = 0; k < phi.Args.Length; k++)
        {
            Block p = b.Preds[k];
            if (Out(p, Touching(p)) is not { } x) return null;
            phi.Args[k] = x;
        }
        return phi;
    }

    /// <summary>Above the definition of the address there is no such place (or, in a loop, another one).</summary>
    private bool Above(Block b) => b == _f.Entry || (_root.Block == b && !Floats(_root));

    /// <summary>The value that the block leaves at the place; <paramref name="stop"/>: something else may have been written.</summary>
    private Inst? Scan(Block b, int at, out bool stop)
    {
        stop = false;
        for (int k = _from[b.Order] + at - 1; k >= _from[b.Order]; k--)
        {
            Inst m = _mem[k];
            if (--_budget < 0) { stop = true; return null; }
            switch (m.Op)
            {
                case Op.Load:
                    if (!m.Volatile && Fits(m, m.Ty) && _alias.Same(Alias.Place.Of(m), _place)) return m;
                    break;
                case Op.Store:
                {
                    Alias.Place p = Alias.Place.Of(m);
                    if (Fits(m, m.B!.Ty) && _alias.Same(p, _place)) { if (!m.Volatile) return m.B; stop = true; return null; }
                    if (_alias.MayOverlap(p, _place)) { stop = true; return null; }
                    break;
                }
                default:
                    if (m.WritesMemory && _alias.Clobbers(m, _place)) { stop = true; return null; }
                    break;
            }
        }
        return null;
    }

    // The same width; F32 and I32 differ only in the register.
    private bool Fits(Inst m, Ty _) => Alias.SizeOf(m.Mem) == Alias.SizeOf(_want);

    /// <summary>Gives the phis made for a load their types, and drops those that join one value only.</summary>
    private Inst? Settle(Inst v, Inst load)
    {
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (Inst p in _made)
            {
                if (p.Fwd != null) continue;
                Inst? one = null;
                bool many = false;
                foreach (Inst a0 in p.Args!)
                {
                    Inst a = a0.Resolve();
                    if (a == load) a = v.Resolve();     // the last time around
                    if (a == p || a == one) continue;
                    if (one != null) many = true;
                    one = a;
                }
                if (many || one == null) continue;
                p.Fwd = one;
                changed = true;
            }
        }
        v = v.Resolve();
        if (v == load || !(v.Op == Op.Phi && v.Ty == Ty.None)) return v;
        // One type for all.
        Ty ty = Ty.None;
        foreach (Inst p in _made)
            if (p.Fwd == null)
                foreach (Inst a0 in p.Args!)
                {
                    Inst a = a0.Resolve();
                    Ty t = a.Ty;
                    if (t == Ty.None || a == load) continue;
                    if (ty != Ty.None && t != ty) return null;
                    ty = t;
                }
        if (ty == Ty.None) return null;
        foreach (Inst p in _made)
        {
            if (p.Fwd != null) continue;
            p.Ty = ty;
            for (int k = 0; k < p.Args!.Length; k++) if ((p.Args[k] = p.Args[k].Resolve()) == load) p.Args[k] = v;
            (_phis[p.Block.Order] ??= []).Add(p);
        }
        return v;
    }
}
