namespace Ftlc.IR;

/// <summary>Loops that look for something: they only read memory, and what they read decides when they end. Such a loop goes on
/// as it is until its address is a multiple of the size of a register. From there whole registers are looked at, which cannot
/// cross into a page that the loop would not have touched, until one has an element that ends the loop or a counter comes near
/// its end; the loop itself then goes on at that element, and finds out why it stops.</summary>
public sealed class VectorSearch
{
    private readonly Function _f;
    private readonly Block _h;
    private Block _latch = null!;
    private readonly List<Block> _body = [];
    private readonly Dictionary<Inst, (Inst Next, long Step)> _phis = [];
    private readonly List<(Inst Addr, long Imm, Mem Mem)> _streams = [];
    private readonly List<(Inst Cond, bool Leaves)> _exits = [];
    private readonly Block _test = New(), _enter = New(), _vec = New(), _more = New(), _back = New();
    private Block _at;
    private int _size;
    private Ty _t;

    private VectorSearch(Function f, Block h) => (_f, _h, _at) = (f, h, _test);

    private static Block New() => new() { Id = -1 };

    public static bool Run(Function f)
    {
        if (f.NoPromote || f.HasLabels || Target.Current.VectorBytes == 0) return false;
        LoopPasses.Preheaders(f);
        f.Dominators();
        bool any = false;
        foreach (Block h in f.Blocks.Where(b => b.LoopHead == b && !b.Vector).ToList())
            if (new VectorSearch(f, h) is var s && s.Match() && s.Build()) any = true;
        if (any) f.Rebuild();
        return any;
    }

    private bool Inside(Inst v) => _body.Contains(v.Block);

    // ---- the loop ----

    private bool Match()
    {
        Block? latch = null;
        foreach (Block p in _h.Preds) if (_h.Dominates(p)) { if (latch != null) return false; latch = p; }
        if (latch == null || _h.Preds.Count != 2) return false;
        _latch = latch;
        // One block after the other; every other way leads out.
        for (Block b = _h; ;)
        {
            if (_body.Count == 8 || b.LoopHead != _h || b.Insts.Count > 40) return false;
            _body.Add(b);
            Inst t = b.Term;
            if (t.Op is not (Op.Br or Op.CondBr)) return false;
            Block? next = null;
            foreach (Block s in t.Targets!) if (s.LoopHead == _h || s == _h) { if (next != null) return false; next = s; }
            if (next == null) return false;
            if (t.Op == Op.CondBr) _exits.Add((t.A!, t.Targets[1] == next));
            if (b == latch) { if (next != _h) return false; break; }
            if (next == _h || next.Preds.Count != 1) return false;
            b = next;
        }
        foreach (Block b in _body)
            foreach (Inst i in b.Insts)
            {
                if (i.IsTerm) continue;
                if (i.Op == Op.Phi)
                {
                    if (b != _h || i.Ty is not (Ty.I32 or Ty.I64)) return false;
                    Inst next = i.Args![_h.Preds.IndexOf(latch)], v = next;
                    long step = 0;
                    for (int n = 0; v != i; n++) { if (n > 8 || v is not { Op: Op.Add, B.IsConst: true }) return false; step += v.B.Imm; v = v.A!; }
                    _phis[i] = (next, i.Ty == Ty.I32 ? (int)step : step);
                }
                else if (i.Op == Op.Load)
                {
                    if (i.Volatile || i.IsVec || _size != 0 && Passes.SizeOf(i.Mem) != _size) return false;
                    _size = Passes.SizeOf(i.Mem);
                    if (!_streams.Contains((i.A!, i.Imm, i.Mem))) _streams.Add((i.A!, i.Imm, i.Mem));
                }
                else if (!i.IsPure || i.IsVec || i.IsVecOp || i.Op is Op.SDiv or Op.UDiv or Op.SRem or Op.URem) return false;
            }
        return _size != 0 && _streams.Count <= 4 && _exits.Count > 0 && _streams.TrueForAll(s => Lin(s.Addr) == _size);
    }

