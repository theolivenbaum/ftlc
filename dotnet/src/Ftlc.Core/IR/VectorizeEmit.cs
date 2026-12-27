using System.Runtime.InteropServices;

namespace Ftlc.IR;

/// <summary>Writes the vector loop. A value of w bits becomes parts: registers that hold VF lanes of w bits together, or a V128 of which only the low
/// bytes count when there are fewer.</summary>
public sealed partial class LoopVectorizer
{
    private int _vf;
    private double _gain;
    private bool _fail;
    private Block _vpre = null!, _vhead = null!, _vlatch = null!, _mid = null!, _resume = null!, _join = null!;
    private Inst _index = null!, _rounds = null!, _total = null!;     // the iteration of lane 0; how many the vector loop does; how many there are
    private readonly Dictionary<Inst, Inst[]> _vals = [];
    private readonly Dictionary<(Inst, int, Block), Inst[]> _resized = [];
    private readonly Dictionary<(Inst, int), Inst[]> _splats = [];
    private readonly Dictionary<Inst, Inst> _scalars = [];          // outer loops: copies for lane 0
    private readonly Dictionary<Inst, Inst[]> _laneVals = [];
    private readonly Dictionary<Inst, Inst> _sums = [];             // ordered reductions: the phi, then the sum
    private readonly Dictionary<Inst, Inst> _final = [];            // values after the vector loop
    private readonly Dictionary<Block, Block> _copies = [];

    // ---- parts ----

    private int Total(int w) => _vf * w / 8;
    private Ty PartTy(int total) => total >= _bytes && _bytes == 32 ? Ty.V256 : Ty.V128;
    private int PartCount(int total) => Math.Max(1, total / Vec.Bytes(PartTy(total)));

    private Inst V(Op op, Ty t, Mem m, Inst? a, Inst? b = null, Inst? c = null, long imm = 0, bool signed = false) =>
        Put(new Inst(op, t) { Mem = m, A = a, B = b, C = c, Imm = imm, Signed = signed });

    private Inst[] Map(Op op, Mem m, Inst[] a, Inst[]? b = null, Inst[]? c = null, long imm = 0, bool signed = false)
    {
        if (_fail) return a;
        var r = new Inst[a.Length];
        for (int k = 0; k < r.Length; k++) r[k] = V(op, a[k].Ty, m, a[k], b?[k], c?[k], imm, signed);
        return r;
    }

    private T InPre<T>(Func<T> make)
    {
        Block was = _at;
        _at = _vpre;
        T r = make();
        _at = was;
        return r;
    }

    private Inst[] Constants(int w, Func<int, long> lane)
    {
        int total = Total(w), n = PartCount(total), bytes = Vec.Bytes(PartTy(total)), per = bytes * 8 / w;
        var r = new Inst[n];
        Span<byte> b = stackalloc byte[32];
        for (int k = 0; k < n; k++)
        {
            b.Clear();
            for (int j = 0; j < per; j++)
            {
                long v = lane(k * per + j);
                for (int x = 0; x < w / 8; x++) b[j * (w / 8) + x] = (byte)(v >> 8 * x);
            }
            VecBits bits = VecBits.Of(b);
            r[k] = InPre(() => Put(Vec.Const(PartTy(total), bits)));
        }
        return r;
    }

    private Inst[] Splat(int w, long v) => Constants(w, _ => v);

    /// <summary>A V128 whose low bytes are those from byte off on.</summary>
    private Inst Piece(Inst[] p, int off)
    {
        int bytes = Vec.Bytes(p[0].Ty);
        Inst x = p[off / bytes];
        off %= bytes;
        if (x.Ty == Ty.V256) { x = V(off < 16 ? Op.VLow : Op.VHigh, Ty.V128, Mem.I64, x); off &= 15; }
        if (off == 0) return x;
        return off == 8 ? V(Op.VHigh, Ty.V128, Mem.I64, x) : V(Op.VSplice, Ty.V128, Mem.I16, x, x, imm: off / 2);
    }

    /// <summary>Lanes of one size from lanes of another: at least one of the sizes is the final one, by pieces of the smaller.</summary>
    private Inst[] Widen(Inst[] p, int from, int to, Func<Ty, Inst, Inst> op)
    {
        int total = Total(to);
        Ty t = PartTy(total);
        var r = new Inst[PartCount(total)];
        for (int k = 0; k < r.Length; k++) r[k] = op(t, Piece(p, k * Vec.Bytes(t) * from / to));
        return r;
    }

    private Inst[] Resize(Inst[] p, int from, int to, bool signed, bool exact)
    {
        if (from < to) return Widen(p, from, to, (t, x) => V(Op.VWiden, t, IntLane(from), x, imm: (long)IntLane(to), signed: signed));
        for (; from > to; from /= 2)
        {
            long how = exact ? signed ? 2 : 1 : 0;
            Mem m = IntLane(from);
            if (p.Length > 1)
            {
                var r = new Inst[p.Length / 2];
                for (int k = 0; k < r.Length; k++) r[k] = V(Op.VNarrow, p[0].Ty, m, p[2 * k], p[2 * k + 1], imm: how);
                p = r;
            }
            else if (p[0].Ty == Ty.V256) p = [V(Op.VNarrow, Ty.V128, m, V(Op.VLow, Ty.V128, m, p[0]), V(Op.VHigh, Ty.V128, m, p[0]), imm: how)];
            else p = [V(Op.VNarrow, Ty.V128, m, p[0], p[0], imm: how)];
        }
        return p;
    }

    /// <summary>64-bit floating point lanes to 32-bit ones.</summary>
    private Inst[] Halve(Inst[] p, Mem from, Mem to)
    {
        var h = new Inst[p.Length];
        for (int k = 0; k < h.Length; k++) h[k] = V(Op.VCvt, Ty.V128, from, p[k], imm: (long)to, signed: true);
        if (h.Length == 1) return h;
        var r = new Inst[h.Length / 2];
        for (int k = 0; k < r.Length; k++) r[k] = p[0].Ty == Ty.V256 ? V(Op.VConcat, Ty.V256, Mem.I64, h[2 * k], h[2 * k + 1]) : V(Op.VZip, Ty.V128, Mem.I64, h[2 * k], h[2 * k + 1]);
        return r;
    }

    // ---- scalars ----

    private readonly Dictionary<(long, Ty), Inst> _strides = [];

    private Inst Stride(long s, Ty t)
    {
        if (_strides.TryGetValue((s, t), out Inst? r)) return r;
        var key = (s, t);
        Block was = _at;
        _at = _vhead;       // where the index is
        r = _index;
        if (t == Ty.I32) r = Do(Op.Trunc, t, r);
        if (s < 0 && s != long.MinValue) { r = Do(Op.Neg, t, r); s = -s; }
        if (s != 1) r = (s & s - 1) == 0 ? Do(Op.Shl, t, r, K(Ty.I32, System.Numerics.BitOperations.Log2((ulong)s))) : Do(Op.Mul, t, r, K(t, s));
        _at = was;
        return _strides[key] = r;
    }

    private bool ByFormula(Inst v) => (!_outer || InnerFree(v)) && CanStart(v);

    /// <summary>The value in lane 0, for values with a step.</summary>
    private Inst Lane0(Inst v)
    {
        if (!Inside(v)) return v;
        if (v.IsConst) return K(v.Ty, v.Imm);
        if (!ByFormula(v)) return _scalars.TryGetValue(v, out Inst? c) ? c : Failed(v.Ty);
        Inst s = InPre(() => Start(v));
        return Lin(v) is not { } step || step == 0 ? s : Do(Op.Add, v.Ty, s, Stride(step, v.Ty));
    }

