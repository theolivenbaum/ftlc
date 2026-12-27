namespace Ftlc.IR;

/// <summary>How often the loop runs, which memory it touches, and the tests at run time that both need.</summary>
public sealed partial class LoopVectorizer
{
    // ---- instructions in front of the loop ----

    private Block _at = null!;                      // where Emit puts instructions

    private Inst Put(Inst i) => _at.Add(i);
    private Inst K(Ty t, long v) => Put(new Inst(Op.Const, t) { Imm = t == Ty.I32 ? (int)v : v });

    /// <summary>An integer instruction, folded when it is trivial.</summary>
    private Inst Do(Op op, Ty t, Inst a, Inst? b = null)
    {
        if (b != null && a.IsConst && b.IsConst && Simplify.FoldInt(op, a.Ty, a.Imm, b.Imm) is { } v) return K(t, v);
        switch (op)
        {
            case Op.Add:
                if (b!.IsConst && b.Imm == 0) return a;
                if (a.IsConst && a.Imm == 0) return b;
                if (a.IsConst) (a, b) = (b, a);
                if (a is { Op: Op.Add, B.IsConst: true })
                    return b.IsConst ? Do(Op.Add, t, a.A!, K(t, a.B.Imm + b.Imm)) : Do(Op.Add, t, Do(Op.Add, t, a.A!, b), a.B);
                if (b is { Op: Op.Add, B.IsConst: true }) return Do(Op.Add, t, Do(Op.Add, t, a, b.A!), b.B);
                break;
            case Op.Sub:
                if (b!.IsConst) return Do(Op.Add, t, a, K(t, unchecked(-b.Imm)));
                if (Same(a, b)) return K(t, 0);
                {
                    var (x, xc) = Split(a);
                    var (y, yc) = Split(b);
                    if (xc != 0 || yc != 0) return Do(Op.Add, t, Do(Op.Sub, t, x, y), K(t, xc - yc));
                    // (p + x) - (p + y)
                    if (x is { Op: Op.Add } && y is { Op: Op.Add })
                    {
                        if (Same(x.A!, y.A!)) return Do(Op.Sub, t, x.B!, y.B!);
                        if (Same(x.B!, y.B!)) return Do(Op.Sub, t, x.A!, y.A!);
                    }
                    if (x is { Op: Op.Add } && Same(x.A!, y)) return x.B!;
                    if (y is { Op: Op.Add } && Same(y.A!, x)) return Do(Op.Sub, t, K(t, 0), y.B!);
                }
                break;
            case Op.Mul:
                if (a.IsConst) (a, b) = (b!, a);
                if (b!.IsConst && b.Imm == 1) return a;
                if (b.IsConst && b.Imm == 0) return b;
                break;
            case Op.And:
                if (a.IsConst) (a, b) = (b!, a);
                if (b!.IsConst && b.Imm == 0) return b;
                if (b.IsConst && (b.Imm == -1 || b.Imm == 1 && a.IsCmp)) return a;
                break;
            case Op.Or:
                if (a.IsConst) (a, b) = (b!, a);
                if (b!.IsConst && b.Imm == 0) return a;
                if (b.IsConst && b.Imm == 1 && a.IsCmp) return b;
                break;
            case Op.SExt: if (a.IsConst) return K(t, a.Imm); break;
            case Op.ZExt: if (a.IsConst) return K(t, (uint)a.Imm); break;
            case Op.Trunc: if (a.IsConst) return K(t, (int)a.Imm); break;
            case Op.Neg: if (a.IsConst) return K(t, unchecked(-a.Imm)); break;
            case Op.Not: if (a.IsConst) return K(t, ~a.Imm); break;
        }
        return Put(new Inst(op, t) { A = a, B = b });
    }

    private static bool Same(Inst a, Inst b) =>
        a == b || a.Op == b.Op && (a.Op == Op.GlobalAddr && a.Sym == b.Sym && a.Imm == b.Imm || a.IsConst && a.Imm == b.Imm && a.Ty == b.Ty);