    /// <summary>How much the value grows from one iteration to the next; null: not steadily. Counters under an extension are
    /// noted: they must not wrap around.</summary>
    private long? Lin(Inst v, int depth = 0)
    {
        if (!Inside(v)) return 0;
        if (depth > 12) return null;
        long? A() => Lin(v.A!, depth + 1);
        long? r = v.Op switch
        {
            Op.Phi => _phis[v].Step,
            Op.Const => 0,
            Op.Add => A() + Lin(v.B!, depth + 1),
            Op.Sub => A() - Lin(v.B!, depth + 1),
            Op.Mul when v.B!.IsConst => A() * v.B.Imm,
            Op.Shl when v.B!.IsConst && v.B.Imm is >= 0 and < 8 => A() << (int)v.B.Imm,
            Op.SExt or Op.ZExt when A() is > 0 and var s && s <= 64 && Note(v) => s,
            _ => null,
        };
        return r is > int.MaxValue or < int.MinValue ? null : r;
    }

    private readonly List<Inst> _extended = [];
    private bool Note(Inst v) { if (!_extended.Contains(v)) _extended.Add(v); return true; }

    // ---- the code ----

    private Inst Put(Inst i) => _at.Add(i);
    private Inst K(Ty t, long v) => Put(new Inst(Op.Const, t) { Imm = t == Ty.I32 ? (int)v : v });
    private Inst E(Op op, Ty t, Inst? a = null, Inst? b = null, Inst? c = null) => Put(new Inst(op, t) { A = a, B = b, C = c });
    private Inst V(Op op, Mem m, Inst a, Inst? b = null, bool signed = false) => Put(new Inst(op, _t) { Mem = m, A = a, B = b, Signed = signed });

    private readonly Dictionary<Inst, Inst> _nexts = [];

    /// <summary>The value of a steady expression at the start of the next iteration.</summary>
    private Inst Next(Inst v)
    {
        if (!Inside(v)) return v;
        if (_phis.TryGetValue(v, out var p)) return p.Next;
        if (_nexts.TryGetValue(v, out Inst? n) && (n.Block == _at || n.Block == _test)) return n;
        Inst c = v.Clone();
        c.A = v.A == null ? null : Next(v.A);
        c.B = v.B == null ? null : Next(v.B);
        return _nexts[v] = Put(c);
    }