    private Inst Failed(Ty t) { _fail = true; return new Inst(Op.Const, t); }

    // ---- values ----

    private Inst[] Vector(Inst v, int w)
    {
        bool fl = v.Ty is Ty.F32 or Ty.F64;
        if (Uniform(v))
        {
            if (v.IsConst) return Splat(w, v.Imm);
            if (v.Op == Op.FConst) return Splat(w, v.Imm);
            bool pre = !Inside(v) || ByFormula(v);
            if (pre && _splats.TryGetValue((v, w), out Inst[]? ready)) return ready;
            Inst[] Make()
            {
                Inst s = Lane0(v);
                if (s.Ty == Ty.I64 && w < 64) s = Do(Op.Trunc, Ty.I32, s);
                if (s.Ty == Ty.I32 && w == 64) return Broken();
                Inst x = V(Op.VSplat, PartTy(Total(w)), fl ? Vec.MemOf(v.Ty) : IntLane(w), s);
                return [.. Enumerable.Repeat(x, PartCount(Total(w)))];
            }
            return pre ? _splats[(v, w)] = InPre(Make) : Make();
        }
        if (_resized.TryGetValue((v, w, _at), out Inst[]? r)) return r;
        if (Lin(v) is { } step && !_vals.ContainsKey(v))
        {
            if (TypeBits(v.Ty) < w) return Broken();
            Inst s = Lane0(v);
            if (s.Ty == Ty.I64 && w < 64) s = Do(Op.Trunc, Ty.I32, s);
            Inst x = V(Op.VSplat, PartTy(Total(w)), IntLane(w), s);
            r = Constants(w, j => unchecked(j * step));
            for (int k = 0; k < r.Length; k++) r[k] = V(Op.VAdd, x.Ty, IntLane(w), x, r[k]);
        }
        else if (v.IsCmp || v.IsFCmp) r = Map(Op.VAnd, IntLane(w), MaskOf(v, w), Splat(w, 1));
        else
        {
            if (!_vals.TryGetValue(v, out r)) return Broken();
            Range g = RangeOf(v);
            int have = _width[v];
            if (have != w)
            {
                if (fl) return Broken();
                bool sg = g.Lo < 0;
                r = Resize(r, have, w, sg, !_inexact.Contains(v) && (sg ? g.FitsSigned(w) : g.FitsUnsigned(w)));
            }
        }
        return _resized[(v, w, _at)] = r;
    }

    private Inst[] Broken() { _fail = true; return [.. Enumerable.Repeat(Vec.Const(Ty.V128, VecBits.Splat(Mem.I8, 0)), 64)]; }

    /// <summary>A condition as lanes of 0 and -1.</summary>
    private Inst[] MaskOf(Inst c, int w)
    {
        if (Uniform(c))
        {
            Inst s = Do(Op.Neg, Ty.I32, Do(Op.Ne, Ty.I32, Lane0(c), K(c.Ty, 0)));
            if (w == 64) s = Do(Op.SExt, Ty.I64, s);
            return [.. Enumerable.Repeat(V(Op.VSplat, PartTy(Total(w)), IntLane(w), s), PartCount(Total(w)))];
        }
        if (_resized.TryGetValue((c, -w, _at), out Inst[]? r)) return r;
        if (IsLogic(c)) r = Map(c.Op switch { Op.And => Op.VAnd, Op.Or => Op.VOr, _ => Op.VXor }, IntLane(w), MaskOf(c.A!, w), MaskOf(c.B!, w));
        else if (c.IsCmp || c.IsFCmp) r = _vals.TryGetValue(c, out Inst[]? m) ? Resize(m, _width[c], w, true, true) : Broken();
        else
        {
            int cw = RangeOf(c).Fit;
            r = Resize(Map(Op.VNe, IntLane(cw), Vector(c, cw), Splat(cw, 0)), cw, w, true, true);
        }
        return _resized[(c, -w, _at)] = r;
    }

    // Conditions under which a block runs, as masks; null: always.
    private readonly Dictionary<(Block, int), Inst[]?> _blockMasks = [];

    private Inst[]? BlockMask(Block b, int w)
    {
        if (b == _l.Head || Always(b)) return null;
        if (_blockMasks.TryGetValue((b, w), out Inst[]? m)) return m;
        // Runs exactly when the block that decides it runs.
        if (b.Idom is { } d && _l.In.Contains(d) && Postdominates(b, d)) return _blockMasks[(b, w)] = BlockMask(d, w);
        foreach (Block p in b.Preds)
        {
            Inst[]? e = EdgeMask(p, b, w);
            if (e == null) return _blockMasks[(b, w)] = null;
            m = m == null ? e : Map(Op.VOr, IntLane(w), m, e);
        }
        return _blockMasks[(b, w)] = m;
    }

    private Inst[]? EdgeMask(Block p, Block b, int w)
    {
        Inst[]? m = BlockMask(p, w);
        Inst t = p.Term;
        // Complete iterations never take the exit.
        if (t.Op != Op.CondBr || t.Targets![0] == t.Targets[1] || p == _l.Exit) return m;
        Inst[] c = MaskOf(t.A!, w);
        if (t.Targets[0] == b) return m == null ? c : Map(Op.VAnd, IntLane(w), m, c);
        return m == null ? Map(Op.VXor, IntLane(w), c, Splat(w, -1)) : Map(Op.VAndNot, IntLane(w), c, m);
    }

    // ---- one lane at a time ----

    /// <summary>Notes that a value is needed as a scalar in each lane.</summary>
    private bool MarkLanes(Inst v, int depth = 0)
    {
        if (!Inside(v) || v.IsConst || Lin(v) != null && !HasExtension(v) && CanStart(v)) return true;
        if (_outer || depth > 12 || !Always(v.Block)) return false;
        if (v.Op != Op.Load && (!v.IsPure || v.Op is Op.SDiv or Op.UDiv or Op.SRem or Op.URem || v.C != null)) return false;
        if (!_lanes.Add(v)) return true;
        return (v.A == null || MarkLanes(v.A, depth + 1)) && (v.B == null || MarkLanes(v.B, depth + 1));
    }

    private Inst Lane(Inst v, int j)
    {
        if (!Inside(v)) return v;
        if (v.IsConst) return K(v.Ty, v.Imm);
        if (!_lanes.Contains(v)) return Do(Op.Add, v.Ty, Lane0(v), K(v.Ty, unchecked(Lin(v)!.Value * j)));
        if (!_laneVals.TryGetValue(v, out Inst[]? l)) _laneVals[v] = l = new Inst[_vf];
        if (l[j] != null) return l[j];
        Inst c = v.Clone();
        c.A = v.A == null ? null : Lane(v.A, j);
        c.B = v.B == null ? null : Lane(v.B, j);
        return l[j] = Put(c);
    }