    /// <summary>x as base plus constant.</summary>
    private (Inst Base, long Off) Split(Inst x)
    {
        if (x is { Op: Op.Add, B.IsConst: true }) return (x.A!, x.B.Imm);
        if (x.Op == Op.GlobalAddr && x.Imm != 0) return (Put(new Inst(Op.GlobalAddr, Ty.I64) { Sym = x.Sym }), x.Imm);
        return (x, 0);
    }

    private Inst DoSelect(Inst c, Inst a, Inst b)
    {
        if (c.IsConst) return c.Imm != 0 ? a : b;
        return Put(new Inst(Op.Select, a.Ty) { A = c, B = a, C = b });
    }

    private readonly Dictionary<Inst, Inst> _starts = [];

    /// <summary>The value of the first iteration, computed in front of the loop: for values with a constant step.</summary>
    private Inst Start(Inst v)
    {
        if (!Inside(v)) return v;
        if (_starts.TryGetValue(v, out Inst? s)) return s;
        if (v.Op == Op.Phi)
        {
            if (v.Block == _l.Head) s = Start(First(v));
            else
            {
                Inst? e = null;
                for (int k = 0; k < v.Args!.Length && e == null; k++) if (v.Block.Preds[k].Order < v.Block.Order) e = v.Args[k];
                s = Start(e!);
            }
        }
        else if (v.IsConst) s = K(v.Ty, v.Imm);
        else if (v.A == null || v.C != null || v.Op == Op.Load || v.Imm != 0 || v.Ty is Ty.F32 or Ty.F64) { Inst c = v.Clone(); c.A = v.A == null ? null : Start(v.A); c.B = v.B == null ? null : Start(v.B); c.C = v.C == null ? null : Start(v.C); s = Put(c); }
        else if (v.Op == Op.Sub && v.B!.IsConst) s = Do(Op.Add, v.Ty, Start(v.A), K(v.Ty, unchecked(-v.B.Imm)));
        else s = Do(v.Op, v.Ty, Start(v.A), v.B == null ? null : Start(v.B));
        return _starts[v] = s;
    }

    /// <summary>Whether Start can be used: nothing that reads memory in the loop.</summary>
    private bool CanStart(Inst v, int depth = 0)
    {
        if (!Inside(v)) return true;
        if (depth > 30 || v.Op == Op.Load && Lin(v) != 0) return false;
        if (v.Op == Op.Phi)
        {
            if (v.Block == _l.Head) return CanStart(First(v), depth + 1);
            if (!_outer) return CanStart(v.Args![0], depth + 1);
            for (int k = 0; k < v.Args!.Length; k++) if (v.Block.Preds[k].Order < v.Block.Order) return CanStart(v.Args[k], depth + 1);
            return false;
        }
        return (v.IsPure || v.Op == Op.Load) && (v.A == null || CanStart(v.A, depth + 1)) && (v.B == null || CanStart(v.B, depth + 1)) && (v.C == null || CanStart(v.C, depth + 1));
    }

    // ---- the number of iterations ----

    private Block _count = null!, _checks = null!;  // the count; the other tests. In front of the loop
    private Inst _trips = null!;                    // how many iterations take the back edge, as an I64 (negative or 0: none)
    private Inst? _ok;                              // what else must hold, tested in _checks
    private Inst _tested = null!;
    private bool _testedSigned, _testedBound;

    private void Require(Inst c)
    {
        if (c is { IsConst: true, Imm: not 0 }) return;
        _ok = _ok == null ? c : Do(Op.And, Ty.I32, _ok, c);
    }

    private bool Hopeless => _ok is { IsConst: true, Imm: 0 };

    private Block Fresh() => new() { Id = -1 };