    private bool Build()
    {
        int bytes = Target.Current.VectorBytes, lanes = bytes / _size;
        _t = bytes == 32 ? Ty.V256 : Ty.V128;

        _at = _test;
        Inst Address(int k) => _streams[k].Imm == 0 ? Next(_streams[k].Addr) : E(Op.Add, Ty.I64, Next(_streams[k].Addr), K(Ty.I64, _streams[k].Imm));
        Inst first = Address(0);
        E(Op.CondBr, Ty.None, E(Op.Eq, Ty.I32, E(Op.And, Ty.I64, first, K(Ty.I64, bytes - 1)), K(Ty.I64, 0))).Targets = [_enter, _h];

        // How many iterations are certain not to end by a counter: too few does no harm.
        _at = _enter;
        Inst? count = null;
        var data = new List<(Inst, bool)>();
        foreach (var (c, leaves) in _exits)
        {
            if (Reads(c)) { data.Add((c, leaves)); continue; }
            if (Count(c, leaves) is not { } n) return false;
            if (n is { IsConst: true } && n.Imm < 4 * lanes) return false;
            Least(n);
        }
        if (data.Count == 0) return false;
        foreach (Inst x in _extended)
        {
            // Up to the largest value of the counter's type; steps count as more than they are.
            Inst from = E(x.Op, Ty.I64, Next(x.A!)), room = E(Op.Sub, Ty.I64, K(Ty.I64, x.Op == Op.SExt ? int.MaxValue : uint.MaxValue), from);
            long step = Lin(x.A!)!.Value;
            Least(step == 1 ? room : E(Op.Shr, Ty.I64, room, K(Ty.I32, 64 - System.Numerics.BitOperations.LeadingZeroCount((ulong)step))));
        }
        var streams = new List<Inst> { first };
        for (int k = 1; k < _streams.Count; k++) streams.Add(Address(k));
        Inst? go = count == null ? null : E(Op.Sge, Ty.I32, count, K(Ty.I64, lanes));
        for (int k = 1; k < streams.Count; k++) go = Both(go, InPage(streams[k], bytes));
        Inst zero = K(Ty.I64, 0);

        _at = _vec;
        Inst done = Put(new Inst(Op.Phi, Ty.I64));      // elements
        Inst off = _size == 1 ? done : E(Op.Shl, Ty.I64, done, K(Ty.I32, System.Numerics.BitOperations.Log2((uint)_size)));
        for (int k = 0; k < _streams.Count; k++)
            _loads.Add((_streams[k], Put(new Inst(Op.Load, _t) { Mem = Vec.MemOf(_t), A = E(Op.Add, Ty.I64, streams[k], off) })));
        Inst? stop = null;
        foreach (var (c, leaves) in data)
        {
            if (Mask(c, leaves) is not { } m) return false;
            stop = stop == null ? m : V(Op.VOr, m.Mem, stop, m);
        }
        Mem lane = _size switch { 1 => Mem.I8, 2 => Mem.I16, 4 => Mem.I32, _ => Mem.I64 };
        Inst bits = Put(new Inst(Op.VMask, Ty.I32) { Mem = lane, A = stop });
        E(Op.CondBr, Ty.None, E(Op.Ne, Ty.I32, bits, K(Ty.I32, 0))).Targets = [_back, _more];

        _at = _more;
        Inst then = E(Op.Add, Ty.I64, done, K(Ty.I64, lanes));
        Inst? on = count == null ? null : E(Op.Sge, Ty.I32, E(Op.Sub, Ty.I64, count, then), K(Ty.I64, lanes));
        for (int k = 1; k < streams.Count; k++) on = Both(on, InPage(E(Op.Add, Ty.I64, streams[k], _size == 1 ? then : E(Op.Shl, Ty.I64, then, K(Ty.I32, System.Numerics.BitOperations.Log2((uint)_size)))), bytes));
        Block hit = New(), rest = New();
        _vec.Term.Targets![0] = hit;
        if (on == null) E(Op.Br, Ty.None).Targets = [_vec]; else E(Op.CondBr, Ty.None, on).Targets = [_vec, rest];

        _at = hit;
        Inst at = E(Op.Ctz, Ty.I32, bits);
        if (_size == 2) at = E(Op.Shr, Ty.I32, at, K(Ty.I32, 1));
        Inst found = E(Op.Add, Ty.I64, done, E(Op.ZExt, Ty.I64, at));
        E(Op.Br, Ty.None).Targets = [_back];
        rest.Add(new Inst(Op.Br, Ty.None) { Targets = [_back] });

        _at = _back;
        Inst index = Put(new Inst(Op.Phi, Ty.I64) { Args = on == null ? [found] : [found, then] });
        _back.Preds = on == null ? [hit] : [hit, rest];
        var resumed = new Dictionary<Inst, Inst>();
        foreach (Inst p in _h.Insts)
        {
            if (p.Op != Op.Phi) break;
            var (next, step) = _phis[p];
            Inst n = p.Ty == Ty.I32 ? E(Op.Trunc, Ty.I32, index) : index;
            resumed[p] = step == 0 ? next : E(Op.Add, p.Ty, next, step == 1 ? n : E(Op.Mul, p.Ty, n, K(p.Ty, step)));
        }
        E(Op.Br, Ty.None).Targets = [_h];

        // Now it is certain.
        _at = _enter;
        if (go == null) E(Op.Br, Ty.None).Targets = [_vec]; else E(Op.CondBr, Ty.None, go).Targets = [_vec, _h];
        done.Args = [zero, then];
        _vec.Preds = [_enter, _more];
        _test.Preds = [_latch];
        _enter.Preds = [_test];
        _more.Preds = hit.Preds = [_vec];
        rest.Preds = [_more];
        Block[] out_ = _latch.Term.Targets!;
        for (int k = 0; k < out_.Length; k++) if (out_[k] == _h) out_[k] = _test;
        int back = _h.Preds.IndexOf(_latch);
        _h.Preds[back] = _test;
        _h.Preds = [.. _h.Preds, .. go == null ? (Block[])[] : [_enter], _back];
        foreach (Inst p in _h.Insts)
        {
            if (p.Op != Op.Phi) break;
            Inst n = p.Args![back];
            p.Args = [.. p.Args, .. go == null ? (Inst[])[] : [n], resumed[p]];
        }
        foreach (Block b in (Block[])[_test, _enter, _vec, _more, hit, .. on == null ? (Block[])[] : [rest], _back]) { b.Vector = true; b.Id = _f.NewBlock().Id; _f.Blocks[^1] = b; }
        return true;

        void Least(Inst n) => count = count == null ? n : Put(new Inst(Op.Select, Ty.I64) { A = E(Op.Slt, Ty.I32, n, count), B = n, C = count });
        Inst Both(Inst? a, Inst b) => a == null ? b : E(Op.And, Ty.I32, a, b);
        Inst InPage(Inst p, int bytes) => E(Op.Ule, Ty.I32, E(Op.And, Ty.I64, p, K(Ty.I64, 4095)), K(Ty.I64, 4096 - bytes));
    }