    private Inst[] Gather(Mem m, Func<int, Inst> lane)
    {
        int size = Passes.SizeOf(m), total = _vf * size, n = PartCount(total);
        Ty t = PartTy(total);
        var r = new Inst[n];
        for (int k = 0; k < n; k++)
        {
            int per = Math.Min(total, Vec.Bytes(t)) / size, first = k * per;
            if (t == Ty.V128) { r[k] = Half(first, per); continue; }
            r[k] = V(Op.VConcat, t, Mem.I64, Half(first, per / 2), Half(first + per / 2, per / 2));
        }
        return r;

        Inst Half(int first, int count)
        {
            Inst x = V(Op.VScalar, Ty.V128, m, lane(first));
            for (int j = 1; j < count; j++) x = V(Op.VInsert, Ty.V128, m, x, lane(first + j), imm: j);
            return x;
        }
    }

    private Inst Extract(Inst[] p, Mem m, int j, bool signed = false)
    {
        int size = Passes.SizeOf(m), per = Vec.Bytes(p[0].Ty) / size;
        Inst x = p[j / per];
        j %= per;
        if (x.Ty == Ty.V256)
        {
            bool high = j >= per / 2;
            if (high) j -= per / 2;
            if (!_halves.TryGetValue((x, high, _at), out Inst? h)) _halves[(x, high, _at)] = h = V(high ? Op.VHigh : Op.VLow, Ty.V128, Mem.I64, x);
            x = h;
        }
        return V(Op.VExtract, Vec.ScalarOf(m), m, x, imm: j, signed: signed);
    }

    private readonly Dictionary<(Inst, bool, Block), Inst> _halves = [];

    // ---- memory ----

    /// <summary>How an access with a constant step is done.</summary>
    private enum Way { Consecutive, Reverse, Even, Odd, Lanes, Uniform, Masked, PairFirst, PairSecond }

    private readonly Dictionary<Access, Way> _ways = [];

    private bool Ways()
    {
        foreach (Access a in _accesses)
        {
            if (_outer && a.Write && a.I.Block.LoopHead != _l.Head) return false;
            if (a.Step is not { } s)
            {
                if (a.Masked || !MarkLanes(a.Addr)) return false;
                _ways[a] = Way.Lanes;
                _lanes.Add(a.I);
                continue;
            }
            if (a.Masked && _outer) { if (s == 0) return false; }
            else if (a.Masked)
            {
                // Read where another access always reads or writes as well: then it cannot fail.
                bool safe = !a.Write && Partner(a, 0) != null;
                if (!safe)
                {
                    if (s != a.Size || a.Size < 4 || !Target.Current.MaskedMemory) return false;
                    _ways[a] = Way.Masked;
                    continue;
                }
            }
            if (s == 0) _ways[a] = Way.Uniform;
            else if (s == a.Size) _ways[a] = Way.Consecutive;
            else if (s == -a.Size) _ways[a] = Way.Reverse;
            else if (s == 2 * a.Size && a.Size <= 4 | a.Size == 8 && !_outer)
            {
                if (a.Write)
                {
                    if (_ways.TryGetValue(a, out _)) continue;
                    Access? b = _accesses.Find(x => x.Order > a.Order && x.Write);
                    // The first store waits for the second: what is between them has to be somewhere else altogether.
                    if (b is { Masked: false } && b.Size == a.Size && b.Step == s && Gap(a, b) is { } g && Math.Abs(g) == a.Size
                        && !_conflicts.Exists(c => c.A == a && c.B.Order < b.Order && c.B.Step == s)) (_ways[a], _ways[b]) = (Way.PairFirst, Way.PairSecond);
                    else _ways[a] = Way.Lanes;
                }
                else if (Partner(a, a.Size) != null) _ways[a] = Way.Even;
                else if (Partner(a, -a.Size) != null) _ways[a] = Way.Odd;
                else if (_l.Exit == _l.Latch) (_ways[a], _direct) = (Way.Even, false);     // the next element is there
                else _ways[a] = Way.Lanes;
            }
            else _ways[a] = Way.Lanes;
            if (!_outer && !CanStart(a.Addr)) return false;
        }
        return true;
    }

    /// <summary>The distance between two accesses with the same step, if it is known.</summary>
    private long? Gap(Access a, Access b)
    {
        if (a.Step != b.Step || !CanStart(a.Addr) || !CanStart(b.Addr) || _outer) return null;
        var (x, xc) = Split(Start(a.Addr));
        var (y, yc) = Split(Start(b.Addr));
        return Same(x, y) ? yc + b.I.Imm - xc - a.I.Imm : null;
    }

    /// <summary>An access of the same size in every iteration, that far away.</summary>
    private Access? Partner(Access a, long off) => _accesses.Find(b => b != a && !b.Masked && b.Size == a.Size && Gap(a, b) == off);

    private static Mem LaneOf(Inst access) => access.Mem;

    private Inst[] LoadParts(Inst addr, long off, int total)
    {
        Ty t = PartTy(total);
        var r = new Inst[PartCount(total)];
        Mem m = total switch { 4 => Mem.I32, 8 => Mem.I64, _ => Vec.MemOf(t) };
        for (int k = 0; k < r.Length; k++) r[k] = Put(new Inst(Op.Load, t) { Mem = m, A = addr, Imm = off + k * Vec.Bytes(t) });
        return r;
    }

    private void StoreParts(Inst addr, long off, int total, Inst[] v)
    {
        Mem m = total switch { 4 => Mem.I32, 8 => Mem.I64, _ => Vec.MemOf(v[0].Ty) };
        for (int k = 0; k < v.Length; k++) Put(new Inst(Op.Store, Ty.None) { Mem = m, A = addr, B = v[k], Imm = off + k * Vec.Bytes(v[k].Ty) });
    }

    private void EmitLoad(Inst i)
    {
        Access a = _accessOf[i];
        Way way = _ways[a];
        if (way == Way.Uniform) return;
        bool lanes = _lanes.Contains(i);
        if (lanes) for (int j = 0; j < _vf; j++) Lane(i, j);
        if (!_width.TryGetValue(i, out int w)) return;
        Mem m = LaneOf(i);
        int total = _vf * a.Size, n = PartCount(total);
        Ty t = PartTy(total);
        Inst[] r;
        switch (way)
        {
            case Way.Consecutive: r = LoadParts(Lane0(a.Addr), i.Imm, total); break;
            case Way.Reverse:
            {
                Inst p = Lane0(a.Addr);
                int per = Math.Min(total, Vec.Bytes(t)) / a.Size;
                r = new Inst[n];
                for (int k = 0; k < n; k++)
                {
                    Inst x = LoadParts(p, i.Imm - ((long)(k + 1) * per - 1) * a.Size, Math.Min(total, Vec.Bytes(t)))[0];
                    x = V(Op.VReverse, t, m, x);
                    // Of a part that is not full, the lanes are now at the top.
                    if (total < 16) x = V(Op.VSplice, t, Mem.I16, x, x, imm: (16 - total) / 2);
                    r[k] = x;
                }
                break;
            }
            case Way.Even or Way.Odd:
            {
                Inst[] p = LoadParts(Lane0(a.Addr), i.Imm - (way == Way.Odd ? a.Size : 0), 2 * total);
                if (a.Size >= 4)
                {
                    long odd = way == Way.Odd ? 1 : 0;
                    if (p.Length == 1) r = p[0].Ty == Ty.V256
                        ? [V(Op.VUnzip, Ty.V128, m, V(Op.VLow, Ty.V128, m, p[0]), V(Op.VHigh, Ty.V128, m, p[0]), imm: odd)] : [V(Op.VUnzip, Ty.V128, m, p[0], p[0], imm: odd)];
                    else { r = new Inst[n]; for (int k = 0; k < n; k++) r[k] = V(Op.VUnzip, t, m, p[2 * k], p[2 * k + 1], imm: odd); }
                    break;
                }
                int bits = 8 * a.Size;
                if (way == Way.Odd)
                {
                    Inst by = K(Ty.I32, bits);
                    for (int k = 0; k < p.Length; k++) p[k] = V(Op.VShr, p[k].Ty, IntLane(2 * bits), p[k], by);
                }
                r = Resize(p, 2 * bits, bits, false, way == Way.Odd);
                break;
            }
            case Way.Masked:
            {
                Inst p = Lane0(a.Addr);
                Inst[]? mask = BlockMask(i.Block, 8 * a.Size);
                if (mask == null || total < 16) { _fail = true; return; }
                r = new Inst[n];
                for (int k = 0; k < n; k++) r[k] = Put(new Inst(Op.VMaskLoad, t) { Mem = m, A = p, B = mask[k], Imm = i.Imm + k * Vec.Bytes(t) });
                break;
            }
            default:
                r = lanes ? Gather(m, j => _laneVals[i][j]) : Gather(m, j => Put(new Inst(Op.Load, i.Ty) { Mem = i.Mem, Signed = i.Signed, A = LaneAddress(a, j), Imm = i.Imm }) is var x && i.Ty == Ty.I64 && m == Mem.I32 ? Do(Op.Trunc, Ty.I32, x) : x);
                break;
        }
        if (lanes && way == Way.Lanes && i.Ty == Ty.I64 && m == Mem.I32) { _fail = true; return; }
        if (i.Ty is Ty.I32 or Ty.I64 && w != 8 * a.Size) r = Resize(r, 8 * a.Size, w, i.Signed, false);
        _vals[i] = r;
    }