    /// <summary>Counts how often the condition of the exit keeps the loop going.</summary>
    private bool CountIterations()
    {
        (_count, _checks) = (Fresh(), Fresh());
        _at = _count;
        Inst t = _l.Exit.Term;
        if (t.Op != Op.CondBr || t.Targets![0] == t.Targets[1]) return false;
        bool stay = _l.In.Contains(t.Targets[0]);
        Inst c = t.A!;
        Inst x, y;
        Op op;
        if (c.IsCmp) (op, x, y) = (c.Op, c.A!, c.B!);
        else if (c.Ty == Ty.I32 && !c.IsFCmp && c.Op is not (Op.And or Op.Or)) (op, x, y) = (Op.Ne, c, K(Ty.I32, 0));
        else return false;
        if (!stay) op = Simplify.Invert(op);
        if (Lin(x) is not { } sx || Lin(y) is not { } sy) return false;
        if (sx == 0) { (x, y, sx, sy) = (y, x, sy, sx); op = op switch { Op.Slt => Op.Sgt, Op.Sle => Op.Sge, Op.Sgt => Op.Slt, Op.Sge => Op.Sle, Op.Ult => Op.Ugt, Op.Ule => Op.Uge, Op.Ugt => Op.Ult, Op.Uge => Op.Ule, var o => o }; }
        if (sx == 0 || sy != 0 || !CanStart(x) || !CanStart(y)) return false;
        if (x.Ty == Ty.I32) sx = (int)sx;
        // Step of the 64-bit form of a counter of 32 bits: extensions inside would need checks that need the count.
        if (HasExtension(x)) return false;
        Inst x0 = Start(x), b = Start(y);
        bool w = x.Ty == Ty.I64;
        ulong s = (ulong)Math.Abs(sx);
        if (sx == long.MinValue || s > int.MaxValue) return false;
        if (op == Op.Ne)
        {
            Inst d = sx > 0 ? Do(Op.Sub, x.Ty, b, x0) : Do(Op.Sub, x.Ty, x0, b);
            if (!w) d = Do(Op.ZExt, Ty.I64, d);
            if (s > 1)
            {
                // Otherwise the counter goes past the end, and around.
                Require0(Do(Op.Eq, Ty.I32, BitOperations(s) ? Do(Op.And, Ty.I64, d, K(Ty.I64, (long)s - 1)) : Do(Op.URem, Ty.I64, d, K(Ty.I64, (long)s)), K(Ty.I64, 0)));
                d = BitOperations(s) ? Do(Op.Shr, Ty.I64, d, K(Ty.I32, System.Numerics.BitOperations.Log2(s))) : Do(Op.UDiv, Ty.I64, d, K(Ty.I64, (long)s));
            }
            _trips = d;
            return true;
        }
        if (op == Op.Eq || op is Op.Slt or Op.Sle or Op.Ult or Op.Ule != sx > 0) return false;
        bool sg = op is >= Op.Slt and <= Op.Sge, inclusive = op is Op.Sle or Op.Sge or Op.Ule or Op.Uge;
        (_tested, _testedSigned, _testedBound) = (x, sg, true);
        // One past the last value that passes, and the step after it, must not wrap around.
        long max = w ? sg ? long.MaxValue : -1 : sg ? int.MaxValue : -1, min = sg ? w ? long.MinValue : int.MinValue : 0;
        long slack = (long)s - (inclusive ? 0 : 1);
        if (slack > 0)
            Require0(sx > 0 ? Do(sg ? Op.Sle : Op.Ule, Ty.I32, b, K(x.Ty, max - slack)) : Do(sg ? Op.Sge : Op.Uge, Ty.I32, b, K(x.Ty, min + slack)));
        Inst Wide(Inst v) => w ? v : Do(sg ? Op.SExt : Op.ZExt, Ty.I64, v);
        Inst dist = sx > 0 ? Do(Op.Sub, Ty.I64, Wide(b), Wide(x0)) : Do(Op.Sub, Ty.I64, Wide(x0), Wide(b));
        if (inclusive) dist = Do(Op.Add, Ty.I64, dist, K(Ty.I64, 1));
        if (w || s != 1)
        {
            if (s != 1)
            {
                dist = Do(Op.Add, Ty.I64, dist, K(Ty.I64, (long)s - 1));
                // The sum fits when b is as far from the end of the type as was required.
                dist = BitOperations(s) ? Do(Op.Shr, Ty.I64, dist, K(Ty.I32, System.Numerics.BitOperations.Log2(s))) : Do(Op.UDiv, Ty.I64, dist, K(Ty.I64, (long)s));
            }
            dist = DoSelect(Do(op, Ty.I32, x0, b), dist, K(Ty.I64, 0));
        }
        _trips = dist;
        return true;

        static bool BitOperations(ulong v) => (v & v - 1) == 0;
        void Require0(Inst c) { _early = _early == null ? c : Do(Op.And, Ty.I32, _early, c); }
    }