    private bool Reads(Inst v) => Inside(v) && v.Op != Op.Phi && (v.Op == Op.Load || v.A != null && Reads(v.A) || v.B != null && Reads(v.B) || v.C != null && Reads(v.C));

    /// <summary>The iterations, from the next one on, in which this condition does not leave the loop, or fewer.</summary>
    private Inst? Count(Inst c, bool leaves)
    {
        if (!c.IsCmp || !Inside(c)) return null;
        var (op, x, y) = (leaves ? Simplify.Invert(c.Op) : c.Op, c.A!, c.B!);
        if (Lin(x) is not { } sx || Lin(y) is not { } sy) return null;
        if (sx == 0)
        {
            (x, y, sx, sy) = (y, x, sy, sx);
            op = op switch { Op.Slt => Op.Sgt, Op.Sle => Op.Sge, Op.Sgt => Op.Slt, Op.Sge => Op.Sle, Op.Ult => Op.Ugt, Op.Ule => Op.Uge, Op.Ugt => Op.Ult, Op.Uge => Op.Ule, var o => o };
        }
        // Down to an end is the same way up, seen from there.
        bool down = sx < 0;
        if (sy != 0 || sx == 0 || !System.Numerics.BitOperations.IsPow2(Math.Abs(sx)) || op is not (Op.Ne or Op.Slt or Op.Sle or Op.Ult or Op.Ule or Op.Sgt or Op.Sge or Op.Ugt or Op.Uge)) return null;
        if (op != Op.Ne && op is Op.Sgt or Op.Sge or Op.Ugt or Op.Uge != down) return null;
        bool sg = op is >= Op.Slt and <= Op.Sge;
        Inst a = Next(x), b = Next(y);
        if (x.Ty == Ty.I32 && op != Op.Ne) (a, b) = (E(sg ? Op.SExt : Op.ZExt, Ty.I64, a), E(sg ? Op.SExt : Op.ZExt, Ty.I64, b));
        Inst d = down ? E(Op.Sub, a.Ty, a, b) : E(Op.Sub, a.Ty, b, a);
        if (d.Ty == Ty.I32) d = E(Op.ZExt, Ty.I64, d);
        // Past the end already, or further than fits: none.
        if (op != Op.Ne && x.Ty == Ty.I64) d = Put(new Inst(Op.Select, Ty.I64) { A = E(op, Ty.I32, a, b), B = d, C = K(Ty.I64, 0) });
        int shift = System.Numerics.BitOperations.Log2((ulong)Math.Abs(sx));
        return shift == 0 ? d : E(Op.Sar, Ty.I64, d, K(Ty.I32, shift));
    }

    // ---- conditions ----

    private readonly List<((Inst Addr, long Imm, Mem Mem) From, Inst Vec)> _loads = [];

    /// <summary>The lanes where the condition is <paramref name="want"/>, as a mask; null when that cannot be said in lanes of
    /// the size of the elements.</summary>
    private Inst? Mask(Inst c, bool want)
    {
        if (!Inside(c)) return null;
        if (c.Op is Op.And or Op.Or && Truth(c.A!) && Truth(c.B!))
        {
            if (Mask(c.A!, want) is not { } p || Mask(c.B!, want) is not { } q) return null;
            return V(c.Op == Op.And == want ? Op.VAnd : Op.VOr, p.Mem, p, q);
        }
        Inst x, y;
        Op op = c.Op;
        if (c.IsCmp || c.IsFCmp) (x, y) = (c.A!, c.B!);
        else (op, x, y) = (Op.Ne, c, new Inst(Op.Const, c.Ty) { Block = _enter });
        if (Lanes(x) is not var (a, ra) || Lanes(y) is not var (b, rb)) return null;
        int w = 8 * _size;
        if (c.IsFCmp)
        {
            Mem m = Vec.MemOf(x.Ty);
            Inst f = V(op switch { Op.FEq => Op.VEq, Op.FNe => Op.VNe, Op.FLt => Op.VLt, _ => Op.VLe }, m, a, b);
            return want ? f : Not(f);
        }
        Mem lane = _size switch { 1 => Mem.I8, 2 => Mem.I16, 4 => Mem.I32, _ => Mem.I64 };
        if (!want) op = Simplify.Invert(op);
        bool sg = op is >= Op.Slt and <= Op.Sge;
        if (w < TypeBits(x.Ty))
        {
            long lo = Math.Min(ra.Lo, rb.Lo), hi = Math.Max(ra.Hi, rb.Hi);
            if (op is Op.Eq or Op.Ne) { if (hi - lo >= 1L << w) return null; }
            else
            {
                bool signed = lo >= -(1L << w - 1) && hi < 1L << w - 1, unsigned = lo >= 0 && hi < 1L << w;
                if (sg && (signed || unsigned)) sg = !unsigned;
                else if (!sg && unsigned) { }
                // Below a constant, as if without a sign: v - '0' < 10. What is negative must not look small.
                else if (!sg && op is Op.Ult or Op.Ule or Op.Ugt or Op.Uge && y.IsConst && rb.Lo >= 0 && rb.Hi < 1L << w && ra.Hi < 1L << w && ra.Lo + (1L << w) > rb.Hi) { }
                else return null;
            }
        }
        return op switch
        {
            Op.Eq => V(Op.VEq, lane, a, b), Op.Ne => V(Op.VNe, lane, a, b),
            Op.Slt or Op.Ult => V(Op.VLt, lane, a, b, sg), Op.Sle or Op.Ule => V(Op.VLe, lane, a, b, sg),
            Op.Sgt or Op.Ugt => V(Op.VLt, lane, b, a, sg), _ => V(Op.VLe, lane, b, a, sg),
        };
    }