    private Inst LaneAddress(Access a, int j) => a.Step is { } s ? Do(Op.Add, Ty.I64, Lane0(a.Addr), K(Ty.I64, s * j)) : Lane(a.Addr, j);

    private Access? _first;

    private void EmitStore(Inst i)
    {
        Access a = _accessOf[i];
        Way way = _ways[a];
        Mem m = LaneOf(i);
        int w = 8 * a.Size, total = _vf * a.Size;
        if (way == Way.PairFirst) { _first = a; Vector(i.B!, w); return; }
        Inst[] v = Vector(i.B!, w);
        Inst p = Lane0(a.Addr);
        Ty t = PartTy(total);
        if (_fail) return;
        switch (way)
        {
            case Way.Consecutive: StoreParts(p, i.Imm, total, v); break;
            case Way.Reverse:
            {
                int per = Math.Min(total, Vec.Bytes(t)) / a.Size;
                for (int k = 0; k < v.Length; k++)
                {
                    Inst x = V(Op.VReverse, t, m, v[k]);
                    if (total < 16) x = V(Op.VSplice, t, Mem.I16, x, x, imm: (16 - total) / 2);
                    StoreParts(p, i.Imm - ((long)(k + 1) * per - 1) * a.Size, Math.Min(total, Vec.Bytes(t)), [x]);
                }
                break;
            }
            case Way.PairSecond:
            {
                Inst[] o = Vector(_first!.I.B!, w);
                bool before = Gap(_first, a) < 0;       // this one has the lower address
                if (!before) { (v, o) = (o, v); p = Lane0(_first.Addr); }
                long off = before ? i.Imm : _first.I.Imm;
                Inst[] z;
                if (total < 16) z = [V(Op.VZip, t, m, v[0], o[0])];
                else if (total == 16 && _bytes == 32) z = [V(Op.VConcat, Ty.V256, m, V(Op.VZip, t, m, v[0], o[0]), V(Op.VZip, t, m, v[0], o[0], imm: 1))];
                else { z = new Inst[2 * v.Length]; for (int k = 0; k < z.Length; k++) z[k] = V(Op.VZip, t, m, v[k / 2], o[k / 2], imm: k & 1); }
                StoreParts(p, off, 2 * total, z);
                break;
            }
            case Way.Masked:
            {
                Inst[]? mask = BlockMask(i.Block, w);
                if (mask == null || total < 16) { _fail = true; return; }
                for (int k = 0; k < v.Length; k++) Put(new Inst(Op.VMaskStore, Ty.None) { Mem = m, A = p, B = v[k], C = mask[k], Imm = i.Imm + k * Vec.Bytes(t) });
                break;
            }
            default:
                for (int j = 0; j < _vf; j++) Put(new Inst(Op.Store, Ty.None) { Mem = m, A = LaneAddress(a, j), B = Extract(v, m, j), Imm = i.Imm });
                break;
        }
    }

    // ---- instructions ----

