namespace Ftlc.IR;

/// <summary>32-bit counters that index memory become 64-bit ones: no extension in the loop, and addresses the machine can
/// compute. Signed overflow is undefined, so what is computed wide and what is extended afterwards agree; an unsigned
/// counter needs a bound that shows it does not wrap.</summary>
public sealed class Widen
{
    private const byte S = 1, Z = 2;                // equal to the sign extension, to the zero extension

    private readonly Function _f;
    private readonly Dictionary<Inst, (Inst Wide, byte As, long Lo, long Hi)> _map = [];
    private readonly Dictionary<Inst, bool> _set = [];
    private readonly List<(Inst After, Inst New)> _new = [];

    private Widen(Function f) => _f = f;

    public static bool Run(Function f)
    {
        bool ext = false;
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) ext |= i.Op is Op.SExt or Op.ZExt;
        return ext && new Widen(f).Go();
    }

    private bool Go()
    {
        LoopPasses.Preheaders(_f);
        if (_f.Loops.Count > 0) Counters();
        return Extensions() | _map.Count > 0;
    }

    private void Counters()
    {
        // Values with an extension on the way of their uses.
        foreach (Block b in _f.Blocks) foreach (Inst i in b.Insts) i.Num = 0;
        for (int k = _f.Blocks.Count - 1; k >= 0; k--)
        {
            Block b = _f.Blocks[k];
            for (int j = b.Insts.Count - 1; j >= 0; j--)
            {
                Inst i = b.Insts[j];
                int want = i.Op switch { Op.SExt => S, Op.ZExt => Z, Op.Add or Op.Sub or Op.Mul or Op.Shl when i.Ty == Ty.I32 => i.Num, _ => 0 };
                if (want == 0 || b.Loop == null) continue;
                i.A!.Num |= want;
                if (i.B != null) i.B.Num |= want;
            }
        }
        foreach (Loop l in _f.Loops)
        {
            if (l.Preheader is not { } pre) continue;
            foreach (Inst p in l.Head.Insts.ToArray())
            {
                if (p.Op != Op.Phi) break;
                if (p.Ty == Ty.I32) Counter(l, pre, p);
            }
        }
    }

    private void Counter(Loop l, Block pre, Inst p)
    {
        _set.Clear();
        bool nsw = true;
        int wanted = p.Num;
        long least = 0;         // of the steps
        bool Grow(Inst v)
        {
            if (v == p || _set.ContainsKey(v)) return true;
            if (_set.Count > 12 || !l.Has(v.Block)) return false;
            wanted |= v.Num;
            switch (v.Op)
            {
                case Op.Add or Op.Sub:
                {
                    Inst a = v.A!, b = v.B!;
                    if (v.Op == Op.Add && !l.Has(a.Block)) (a, b) = (b, a);
                    if (l.Has(b.Block)) return false;
                    nsw &= v.Nsw;
                    least = b.IsConst ? Math.Min(least, v.Op == Op.Add ? b.Imm : -b.Imm) : long.MinValue;
                    _set.Add(v, false);
                    return Grow(a);
                }
                case Op.Phi:
                    _set.Add(v, false);
                    foreach (Inst a in v.Args!) if (!Grow(a)) return false;
                    return true;
                default: return false;
            }
        }
        Inst start = null!;
        for (int k = 0; k < p.Args!.Length; k++)
            if (l.Head.Preds[k] == pre) start = p.Args[k];
            else if (!Grow(p.Args[k])) return;
        if (wanted == 0 || _set.Count == 0) return;
        byte kind = 0;
        long lo = long.MinValue, hi = long.MaxValue;
        if (nsw)
        {
            kind = S;
            // Never below a start that is not negative.
            if (start is { IsConst: true, Imm: >= 0 } && least >= 0) kind |= Z;
        }
        if (Bound(l, p, start, out lo, out hi, out bool unsignedOk))
        {
            if (hi <= int.MaxValue && lo >= 0) kind = S | Z;
            else if (hi != long.MaxValue && lo >= 0) kind |= Z;
        }
        if (kind == 0 && unsignedOk) kind = Z;
        if ((kind & wanted) == 0) return;
        // The wide twins.
        var w = new Inst(Op.Phi, Ty.I64) { Block = l.Head };
        _map[p] = (w, kind, lo, hi);
        Inst Ext(Inst x)
        {
            if (x.IsConst) return AtEnd(pre, new Inst(Op.Const, Ty.I64) { Imm = (kind & S) != 0 ? x.Imm : (uint)x.Imm });
            return AtEnd(pre, new Inst((kind & S) != 0 ? Op.SExt : Op.ZExt, Ty.I64) { A = x });
        }
        Inst Twin(Inst v)
        {
            if (_map.TryGetValue(v, out var have)) return have.Wide;
            Inst t;
            if (v.Op == Op.Phi)
            {
                t = new Inst(Op.Phi, Ty.I64) { Block = v.Block, Args = new Inst[v.Args!.Length] };
                _map[v] = (t, kind, long.MinValue, long.MaxValue);
                for (int k = 0; k < t.Args.Length; k++) t.Args[k] = Twin(v.Args[k]);
            }
            else
            {
                bool swap = v.Op == Op.Add && !l.Has(v.A!.Block);
                Inst a = Twin(swap ? v.B! : v.A!), c = swap ? v.A! : v.B!;
                // An unsigned counter may count by adding a negative number only when it is known not to wrap.
                t = new Inst(v.Op, Ty.I64) { A = a, B = kind == Z && c.IsConst ? AtEnd(pre, new Inst(Op.Const, Ty.I64) { Imm = c.Imm }) : Ext(c), Block = v.Block, Nsw = true };
                _map[v] = (t, kind, long.MinValue, long.MaxValue);
            }
            _new.Add((v, t));
            return t;
        }
        w.Args = new Inst[p.Args.Length];
        for (int k = 0; k < w.Args.Length; k++) w.Args[k] = l.Head.Preds[k] == pre ? Ext(start) : Twin(p.Args[k]);
        _new.Add((p, w));
    }

    private static Inst AtEnd(Block b, Inst i)
    {
        i.Block = b;
        b.Insts.Insert(b.Insts.Count - 1, i);
        return i;
    }

    /// <summary>The values of a counter that goes up by a constant and is compared at the only latch. True when both ends are
    /// constants; <paramref name="noWrap"/>: at least it never wraps as an unsigned number.</summary>
    public static bool Bound(Loop l, Inst p, Inst start, out long lo, out long hi, out bool noWrap)
    {
        lo = long.MinValue;
        hi = long.MaxValue;
        noWrap = false;
        if (l.Latches.Count != 1 || p.Args!.Length != 2) return false;
        Block latch = l.Latches[0];
        Inst v = p.Args[l.Head.Preds.IndexOf(latch)], t = latch.Term;
        if (v is not { Op: Op.Add, B: { IsConst: true, Imm: > 0 and var step } } || v.A != p || t.Op != Op.CondBr || !t.A!.IsCmp) return false;
        Inst c = t.A;
        Op op = t.Targets![0] == l.Head ? c.Op : Simplify.Invert(c.Op);
        if (t.Targets[0] == t.Targets[1]) return false;
        Inst n = c.B!;
        if (c.A != v)
        {
            if (c.B != v) return false;
            n = c.A!;
            op = Simplify.Mirror(op);
        }
        if (l.Has(n.Block)) return false;
        bool w = p.Ty == Ty.I64;
        // Stays while v < n: p is below n every time but the first.
        if (op == Op.Ult && step == 1 && start.IsConst && start.Imm != -1) noWrap = true;
        if (!n.IsConst || !start.IsConst || start.Imm < 0) return false;
        long s = start.Imm, e = n.Imm;
        if (op is Op.Ult or Op.Ule && !w) e = (uint)e;
        if (e < 0) return false;
        if (op is Op.Sle or Op.Ule) { if (e == long.MaxValue) return false; e++; }
        else if (op == Op.Ne) { if (e < s + step || (e - s) % step != 0) return false; }
        else if (op is not (Op.Slt or Op.Ult)) return false;
        long top = w ? long.MaxValue : op is Op.Ult or Op.Ule ? uint.MaxValue : int.MaxValue;
        // The last one added must not wrap either.
        if (Math.Max(e - 1, s) > top - step) return false;
        lo = s;
        hi = Math.Max(s, e - 1);
        noWrap = true;
        return true;
    }

    // ---- extensions of sums ----

    private Block _at = null!;
    private List<Inst> _out = null!;

    private bool Extensions()
    {
        bool any = false;
        var after = new Dictionary<Inst, List<Inst>>();
        foreach (var (v, t) in _new)
        {
            if (!after.TryGetValue(v, out List<Inst>? l)) after[v] = l = [];
            l.Add(t);
        }
        foreach (Block b in _f.Blocks)
        {
            _at = b;
            _out = new List<Inst>(b.Insts.Count + 4);
            int phis = 0;
            foreach (Inst i in b.Insts)
            {
                i.ResolveOps();
                switch (i.Op)
                {
                    case Op.SExt or Op.ZExt when i.A!.Ty == Ty.I32 && Worth(i.A, i.Op == Op.SExt ? S : Z):
                        i.Fwd = Wide(i.A, i.Op == Op.SExt ? S : Z);
                        any = true;
                        continue;
                    case >= Op.Eq and <= Op.Uge when i.A!.Ty == Ty.I32 && (_map.ContainsKey(i.A) || _map.ContainsKey(i.B!)):
                    {
                        byte k = _map.TryGetValue(i.A, out var x) ? x.As : (byte)3;
                        if (_map.TryGetValue(i.B!, out var y)) k &= y.As;
                        if (i.Op is >= Op.Slt and <= Op.Sge) k &= S;
                        if (i.Op is >= Op.Ult and <= Op.Uge) k &= Z;
                        if (k == 0 || !Steady(i.A) || !Steady(i.B!)) break;
                        k = (k & S) != 0 ? S : Z;
                        (i.A, i.B) = (Wide(i.A, k), Wide(i.B!, k));
                        any = true;
                        break;
                        // Extending the other side must not cost anything in the loop.
                        bool Steady(Inst v) => v.IsConst || _map.ContainsKey(v) || b.Loop is { } l && !l.Has(v.Block);
                    }
                }
                if (after.TryGetValue(i, out List<Inst>? twins))
                    foreach (Inst t in twins)
                        if (t.Op == Op.Phi) _out.Insert(phis++, t); else _out.Add(t);
                if (i.Op == Op.Phi) _out.Insert(phis++, i); else _out.Add(i);
            }
            b.Insts = _out;
        }
        if (_map.Count > 0)
            foreach (Block b in _f.Blocks)
            {
                // What still wants the narrow value takes the low half of the wide one.
                List<Inst> l = b.Insts;
                int phis = 0;
                while (l[phis].Op == Op.Phi) phis++;
                for (int k = 0; k < l.Count; k++)
                {
                    if (l[k].Ty != Ty.I32 || !_map.TryGetValue(l[k], out var m)) continue;
                    Inst v = l[k];
                    var t = new Inst(Op.Trunc, Ty.I32) { A = m.Wide, Block = b };
                    v.Fwd = t;
                    if (v.Op == Op.Phi) { l.RemoveAt(k--); l.Insert(--phis, t); }
                    else l[k] = t;
                }
            }
        if (any || _map.Count > 0) _f.ResolveAll();
        return any;
    }

    /// <summary>Bounds of an I32 value as a mathematical integer, for the extension asked for.</summary>
    private (long Lo, long Hi)? Range(Inst v, byte kind, int depth = 0)
    {
        if (v.IsConst) return kind == S ? (v.Imm, v.Imm) : ((uint)v.Imm, (uint)v.Imm);
        if (_map.TryGetValue(v, out var m) && m.Hi <= (kind == S ? int.MaxValue : uint.MaxValue)) return (m.Lo, m.Hi);
        uint top = Simplify.Max(v);
        if (top <= int.MaxValue || (kind == Z && top != uint.MaxValue)) return (0, top);
        if (depth > 4 || v.Op is not (Op.Add or Op.Sub or Op.Mul or Op.Shl)) return null;
        if (Range(v.A!, kind, depth + 1) is not { } a || Range(v.B!, S, depth + 1) is not { } b || (kind == Z && b.Lo < 0 && !v.B!.IsConst)) return null;
        (long, long) r;
        switch (v.Op)
        {
            case Op.Add: r = (a.Lo + b.Lo, a.Hi + b.Hi); break;
            case Op.Sub: r = (a.Lo - b.Hi, a.Hi - b.Lo); break;
            default:
                if (v.Op == Op.Shl) { if (!v.B!.IsConst || b.Lo is < 0 or > 30) return null; b = (1L << (int)b.Lo, 1L << (int)b.Lo); }
                if (a.Lo < 0 || b.Lo < 0) return null;
                r = (a.Lo * b.Lo, a.Hi * b.Hi);
                break;
        }
        return r.Item1 >= (kind == S ? int.MinValue : 0) && r.Item2 <= (kind == S ? int.MaxValue : uint.MaxValue) ? r : null;
    }

    /// <summary>Whether the extension can go to the operands.</summary>
    private bool Opens(Inst v, byte kind)
    {
        if (v.Op is not (Op.Add or Op.Sub or Op.Mul) && !(v.Op == Op.Shl && v.B!.IsConst && v.B.Imm is >= 0 and < 32)) return false;
        return (kind == S && v.Nsw) || Range(v, kind) != null;
    }

    private int Cost(Inst v, byte kind, int depth)
    {
        if (v.IsConst) return 0;
        if (_map.TryGetValue(v, out var m) && (m.As & kind) != 0) return -1;
        if (depth < 4 && Opens(v, kind))
        {
            int a = Cost(v.A!, kind, depth + 1), b = v.Op == Op.Shl ? 0 : Cost(v.B!, kind, depth + 1);
            return (a < 0 || b < 0) && a + b <= 0 ? -1 : Math.Max(a, 0) + Math.Max(b, 0);
        }
        // What does not change in the loop is extended before it.
        return _at.Loop is { } l && !l.Has(v.Block) ? 0 : 1;
    }

    private bool Worth(Inst v, byte kind)
    {
        if (_map.TryGetValue(v, out var m)) return (m.As & kind) != 0;
        if (!Opens(v, kind)) return false;
        // What stays outside the loop is not worth it, but for a constant that an address can take.
        if (_at.Loop is { } l && !l.Has(v.Block) && !(v.Op == Op.Add && v.B!.IsConst)) return false;
        return Cost(v, kind, 0) <= 1;
    }

    private Inst Wide(Inst v, byte kind)
    {
        if (_map.TryGetValue(v, out var m) && (m.As & kind) != 0) return m.Wide;
        if (v.IsConst) return Put(new Inst(Op.Const, Ty.I64) { Imm = kind == S ? v.Imm : (uint)v.Imm });
        if (Opens(v, kind))
        {
            Inst a = Wide(v.A!, kind), b = v.Op == Op.Shl ? v.B! : Wide(v.B!, S == kind || v.B!.IsConst ? S : Z);
            return Put(new Inst(v.Op, Ty.I64) { A = a, B = b, Nsw = true });
        }
        return Put(new Inst(kind == S ? Op.SExt : Op.ZExt, Ty.I64) { A = v });
    }

    private Inst Put(Inst i)
    {
        i.Block = _at;
        _out.Add(i);
        return i;
    }
}