    private Inst? _early;       // tested together with the count

    private bool HasExtension(Inst v) => Inside(v) && v.Op != Op.Phi && (v.Op is Op.SExt or Op.ZExt && Lin(v) != 0 || v.A != null && HasExtension(v.A) || v.B != null && HasExtension(v.B));

    // ---- extensions of counters ----

    private readonly HashSet<Inst> _noWrap = [];
    private readonly List<(Inst Base, long Low, long High, long Step, bool Signed)> _wrapTests = [];

    /// <summary>Asks for a test that the counters extended in an address do not wrap around in the loop.</summary>
    private bool NoWrap(Inst v)
    {
        if (!Inside(v) || Lin(v) is not (not null and not 0) || !_noWrap.Add(v)) return true;
        if (v.Op == Op.Phi)
        {
            if (v.Block == _l.Head) return true;
            foreach (Inst a in v.Args!) if (!NoWrap(a)) return false;
            return true;
        }
        if (v.Op is Op.SExt or Op.ZExt)
        {
            bool sg = v.Op == Op.SExt;
            Range r = RangeOf(v.A!);
            // What stays far from the ends does not wrap: the phi's range holds for every value it takes.
            if (!(r != Range.Full(Ty.I32) && (sg || r.Lo >= 0)) && !IsTested(v.A!, sg))
            {
                if (_outer && !InnerFree(v.A!) || !CanStart(v.A!)) return false;
                var (b, c) = Split(Start(v.A!));
                long s = (int)Lin(v)!.Value;
                int k = _wrapTests.FindIndex(t => Same(t.Base, b) && t.Step == s && t.Signed == sg);
                if (k < 0) _wrapTests.Add((b, c, c, s, sg));
                else _wrapTests[k] = _wrapTests[k] with { Low = Math.Min(_wrapTests[k].Low, c), High = Math.Max(_wrapTests[k].High, c) };
            }
        }
        return (v.A == null || NoWrap(v.A)) && (v.B == null || NoWrap(v.B));
    }

    /// <summary>The counter that the exit compares, or the phi it comes from: these never get past the bound.</summary>
    private bool IsTested(Inst v, bool signed)
    {
        if (!_testedBound || _testedSigned != signed || _tested.Ty != Ty.I32) return false;
        if (v == _tested) return true;
        return v.Op == Op.Phi && v.Block == _l.Head && _tested is { Op: Op.Add, B.IsConst: true } && _tested.A == v && _tested == Next(v);
    }

    /// <summary>The same in every iteration of the inner loops.</summary>
    private bool InnerFree(Inst v) =>
        !Inside(v) || v.Block.LoopHead == _l.Head && v.Op != Op.Load && (v.Op == Op.Phi ? v.Block == _l.Head : (v.A == null || InnerFree(v.A)) && (v.B == null || InnerFree(v.B)));

    /// <summary>How many iterations count for the checks: all that the vector loop could do.</summary>
    private Inst Iterations() => Do(Op.Add, Ty.I64, _trips, K(Ty.I64, _direct ? 1 : 0));

    private void EmitWrapTests()
    {
        foreach (var (b, low, high, step, sg) in _wrapTests)
        {
            // Both ends of the way, in 64 bits. A count that is out of hand fails first.
            Inst last = Do(Op.Mul, Ty.I64, Do(Op.Add, Ty.I64, Iterations(), K(Ty.I64, -1)), K(Ty.I64, step));
            if (!last.IsConst) Require(Do(Op.Ule, Ty.I32, Iterations(), K(Ty.I64, uint.MaxValue)));
            foreach (long c in low == high ? (ReadOnlySpan<long>)[low] : [low, high])
            {
                Inst first = Do(sg ? Op.SExt : Op.ZExt, Ty.I64, Do(Op.Add, Ty.I32, b, K(Ty.I32, c)));
                Inst end = Do(Op.Add, Ty.I64, first, last);
                Require(step > 0 ? Do(Op.Sle, Ty.I32, end, K(Ty.I64, sg ? int.MaxValue : uint.MaxValue)) : Do(Op.Sge, Ty.I32, end, K(Ty.I64, sg ? int.MinValue : 0)));
            }
        }
    }