    private void Emit(Inst i)
    {
        if (i.Op == Op.Store) { EmitStore(i); return; }
        if (i.Op == Op.Load && Lin(i) == null) { EmitLoad(i); return; }
        if (i.IsTerm || i.Op == Op.Phi && i.Block == _l.Head || Lin(i) != null) return;
        if (!_width.TryGetValue(i, out int w)) return;
        Mem m = i.Ty is Ty.F32 or Ty.F64 ? Vec.MemOf(i.Ty) : IntLane(w);
        Inst a = i.A!, b = i.B!;
        Inst[] A() => Vector(a, w);
        Inst[] B() => Vector(b, w);
        Inst[] r;
        if (_inReduction.TryGetValue(i, out Reduction? red))
        {
            if (red.Ordered) return;
            if (red.Specials.TryGetValue(i, out Special? sp))
            {
                Mem sm = sp.Sad ? Mem.I64 : Mem.I32;
                Inst[] x = Vector(sp.A, sp.Sad ? 8 : 16), y = sp.B != null ? Vector(sp.B, sp.Sad ? 8 : 16) : Splat(8, 0);
                if (_fail || Total(sp.Sad ? 8 : 16) < 16) { _fail = true; return; }
                for (int k = 0; k < x.Length; k++) sp.Sums[k] = V(sp.Minus ? Op.VSub : Op.VAdd, x[k].Ty, sm, sp.Sums[k], V(sp.Sad ? Op.VSad : Op.VMulAdd, x[k].Ty, sp.Sad ? Mem.I8 : Mem.I16, x[k], y[k]));
                _vals[i] = Vector(Members(red, i), w);
                return;
            }
        }
        if (_minmax.TryGetValue(i, out var mm))
        {
            Inst[] x = Vector(mm.X, w), y = Vector(mm.M, w);
            bool sg = red != null ? MinSigned(red) : mm.Op is Op.Slt or Op.Sgt, less = mm.Op is Op.Slt or Op.Ult;
            _vals[i] = MinMax(x, y, m, sg, less);
            return;
        }
        if (_abs.TryGetValue(i, out Inst? abs)) { _vals[i] = Map(Op.VAbs, m, Vector(abs, w)); return; }
        switch (i.Op)
        {
            case Op.Phi: r = Joined(i, w, m); break;
            case Op.Select: r = Choose(red, a, b, i.C!, w, m); break;
            case Op.Add when red != null && a.IsCmp | a.IsFCmp && !Uniform(a): r = Map(Op.VSub, m, B(), MaskOf(a, w)); break;
            case Op.Add when red != null && b.IsCmp | b.IsFCmp && !Uniform(b): r = Map(Op.VSub, m, A(), MaskOf(b, w)); break;
            case Op.Add or Op.FAdd: r = Map(Op.VAdd, m, A(), B()); break;
            case Op.Sub or Op.FSub: r = Map(Op.VSub, m, A(), B()); break;
            case Op.Mul when w == 64 && RangeOf(a).FitsSigned(32) && RangeOf(b).FitsSigned(32): r = Map(Op.VMulWide, m, A(), B(), signed: true); break;
            case Op.Mul when w == 64 && RangeOf(a).FitsUnsigned(32) && RangeOf(b).FitsUnsigned(32): r = Map(Op.VMulWide, m, A(), B()); break;
            case Op.Mul or Op.FMul: r = Map(Op.VMul, m, A(), B()); break;
            case Op.FDiv: r = Map(Op.VDiv, m, A(), B()); break;
            case Op.FMin: r = Map(Op.VMin, m, A(), B()); break;
            case Op.FMax: r = Map(Op.VMax, m, A(), B()); break;
            case Op.Fma: r = Map(Op.VFma, m, A(), B(), Vector(i.C!, w)); break;
            case Op.And: r = Map(Op.VAnd, m, A(), B()); break;
            case Op.Or: r = Map(Op.VOr, m, A(), B()); break;
            case Op.Xor: r = Map(Op.VXor, m, A(), B()); break;
            case Op.Not: r = Map(Op.VXor, m, A(), Splat(w, -1)); break;
            case Op.Neg: r = Map(Op.VSub, m, Splat(w, 0), A()); break;
            case Op.FNeg: r = Map(Op.VXor, m, A(), Splat(w, 1L << (w - 1))); break;
            case Op.FAbs: r = Map(Op.VAnd, m, A(), Splat(w, ~(1L << (w - 1)))); break;
            case Op.FCopysign: r = Map(Op.VOr, m, Map(Op.VAnd, m, A(), Splat(w, ~(1L << (w - 1)))), Map(Op.VAnd, m, B(), Splat(w, 1L << (w - 1)))); break;
            case Op.FSqrt: r = Map(Op.VSqrt, m, A()); break;
            case Op.FRound: r = Map(Op.VRound, m, A(), imm: i.Imm); break;
            case Op.SExt or Op.ZExt or Op.Trunc or Op.SExt8 or Op.ZExt8 or Op.SExt16 or Op.ZExt16 or Op.BitsF or Op.FBits: r = A(); break;
            case Op.Shl or Op.Shr or Op.Sar:
                if (Average(i) is var (ax, ay, _)) r = Map(Op.VAvg, m, Vector(ax, w), Vector(ay, w));
                else r = Shift(i, a, b, w, m);
                break;
            case Op.Rotl:
            {
                int n = (int)b.Imm & (w - 1);
                Inst[] x = A();
                r = Map(Op.VOr, m, ShiftBy(Op.VShl, x, m, n), ShiftBy(Op.VShr, x, m, w - n));
                break;
            }
            case >= Op.Eq and <= Op.Uge:
            {
                bool sg = CompareAs(i).Signed;
                r = i.Op switch
                {
                    Op.Eq => Map(Op.VEq, m, A(), B()), Op.Ne => Map(Op.VNe, m, A(), B()),
                    Op.Slt or Op.Ult => Map(Op.VLt, m, A(), B(), signed: sg), Op.Sle or Op.Ule => Map(Op.VLe, m, A(), B(), signed: sg),
                    Op.Sgt or Op.Ugt => Map(Op.VLt, m, B(), A(), signed: sg), _ => Map(Op.VLe, m, B(), A(), signed: sg),
                };
                break;
            }
            case >= Op.FEq and <= Op.FLe:
                m = Vec.MemOf(a.Ty);
                r = Map(i.Op switch { Op.FEq => Op.VEq, Op.FNe => Op.VNe, Op.FLt => Op.VLt, _ => Op.VLe }, m, A(), B());
                break;
            case Op.FExt: r = Widen(Vector(a, 32), 32, 64, (t, x) => V(Op.VCvt, t, Mem.F32, x, imm: (long)Mem.F64)); break;
            case Op.FTrunc: r = Halve(Vector(a, 64), Mem.F64, Mem.F32); break;
            case Op.SIToF or Op.UIToF:
                r = w == 32 ? Map(Op.VCvt, Mem.I32, Vector(a, 32), imm: (long)Mem.F32, signed: true)
                    : Widen(Vector(a, 32), 32, 64, (t, x) => V(Op.VCvt, t, Mem.I32, x, imm: (long)Mem.F64, signed: true));
                break;
            case Op.FToSI:
                r = a.Ty == Ty.F32 ? Map(Op.VCvt, Mem.F32, Vector(a, 32), imm: (long)Mem.I32, signed: true) : Halve(Vector(a, 64), Mem.F64, Mem.I32);
                break;
            default: _fail = true; return;
        }
        _vals[i] = r;
    }

    private Inst[] MinMax(Inst[] x, Inst[] y, Mem m, bool sg, bool less)
    {
        if (m != Mem.I64) return Map(less ? Op.VMin : Op.VMax, m, x, y, signed: sg);
        return Map(Op.VSelect, m, less ? Map(Op.VLt, m, x, y, signed: sg) : Map(Op.VLt, m, y, x, signed: sg), x, y);
    }

    private Inst[] ShiftBy(Op op, Inst[] x, Mem m, int n) { Inst c = K(Ty.I32, n); var r = new Inst[x.Length]; for (int k = 0; k < r.Length; k++) r[k] = V(op, x[k].Ty, m, x[k], c); return r; }

    private Inst[] Shift(Inst i, Inst a, Inst b, int w, Mem m)
    {
        int type = TypeBits(i.Ty);
        Inst[] x = Vector(a, w);
        Op op = i.Op switch { Op.Shl => Op.VShl, Op.Shr => Op.VShr, _ => Op.VSar };
        if (!Uniform(b) && !Target.Current.LaneShifts) return Broken();
        if (!Uniform(b))
            return Map(op switch { Op.VShl => Op.VShlV, Op.VShr => Op.VShrV, _ => Op.VSarV }, m, x, Resize(Map(Op.VAnd, Mem.I32, Vector(b, 32), Splat(32, type - 1)), 32, w, false, true));
        Inst by = b.IsConst ? K(Ty.I32, b.Imm & type - 1) : Do(Op.And, Ty.I32, Lane0(b), K(Ty.I32, type - 1));
        // The operand's lanes hold a number that fits; one read as unsigned has no sign to repeat.
        if (op == Op.VSar && w < type && RangeOf(a) is { Lo: >= 0 } g && !g.FitsSigned(w)) op = Op.VShr;
        if (op == Op.VSar && m == Mem.I64)
        {
            // Shift in zeros, then repeat the bit that was the sign.
            Inst sign = V(Op.VShr, x[0].Ty, m, Splat(64, long.MinValue)[0], by);
            var r = new Inst[x.Length];
            for (int k = 0; k < r.Length; k++) r[k] = V(Op.VSub, x[k].Ty, m, V(Op.VXor, x[k].Ty, m, V(Op.VShr, x[k].Ty, m, x[k], by), sign), sign);
            return r;
        }
        var s = new Inst[x.Length];
        for (int k = 0; k < s.Length; k++) s[k] = V(op, x[k].Ty, m, x[k], by);
        return s;
    }