    private static int TypeBits(Ty t) => t is Ty.I64 or Ty.F64 ? 64 : 32;
    private static bool Truth(Inst v) => v.IsCmp || v.IsFCmp || v.Op is Op.And or Op.Or && Truth(v.A!) && Truth(v.B!);
    private Inst Not(Inst m) => V(Op.VXor, m.Mem, m, All(m.Mem, -1));

    private Inst All(Mem lane, long v)
    {
        Inst c = Vec.Const(_t, VecBits.Splat(lane, v));
        c.Block = _enter;
        _enter.Insts.Insert(0, c);
        return c;
    }

    /// <summary>A value in lanes of the elements' size, and the numbers that the whole value can be.</summary>
    private (Inst V, Range R)? Lanes(Inst v)
    {
        Mem lane = _size switch { 1 => Mem.I8, 2 => Mem.I16, 4 => Mem.I32, _ => Mem.I64 };
        int w = 8 * _size;
        bool fp = v.Ty is Ty.F32 or Ty.F64;
        if (TypeBits(v.Ty) < w || w >= 32 && TypeBits(v.Ty) != w || v.IsVec) return null;
        if (v.Op is Op.Const or Op.FConst) return (All(lane, v.Imm), fp ? default : new Range(v.Imm, v.Imm));
        if (!Inside(v))
        {
            Range r = fp ? default : Range.Get(v);
            if (w < 32 && !(r.FitsSigned(w) || r.FitsUnsigned(w))) return null;
            var s = new Inst(Op.VSplat, _t) { Mem = fp ? Vec.MemOf(v.Ty) : lane, A = v };
            _enter.Add(s);
            return (s, r);
        }
        if (v.Op == Op.Load)
        {
            Range r = v.Mem switch
            {
                Mem.I8 => v.Signed ? new(-128, 127) : new(0, 255), Mem.I16 => v.Signed ? new(-32768, 32767) : new(0, 65535), _ => fp ? default : Range.Full(v.Ty),
            };
            foreach (var (from, vec) in _loads) if (from == (v.A!, v.Imm, v.Mem)) return (vec, r);
            return null;
        }
        if (fp || v.B is not { IsConst: true } k || v.Op is not (Op.Add or Op.Sub or Op.And or Op.Or or Op.Xor) || Lanes(v.A!) is not var (a, ra)) return null;
        long c = k.Imm, all = w >= 32 ? 0 : (1L << w) - 1;
        Range q = Range.Full(v.Ty);
        if (w < 32)
        {
            if (Math.Abs(c) > 1 << 20) return null;
            switch (v.Op)
            {
                case Op.Add: q = new(ra.Lo + c, ra.Hi + c); break;
                case Op.Sub: q = new(ra.Lo - c, ra.Hi - c); break;
                case Op.And when c >= 0 && c <= all: q = new(0, c); break;
                case Op.Or or Op.Xor when c >= 0 && c <= all && ra.Lo >= 0 && ra.Hi <= all: q = new(0, all); break;
                default: return null;
            }
        }
        return (V(v.Op switch { Op.Add => Op.VAdd, Op.Sub => Op.VSub, Op.And => Op.VAnd, Op.Or => Op.VOr, _ => Op.VXor }, lane, a, All(lane, c)), q);
    }
}