    // ---- memory ----

    private sealed class Access
    {
        public required Inst I;
        public required int Order;
        public bool Write;
        public int Size;
        public long? Step;                  // of the address; null: anywhere
        public bool Masked;                 // not in every iteration
        public Inst Addr => I.A!;
    }

    private readonly List<Access> _accesses = [];
    private readonly Dictionary<Inst, Access> _accessOf = [];
    private readonly List<(Access A, Access B)> _conflicts = [];

    private bool Memory()
    {
        int n = 0;
        bool writes = false;
        foreach (Block b in _l.Body)
            foreach (Inst i in b.Insts)
            {
                if (i.Op is not (Op.Load or Op.Store)) continue;
                var a = new Access { I = i, Order = n++, Write = i.Op == Op.Store, Size = Passes.SizeOf(i.Mem), Step = Lin(i.A!), Masked = !Always(b) };
                if (a.Step is { } s && s != 0 && !NoWrap(i.A!)) a.Step = null;
                // A location written again and again, or overlapping with itself.
                if (a.Write && (a.Step is not { } t || Math.Abs(t) < a.Size)) return false;
                writes |= a.Write;
                _accesses.Add(a);
                _accessOf[i] = a;
            }
        if (!writes) return true;
        var alias = new Alias(_f);
        foreach (Access a in _accesses)
            foreach (Access b in _accesses)
            {
                if (a.Order >= b.Order || !a.Write && !b.Write) continue;
                if (Apart(a, b, alias)) continue;
                if (a.Step == null || b.Step == null) return false;
                if (_outer && (!InnerFree(a.Addr) || !InnerFree(b.Addr))) return false;
                if (!CanStart(a.Addr) || !CanStart(b.Addr)) return false;
                _conflicts.Add((a, b));
            }
        return _conflicts.Count <= 400;
    }

    /// <summary>Addresses in different variables, or of types that never overlap. <paramref name="a"/> comes first.</summary>
    private static bool Apart(Access a, Access b, Alias alias)
    {
        Inst x = Object(a.Addr), y = Object(b.Addr);
        bool xo = x.Op is Op.GlobalAddr or Op.Alloca, yo = y.Op is Op.GlobalAddr or Op.Alloca;
        if (xo && yo) return x.Op != y.Op || (x.Op == Op.Alloca ? x != y : x.Sym != y.Sym);
        // Anywhere on their ways.
        const long far = 1L << 40;
        // (Types: only for loads that are done before stores which were in front of them.)
        return !alias.MayOverlap(new(a.Addr, -far, 2 * far, a.I.Tag), new(b.Addr, -far, 2 * far, b.I.Tag), types: !a.Write);
    }

    /// <summary>The pointer that an address starts from: through additions and the phis of loops.</summary>
    private static Inst Object(Inst p)
    {
        for (int n = 0; n < 32; n++)
        {
            if (p.Op == Op.Add) { p = p.B!.Op is Op.GlobalAddr or Op.Alloca ? p.B : p.A!; continue; }
            if (p.Op == Op.Sub) { p = p.A!; continue; }
            if (p.Op == Op.Phi && p.Args!.Length == 2)
            {
                // One way in, and the other adds to it.
                Inst x = p.Args[0], y = p.Args[1];
                if (Steps(y, p)) { p = x; continue; }
                if (Steps(x, p)) { p = y; continue; }
            }
            break;
        }
        return p;

        static bool Steps(Inst v, Inst phi)
        {
            for (int n = 0; n < 8 && v.Op is Op.Add or Op.Sub; n++) { v = v.A!; if (v == phi) return true; }
            return false;
        }
    }