    private Inst[] Choose(Reduction? red, Inst c, Inst yes, Inst no, int w, Mem m)
    {
        if (red is { Op: Op.Add })
        {
            // if (c) sum += x: add x where c holds.
            if (Plus(yes, no) is { } x) return Added(Vector(no, w), x, MaskOf(c, w));
            if (Plus(no, yes) is { } y) return Added(Vector(yes, w), y, Map(Op.VXor, m, MaskOf(c, w), Splat(w, -1)));
        }
        return Map(Op.VSelect, m, MaskOf(c, w), Vector(yes, w), Vector(no, w));

        Inst? Plus(Inst sum, Inst old) => sum.Op != Op.Add || red.Specials.ContainsKey(sum) ? null : sum.A == old ? sum.B : sum.B == old ? sum.A : null;
        Inst[] Added(Inst[] old, Inst x, Inst[] mask) =>
            x is { IsConst: true, Imm: 1 } ? Map(Op.VSub, m, old, mask) : Map(Op.VAdd, m, old, Map(Op.VAnd, m, Vector(x, w), mask));
    }

    /// <summary>The phi of a join, by the masks of the ways into it.</summary>
    private Inst[] Joined(Inst p, int w, Mem m)
    {
        if (AsSelect(p, out Inst? c, out Inst? yes, out Inst? no)) return Choose(_inReduction.GetValueOrDefault(p), c, yes, no, w, m);
        Inst[] r = Vector(p.Args![^1], w);
        for (int k = p.Args.Length - 2; k >= 0; k--)
        {
            if (p.Args[k] == p.Args[^1]) continue;
            Inst[]? e = EdgeMask(p.Block.Preds[k], p.Block, w);
            r = e == null ? Vector(p.Args[k], w) : Map(Op.VSelect, m, e, Vector(p.Args[k], w), r);
        }
        return r;
    }

    // ---- the loop ----

    private int ChooseVf()
    {
        int reg = _bytes * 8, narrow = 64, wide = 8;
        bool any = false, plain = false;
        foreach (Access a in _accesses)
        {
            if (_ways[a] == Way.Uniform) continue;
            (narrow, any) = (Math.Min(narrow, 8 * a.Size), true);
        }
        foreach (Reduction r in _reductions.Values) plain |= !r.Ordered;
        foreach (var (v, w) in _width)
        {
            if (_inReduction.TryGetValue(v, out Reduction? r) && r.Specials.Count > 0 && r.Nodes.All(n => r.Specials.ContainsKey(n) || n == r.Phi)) continue;
            if (v.Op == Op.Phi && _reductions.TryGetValue(v, out r) && r.Specials.Count > 0) continue;
            wide = Math.Max(wide, w);
        }
        if (!any) narrow = wide;
        narrow = Math.Min(narrow, wide);
        int vf = reg / narrow;
        while (vf * wide > 4 * reg) vf /= 2;
        bool lanes = _ways.ContainsValue(Way.Lanes), ordered = _reductions.Values.Any(r => r.Ordered);
        int regs = _outer && _width.Count <= 8 && !lanes ? Iterations().IsConst ? 4 : 2 : _outer || lanes || ordered || _width.Count > 24 ? 1 : plain ? 4 : _width.Count <= 8 ? 2 : 1;
        while (vf * 2 * wide <= regs * reg) vf *= 2;
        if (Iterations() is { IsConst: true, Imm: var n }) while (vf > n) vf /= 2;
        return vf >= 2 && vf * narrow >= 32 ? vf : 0;
    }

    private bool Build()
    {
        _at = _checks;
        if (!Ways()) return false;
        if (Iterations() is { IsConst: true, Imm: < 4 } && !_outer) return false;
        _vf = ChooseVf();
        if (_vf == 0) return false;
        if (!EmitAliasTests(_vf)) return false;
        EmitWrapTests();
        if (Hopeless || _early is { IsConst: true, Imm: 0 }) return false;
        (_vpre, _vhead, _mid, _resume, _join) = (Fresh(), Fresh(), Fresh(), Fresh(), Fresh());
        _at = _count;
        _total = Iterations();
        _at = _vpre;
        _rounds = Do(Op.And, Ty.I64, _total, K(Ty.I64, -_vf));
        Inst zero = K(Ty.I64, 0);
        _at = _vhead;
        _index = Put(new Inst(Op.Phi, Ty.I64) { Args = [zero, zero] });
        foreach (Block b in _l.Body) _copies[b] = b == _l.Head || !_outer ? _vhead : Fresh();
        _vlatch = _copies[_l.Latch];
        foreach (Reduction r in _reductions.Values) Enter(r);
        if (_outer) Nest();
        else foreach (Block b in _l.Body) foreach (Inst i in b.Insts) { Emit(i); if (_fail) return false; }
        if (_fail) return false;
        _at = _vlatch;
        foreach (Reduction r in _reductions.Values) Leave(r);
        if (_direct && !_outer)
            foreach (Inst v in _liveOut) if (Lin(v) == null && !_inReduction.ContainsKey(v) && !(v.IsCmp || v.IsFCmp)) _last[v] = Vector(v, TypeBits(v.Ty));
        if (_fail) return false;
        Inst next = Do(Op.Add, Ty.I64, _index, K(Ty.I64, _vf));
        _index.Args![1] = next;
        Inst more = Put(new Inst(Op.Ne, Ty.I32) { A = next, B = _rounds });
        Put(new Inst(Op.CondBr, Ty.None) { A = more, Targets = [_vhead, _mid] });
        After();
        if (_fail) return false;
        SortPhis(_vhead);
        return Pays();
    }

    private static void SortPhis(Block b) { var l = b.Insts.Where(i => i.Op == Op.Phi).Concat(b.Insts.Where(i => i.Op != Op.Phi)).ToList(); b.Insts = l; }

    private static bool Plain(Reduction r) => r.Specials.Count == 0 || r.Nodes.Any(n => !r.Specials.ContainsKey(n));

    /// <summary>The phis of a reduction.</summary>
    private void Enter(Reduction r)
    {
        if (r.Ordered)
        {
            _sums[r.Phi] = Put(new Inst(Op.Phi, r.Phi.Ty) { Args = [First(r.Phi), First(r.Phi)] });
            return;
        }
        int w = r.Bits;
        _width[r.Phi] = w;
        Inst[] init = r.Op switch
        {
            Op.Mul => Splat(w, 1), Op.And => Splat(w, -1), Op.Add or Op.Or or Op.Xor => Splat(w, 0),
            _ => [.. Enumerable.Repeat(InPre(() => V(Op.VSplat, PartTy(Total(w)), IntLane(w), First(r.Phi) is var f && f.Ty == Ty.I64 && w < 64 ? Do(Op.Trunc, Ty.I32, f) : f)), PartCount(Total(w)))],
        };
        _vals[r.Phi] = Plain(r) ? [.. init.Select(x => Put(new Inst(Op.Phi, x.Ty) { Args = [x, x] }))] : init;
        foreach (Special s in r.Specials.Values)
            s.Sums = [.. Splat(s.Sad ? 8 : 16, 0).Select(x => Put(new Inst(Op.Phi, x.Ty) { Args = [x, x] }))];
        foreach (Special s in r.Specials.Values) _entered[s] = (Inst[])s.Sums.Clone();
    }

    private readonly Dictionary<Special, Inst[]> _entered = [];

    private void Leave(Reduction r)
    {
        if (r.Ordered)
        {
            Inst sum = _sums[r.Phi];
            Mem m = Vec.MemOf(r.Phi.Ty);
            int w = TypeBits(r.Phi.Ty);
            var x = new Inst[r.Chain.Count][];
            for (int c = 0; c < x.Length; c++)
            {
                x[c] = Vector(r.Chain[c].X, w);
                if (!_masked.TryGetValue(r.Chain[c].I, out var k)) continue;
                // -0.0 changes no sum, and 0.0 no difference.
                Inst[] none = Splat(w, r.Chain[c].I.Op == Op.FAdd ? 1L << (w - 1) : 0), mask = MaskOf(k.C, w);
                x[c] = k.Inverted ? Map(Op.VSelect, m, mask, none, x[c]) : Map(Op.VSelect, m, mask, x[c], none);
            }
            if (_fail) return;
            for (int j = 0; j < _vf; j++)
                for (int c = 0; c < x.Length; c++)
                {
                    Inst add = r.Chain[c].I, y = Uniform(r.Chain[c].X) && !_masked.ContainsKey(add) ? Lane0(r.Chain[c].X) : Extract(x[c], m, j);
                    sum = Put(new Inst(add.Op, add.Ty) { A = sum, B = y });
                }
            _sums[r.Phi].Args![1] = sum;
            _final[Next(r.Phi)] = sum;
            return;
        }
        if (Plain(r))
        {
            Inst[] v = Vector(Next(r.Phi), r.Bits);
            if (_fail) return;
            for (int k = 0; k < v.Length; k++) _vals[r.Phi][k].Args![1] = v[k];
        }
        foreach (Special s in r.Specials.Values)
            for (int k = 0; k < s.Sums.Length; k++) _entered[s][k].Args![1] = s.Sums[k];
    }

    /// <summary>One number from all lanes.</summary>
    private static bool MinSigned(Reduction r) => r.Bits < TypeBits(r.Phi.Ty) ? r.Values.Lo < 0 : r.Op is Op.Slt or Op.Sgt;

    private Inst Combine(Inst[] v, Mem m, Func<Inst[], Inst[], Inst[]> op, bool signed = false)
    {
        while (v.Length > 1) v = op(v[..(v.Length / 2)], v[(v.Length / 2)..]);
        Inst x = v[0];
        int size = Passes.SizeOf(m), lanes = Math.Min(Vec.Bytes(x.Ty) / size, _vf);
        if (x.Ty == Ty.V256)
        {
            x = op([V(Op.VLow, Ty.V128, m, x)], [V(Op.VHigh, Ty.V128, m, x)])[0];
            lanes = 16 / size;
        }
        for (int n = lanes / 2; n >= 1; n /= 2) x = op([x], [V(Op.VSplice, Ty.V128, m, x, x, imm: n)])[0];
        return V(Op.VExtract, Vec.ScalarOf(m), m, x, signed: signed);
    }

    /// <summary>What the vector loop leaves behind: for the rest of the iterations, and for the code after the loop.</summary>
    private void After()
    {
        _at = _mid;
        foreach (Reduction r in _reductions.Values)
        {
            if (r.Ordered) continue;
            Mem m = IntLane(r.Bits);
            Ty t = r.Phi.Ty;
            Inst init = First(r.Phi), sum = init;
            if (r.Op is Op.Slt or Op.Sgt or Op.Ult or Op.Ugt)
                {
                bool sg = MinSigned(r);
                sum = Combine(Vector(Next(r.Phi), r.Bits), m, (a, b) => MinMax(a, b, m, sg, r.Op is Op.Slt or Op.Ult), sg);
                if (t == Ty.I64 && r.Bits < 64) sum = Do(sg ? Op.SExt : Op.ZExt, t, sum);
            }
            else
            {
                Op op = r.Op switch { Op.Add => Op.VAdd, Op.Mul => Op.VMul, Op.And => Op.VAnd, Op.Or => Op.VOr, _ => Op.VXor };
                if (Plain(r)) sum = Do(r.Op, t, init, Combine(Vector(Next(r.Phi), r.Bits), m, (a, b) => Map(op, m, a, b)));
                foreach (Special s in r.Specials.Values)
                {
                    Mem sm = s.Sad ? Mem.I64 : Mem.I32;
                    Inst x = Combine(s.Sums, sm, (a, b) => Map(Op.VAdd, sm, a, b));
                    if (s.Sad && t == Ty.I32) x = Do(Op.Trunc, t, x);
                    sum = Do(Op.Add, t, sum, x);
                }
                if (r.Exts.Count > 0) sum = Do(r.Exts[0].Op, t, sum);
            }
            _final[Next(r.Phi)] = sum;
        }
        foreach (Inst p in _l.Head.Insts)
        {
            if (p.Op != Op.Phi) break;
            // Where the scalar loop goes on.
            Inst v = _reductions.ContainsKey(p) ? _final[Next(p)] : Do(Op.Add, p.Ty, Start(p), Times(Lin(p)!.Value, p.Ty, _rounds));
            _resumed.Add((p, v));
        }
        if (_direct)
            foreach (Inst v in _liveOut)
            {
                if (_final.ContainsKey(v)) continue;
                if (Lin(v) is { } s)
                {
                    if (!ByFormula(v)) { _fail = true; return; }
                    _final[v] = Do(Op.Add, v.Ty, Start(v), Times(s, v.Ty, Do(Op.Add, Ty.I64, _rounds, K(Ty.I64, -1))));
                    continue;
                }
                if (!_last.TryGetValue(v, out Inst[]? all)) { _fail = true; return; }
                _final[v] = Extract(all, Vec.MemOf(v.Ty), _vf - 1);
            }
        // After every one of them, or in the middle of a round.
        if (_direct) Put(new Inst(Op.CondBr, Ty.None) { A = Do(Op.Eq, Ty.I32, _rounds, _total), Targets = [_join, _resume] });
        else Put(new Inst(Op.Br, Ty.None) { Targets = [_resume] });
    }

    private readonly Dictionary<Inst, Inst[]> _last = [];
    private readonly List<(Inst Phi, Inst Value)> _resumed = [];

    private Inst Times(long s, Ty t, Inst n) => Do(Op.Mul, t, t == Ty.I32 ? Do(Op.Trunc, t, n) : n, K(t, s));

    // ---- outer loops ----

    /// <summary>Copies the blocks of a nest, with vectors for what differs between the lanes.</summary>
    private void Nest()
    {
        var phis = new List<Inst>();
        foreach (Block b in _l.Body)
        {
            _at = _copies[b];
            foreach (Inst i in b.Insts)
            {
                if (i.IsTerm) continue;
                bool inner = b != _l.Head && i.Op == Op.Phi;
                if (Lin(i) != null)
                {
                    if (!Inside(i) || ByFormula(i) || i.IsConst) continue;
                    Inst c = i.Clone();
                    if (!inner) { c.A = Of(i.A); c.B = Of(i.B); c.C = Of(i.C); }
                    else phis.Add(i);
                    _scalars[i] = Put(c);
                    Inst? Of(Inst? x) => x == null ? null : Lane0(x);
                }
                else if (inner)
                {
                    if (!_width.TryGetValue(i, out int w)) continue;
                    phis.Add(i);
                    int total = Total(w);
                    _vals[i] = [.. Enumerable.Range(0, PartCount(total)).Select(_ => Put(new Inst(Op.Phi, PartTy(total)) { Args = new Inst[i.Args!.Length] }))];
                }
                else Emit(i);
                if (_fail) return;
            }
        }
        // Predecessors stay in the same order, so operands do.
        foreach (Inst p in phis)
            for (int k = 0; k < p.Args!.Length; k++)
            {
                _at = _copies[p.Block.Preds[k]];
                if (_scalars.TryGetValue(p, out Inst? c)) { c.Args![k] = Lane0(p.Args[k]); continue; }
                Inst[] v = Vector(p.Args[k], _width[p]);
                if (_fail) return;
                for (int n = 0; n < v.Length; n++) _vals[p][n].Args![k] = v[n];
            }
        foreach (Block b in _l.Body)
        {
            if (b == _l.Latch) continue;
            _at = _copies[b];
            Inst t = b.Term;
            Put(new Inst(t.Op, Ty.None) { A = t.A == null ? null : Lane0(t.A), Targets = [.. t.Targets!.Select(x => _copies[x])] });
            if (_copies[b] != _vhead) SortPhis(_copies[b]);
        }
        foreach (Block b in _l.Body) if (_copies[b] != _vhead) _copies[b].Preds = [.. b.Preds.Select(p => _copies[p])];
        SortPhis(_vlatch);
    }