    /// <summary>Tests at run time that no two accesses that the vector loop reorders touch the same bytes. False: they do.</summary>
    private bool EmitAliasTests(int vf)
    {
        // The distance between two addresses at the start; most pairs share it but for a constant.
        var windows = new List<(Inst Base, long Low, long High, bool ZeroOk)>();
        var ranges = new List<(Inst Base, long StepA, long StepB, long ALow, long AHigh, long BLow, long BHigh, Inst A, Inst B)>();
        foreach (var (a, b) in _conflicts)
        {
            Inst pa = Start(a.Addr), pb = Start(b.Addr);
            var (d, c) = Split(Do(Op.Sub, Ty.I64, pb, pa));
            c += b.I.Imm - a.I.Imm;
            if (a.Step == b.Step && a.Step != 0)
            {
                long s = a.Step!.Value;
                // a in iteration i overlaps b in iteration j < i of the same round: then the order would change.
                if (d.IsConst)
                {
                    long dist = d.Imm + c;
                    for (int t = 1; t < vf; t++) if (t * s - b.Size < dist && dist < t * s + a.Size) return false;
                    continue;
                }
                long low = Math.Min(s, (vf - 1) * s) - b.Size - c, high = Math.Max(s, (vf - 1) * s) + a.Size - c;
                bool zero = true;
                for (int t = 1; t < vf; t++) if (t * s - b.Size < c && c < t * s + a.Size) zero = false;
                int k = windows.FindIndex(w => Same(w.Base, d) || Opposite(w.Base, d));
                if (k < 0) { windows.Add((d, low, high, zero)); continue; }
                if (!Same(windows[k].Base, d)) (low, high) = (-high, -low);
                windows[k] = (windows[k].Base, Math.Min(windows[k].Low, low), Math.Max(windows[k].High, high), windows[k].ZeroOk && zero);
                continue;
            }
            // The whole ways of both.
            var (ba, ca) = Split(pa);
            var (bb, cb) = Split(pb);
            (ca, cb) = (ca + a.I.Imm, cb + b.I.Imm);
            int r = ranges.FindIndex(x => Same(x.A, ba) && Same(x.B, bb) && x.StepA == a.Step && x.StepB == b.Step);
            if (r < 0) ranges.Add((ba, a.Step!.Value, b.Step!.Value, ca, ca + a.Size, cb, cb + b.Size, ba, bb));
            else ranges[r] = ranges[r] with { ALow = Math.Min(ranges[r].ALow, ca), AHigh = Math.Max(ranges[r].AHigh, ca + a.Size), BLow = Math.Min(ranges[r].BLow, cb), BHigh = Math.Max(ranges[r].BHigh, cb + b.Size) };
        }
        if (windows.Count + ranges.Count > 10) return false;
        foreach (var (d, low, high, zero) in windows)
        {
            // Bad are the distances strictly between low and high.
            Inst far = Do(Op.Uge, Ty.I32, Do(Op.Add, Ty.I64, d, K(Ty.I64, -(low + 1))), K(Ty.I64, high - low - 1));
            Require(zero && low < 0 && high > 0 ? Do(Op.Or, Ty.I32, far, Do(Op.Eq, Ty.I32, d, K(Ty.I64, 0))) : far);
        }
        foreach (var x in ranges)
        {
            Inst n = Do(Op.Add, Ty.I64, Iterations(), K(Ty.I64, -1));
            (Inst Low, Inst High) Way(Inst p, long step, long lo, long hi)
            {
                Inst way = Do(Op.Mul, Ty.I64, n, K(Ty.I64, step)), first = Do(Op.Add, Ty.I64, p, K(Ty.I64, lo)), end = Do(Op.Add, Ty.I64, p, K(Ty.I64, hi));
                return step >= 0 ? (first, Do(Op.Add, Ty.I64, end, way)) : (Do(Op.Add, Ty.I64, first, way), end);
            }
            var (al, ah) = Way(x.A, x.StepA, x.ALow, x.AHigh);
            var (bl, bh) = Way(x.B, x.StepB, x.BLow, x.BHigh);
            Require(Do(Op.Or, Ty.I32, Do(Op.Ule, Ty.I32, ah, bl), Do(Op.Ule, Ty.I32, bh, al)));
        }
        return !Hopeless;
    }

    private static bool Opposite(Inst x, Inst y) => x.Op == Op.Sub && y.Op == Op.Sub && Same(x.A!, y.B!) && Same(x.B!, y.A!);
}