    // ---- what it costs ----

    private bool Pays()
    {
        double scalar = 2, vector = 2;
        foreach (Block b in _l.Body)
        {
            double times = _outer && b.LoopHead != _l.Head ? 10 : 1;
            foreach (Inst i in b.Insts)
            {
                if (i.Op == Op.CondBr && b != _l.Exit) scalar += times;
                if (Lin(i) != null && i.Op != Op.Load || i.Op == Op.Phi || i.IsTerm) continue;
                scalar += times * (i.Op switch { Op.FDiv or Op.FSqrt => 5, Op.SExt or Op.ZExt or Op.Trunc or Op.ZExt8 or Op.ZExt16 or Op.SExt8 or Op.SExt16 => 0.5, Op.Select => 1.5, _ => 1 });
            }
        }
        var used = new HashSet<Inst>();
        var work = new Stack<Inst>();
        var blocks = _copies.Values.Distinct().ToList();
        foreach (Block b in blocks) foreach (Inst i in b.Insts) if (i.HasEffect) work.Push(i);
        foreach (Inst i in _mid.Insts) work.Push(i);
        foreach (Inst i in _final.Values) work.Push(i);
        while (work.TryPop(out Inst? i))
        {
            if (!used.Add(i)) continue;
            if (i.A != null) work.Push(i.A);
            if (i.B != null) work.Push(i.B);
            if (i.C != null) work.Push(i.C);
            if (i.Args != null) foreach (Inst a in i.Args) if (a != null) work.Push(a);
        }
        foreach (var (o, c) in _copies)
        {
            if (!_outer && o != _l.Head) continue;
            double times = _outer && o.LoopHead != _l.Head ? 10 : 1;
            // Copied scalars are in the other sum neither.
            foreach (Inst i in c.Insts) if (used.Contains(i) && !(_outer && i.Ty is Ty.I32 or Ty.I64 && i.Op != Op.Load)) vector += times * Cost(i);
        }
        _gain = scalar * _vf / vector;
        return _gain > 1.25;

        static double Cost(Inst i) => i.Op switch
        {
            Op.Phi or Op.Const or Op.VConst or Op.Br or Op.CondBr => 0,
            Op.Shl or Op.Add or Op.Trunc or Op.Ne or Op.VLow => 0.3,
            Op.VDiv or Op.VSqrt => i.Ty == Ty.V256 ? 9 : 5,
            Op.VMul => i.Mem == Mem.I64 ? 6 : i.Mem == Mem.I32 ? 2 : 1,
            Op.VInsert => 1.2, Op.VMaskStore or Op.VMaskLoad => 2,
            Op.VRound or Op.VReverse or Op.VUnzip or Op.VZip => 1.5,
            Op.VLt or Op.VLe or Op.VNe => i.Signed || Vec.IsFloat(i.Mem) ? 1 : 2,
            _ => 1,
        };
    }

    // ---- into the function ----

    private void Commit()
    {
        Block pre = _l.Pre, head = _l.Head;
        Block Name(Block b) { b.Id = _f.NextBlock++; _f.Blocks.Add(b); return b; }
        Name(_count); Name(_checks); Name(_vpre);
        foreach (Block b in _copies.Values.Distinct()) Name(b);
        Name(_mid); Name(_resume); Name(_join);
        _vhead.Vector = true;
        foreach (Block b in _copies.Values) b.Vector = true;
        foreach (Block b in _l.Body) b.Vector = true;          // the rest: few rounds
        // Enough iterations for one round, and no test failed.
        _at = _count;
        Inst enough = Do(Op.Sge, Ty.I32, _total, K(Ty.I64, _vf));
        if (_early != null) enough = Do(Op.And, Ty.I32, _early, enough);
        Put(new Inst(Op.CondBr, Ty.None) { A = enough, Targets = [_checks, _resume] });
        _count.Preds = [pre];
        _checks.Preds = [_count];
        if (_ok != null) _checks.Add(new Inst(Op.CondBr, Ty.None) { A = _ok, Targets = [_vpre, _resume] });
        else _checks.Add(new Inst(Op.Br, Ty.None) { Targets = [_vpre] });
        _vpre.Preds = [_checks];
        _vpre.Add(new Inst(Op.Br, Ty.None) { Targets = [_vhead] });
        _vhead.Preds = [_vpre, _vlatch];
        _mid.Preds = [_vlatch];
        _resume.Preds = _ok != null ? [_count, _checks, _mid] : [_count, _mid];
        pre.Term.Targets![0] = _count;
        // The old loop goes on where the vector loop stopped.
        int enter = head.Preds.IndexOf(pre);
        foreach (var (p, v) in _resumed)
        {
            Inst old = p.Args![enter];
            p.Args[enter] = _resume.Add(new Inst(Op.Phi, p.Ty) { Args = _ok != null ? [old, old, v] : [old, v] });
        }
        _resume.Add(new Inst(Op.Br, Ty.None) { Targets = [head] });
        head.Preds[enter] = _resume;
        // What leaves the loops.
        Block[] t = _l.Exit.Term.Targets!;
        for (int k = 0; k < t.Length; k++) if (t[k] == _l.After) t[k] = _join;
        _join.Preds = _direct ? [_l.Exit, _mid] : [_l.Exit];
        _l.After.Preds[_l.After.Preds.IndexOf(_l.Exit)] = _join;
        if (_direct)
        {
            var phis = new Dictionary<Inst, Inst>();
            foreach (Inst v in Ordered()) phis[v] = _join.Add(new Inst(Op.Phi, v.Ty) { Args = [v, _final[v]] });
            var own = new HashSet<Block>(_copies.Values) { _count, _checks, _vpre, _mid, _resume, _join };
            Inst To(Inst v) => phis.GetValueOrDefault(v, v);
            foreach (Block b in _f.Blocks)
            {
                if (_l.In.Contains(b) || own.Contains(b)) continue;
                foreach (Inst i in b.Insts)
                {
                    if (i.A != null) i.A = To(i.A);
                    if (i.B != null) i.B = To(i.B);
                    if (i.C != null) i.C = To(i.C);
                    if (i.Args != null) for (int k = 0; k < i.Args.Length; k++) i.Args[k] = To(i.Args[k]);
                }
            }
        }
        _join.Add(new Inst(Op.Br, Ty.None) { Targets = [_l.After] });

        // In the order of the program, so that the same input gives the same code.
        IEnumerable<Inst> Ordered() => _l.Body.SelectMany(b => b.Insts).Where(_liveOut.Contains);
    }
}
