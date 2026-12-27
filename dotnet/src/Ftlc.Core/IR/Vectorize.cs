using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Ftlc.IR;

/// <summary>The loop vectorizer. A loop that can be counted gets a copy that does VF iterations at once; the loop itself stays for
/// the rest, for short counts, and for memory that overlaps. The steps: find out how each value changes from one iteration to the
/// next (Lin), which accesses could be reordered (VectorizeMemory.cs), how narrow each value can be computed, then widen the body
/// into new blocks (VectorizeEmit.cs) and compare costs. Until then the function stays as it was. An outer loop can be the one that is widened, when
/// its inner loops do the same number of iterations in all lanes.</summary>
public sealed partial class LoopVectorizer
{
    private readonly Function _f;
    private readonly LoopShape _l;
    private readonly bool _outer;
    private readonly int _bytes = Target.Current.VectorBytes;   // of a register

    /// <summary>Vectorizes what it can; true when something changed.</summary>
    public static bool Run(Function f)
    {
        if (f.NoPromote || f.HasLabels || Target.Current.VectorBytes == 0) return false;
        bool any = false;
        foreach (Block b in f.Blocks) b.Mark = false;
        LoopPasses.Preheaders(f);
        f.Dominators();
        if (!f.Blocks.Exists(b => b.LoopDepth > 0)) return false;
        var done = new HashSet<Block>();
        for (bool again = true; again;)
        {
            again = false;
            // Inner loops first. When one is only half good, the loop around it may do better.
            foreach (Block h in f.Blocks.Where(b => b.LoopHead == b && !b.Vector && !done.Contains(b)).OrderByDescending(b => b.LoopDepth).ThenBy(b => b.Order).ToList())
            {
                done.Add(h);
                if (LoopShape.At(f, h) is not { } l) continue;
                bool ok = false;
                if (l.Innermost)
                {
                    var v = new LoopVectorizer(f, l, false);
                    ok = v.Analyze() && v.Build();
                    if (Outer(f, l) is { } around && !done.Contains(around.Head))
                    {
                        var o = new LoopVectorizer(f, around, true);
                        if (o.Analyze() && o.Build() && (!ok || o._gain > 1.5 * v._gain))
                        {
                            (v, ok) = (o, true);
                            foreach (Block b in around.Body) done.Add(b);
                        }
                    }
                    if (ok) v.Commit();
                }
                if (!ok) continue;
                any = again = true;
                f.Rebuild();
                LoopPasses.Preheaders(f);
                f.Dominators();
                break;
            }
        }
        return any;
    }

    private static LoopShape? Outer(Function f, LoopShape l)
    {
        for (Block? d = l.Head.Idom; d != null; d = d == f.Entry ? null : d.Idom)
            if (d.LoopHead == d && d.LoopDepth == l.Head.LoopDepth - 1) return LoopShape.At(f, d) is { } o && o.In.Contains(l.Head) ? o : null;
        return null;
    }

    private LoopVectorizer(Function f, LoopShape l, bool outer) { _f = f; _l = l; _outer = outer; }

    private bool Inside(Inst v) => _l.In.Contains(v.Block);

    private static int TypeBits(Ty t) => t is Ty.I64 or Ty.F64 ? 64 : 32;
    private static Mem IntLane(int bits) => bits switch { 8 => Mem.I8, 16 => Mem.I16, 32 => Mem.I32, _ => Mem.I64 };

    // ---- how values change ----

    private readonly Dictionary<Inst, long?> _lin = [];
    private readonly HashSet<Inst> _assumed = [];

    /// <summary>The value in iteration k is the one in iteration 0 plus k times this, modulo the type; null: not so. For a SExt or ZExt this
    /// holds only when its operand does not wrap around, which NoWrap then has to check.</summary>
    private long? Lin(Inst v)
    {
        if (!Inside(v)) return 0;
        if (_lin.TryGetValue(v, out long? s)) return s;
        _lin[v] = null;
        s = LinOf(v);
        _lin[v] = s;
        return s;
    }

    private long? LinOf(Inst v)
    {
        switch (v.Op)
        {
            case Op.Phi when v.Block == _l.Head: return Step(v);
            case Op.Phi:
            {
                Inst first = v.Args![0];
                if (!_outer) return Array.TrueForAll(v.Args, a => a == first) ? Lin(first) : null;
                // All lanes go the same way. A phi of an inner loop: assume what enters, then see whether what comes back agrees.
                Inst? entering = null;
                for (int k = 0; k < v.Args.Length; k++) if (v.Block.Preds[k].Order < v.Block.Order) { entering = v.Args[k]; break; }
                if (entering == null || Lin(entering) is not { } s) return null;
                _lin[v] = s;
                var before = new Dictionary<Inst, long?>(_lin);
                foreach (Inst a in v.Args)
                    if (Lin(a) != s)
                    {
                        // What was derived from the assumption goes with it.
                        foreach (Inst k in _lin.Keys.ToArray()) if (!before.ContainsKey(k)) _lin.Remove(k);
                        return null;
                    }
                return s;
            }
            case Op.Add: return Lin(v.A!) + Lin(v.B!);
            case Op.Sub: return Lin(v.A!) - Lin(v.B!);
            case Op.Neg or Op.Not: return -Lin(v.A!);
            case Op.Mul when v.B!.IsConst: return Lin(v.A!) is { } m ? Narrow(m * v.B.Imm, v.Ty) : null;
            case Op.Shl when v.B!.IsConst: return Lin(v.A!) is { } h ? Narrow(h << (int)(v.B.Imm & (v.Ty == Ty.I64 ? 63 : 31)), v.Ty) : null;
            case Op.SExt or Op.ZExt: return Lin(v.A!) is { } x ? Narrow(x, Ty.I32) : null;
            case Op.Trunc: return Lin(v.A!) is { } t ? Narrow(t, Ty.I32) : null;
            case Op.Load:
                // From one address, always executed, and nothing in the loop writes there (Memory makes sure): the same in all lanes.
                return !v.Volatile && Lin(v.A!) == 0 && Always(v.Block) ? 0 : null;
            default:
                if (Folding(v)) return 0;
                if (!v.IsPure || v.Op is Op.SDiv or Op.UDiv or Op.SRem or Op.URem && !Always(v.Block)) return null;
                return Lin(v.A!) == 0 && (v.B == null || Lin(v.B) == 0) && (v.C == null || Lin(v.C) == 0) ? 0 : null;
        }

        static long Narrow(long s, Ty t) => t == Ty.I32 ? (int)s : s;
        static bool Folding(Inst i) => i.Op is Op.Const or Op.FConst or Op.VConst or Op.GlobalAddr or Op.FuncAddr or Op.TlsAddr or Op.Alloca;
    }

    /// <summary>The constant step of a phi of the loop's head.</summary>
    private long? Step(Inst phi)
    {
        if (phi.Ty is not (Ty.I32 or Ty.I64)) return null;
        long s = 0;
        Inst v = Next(phi);
        for (int n = 0; v != phi; n++)
        {
            if (n > 8 || !Inside(v)) return null;
            if (v is { Op: Op.Add, B.IsConst: true }) { s += v.B.Imm; v = v.A!; } else return null;
        }
        return phi.Ty == Ty.I32 ? (int)s : s;
    }

    private int BackEdge => _l.Head.Preds.IndexOf(_l.Latch);
    private Inst Next(Inst phi) => phi.Args![BackEdge];
    private Inst First(Inst phi) => phi.Args![1 - BackEdge];

    /// <summary>The same in every lane.</summary>
    private bool Uniform(Inst v) => Lin(v) == 0;

    // ---- control flow ----

    private readonly Dictionary<Block, bool> _always = [];

    /// <summary>Runs in every complete iteration of the loop.</summary>
    private bool Always(Block b)
    {
        if (_always.TryGetValue(b, out bool a)) return a;
        return _always[b] = b.Dominates(_l.Latch);
    }

    /// <summary>Every way from a to the end of the iteration goes through b.</summary>
    private bool Postdominates(Block b, Block a)
    {
        if (a == b) return true;
        var seen = new HashSet<Block> { a };
        var work = new Stack<Block>();
        work.Push(a);
        while (work.TryPop(out Block? x))
        {
            if (x == _l.Latch) return false;
            foreach (Block s in x.Succs) if (s != b && _l.In.Contains(s) && s != _l.Head && seen.Add(s)) work.Push(s);
        }
        return true;
    }

    /// <summary>A phi where the two ways from one condition meet: its value for true and for false.</summary>
    private bool AsSelect(Inst phi, [NotNullWhen(true)] out Inst? c, [NotNullWhen(true)] out Inst? yes, [NotNullWhen(true)] out Inst? no)
    {
        c = yes = no = null;
        Block j = phi.Block;
        if (phi.Op != Op.Phi || j == _l.Head || j.Preds.Count != 2 || j.Idom is not { Term.Op: Op.CondBr } d || !_l.In.Contains(d)) return false;
        for (int k = 0; k < 2; k++)
        {
            Block arm = d.Term.Targets![k];
            for (int p = 0; p < 2; p++)
            {
                Block from = j.Preds[p];
                // The way for this side ends in this predecessor, and the other one does not.
                if (arm == j ? from != d : !arm.Dominates(from)) continue;
                if (arm != j && !arm.Preds.TrueForAll(x => x == d)) return false;
                if (k == 0) yes = yes == null ? phi.Args![p] : null; else no = no == null ? phi.Args![p] : null;
            }
        }
        c = d.Term.A!;
        return yes != null && no != null && d.Term.Targets![0] != d.Term.Targets[1];
    }

    // ---- reductions ----

    private sealed class Reduction
    {
        public required Inst Phi;
        public Op Op;                       // Add, Mul, And, Or, Xor; Slt, Sgt, Ult, Ugt: a minimum or maximum that this comparison selects
        public HashSet<Inst> Nodes = [];    // from the phi (not in it) to the value for the next iteration
        public bool Ordered;                // floating point: one addition after another
        public List<(Inst I, Inst X)> Chain = [];   // the ordered ones, first to last
        public int Bits;                    // of a lane
        public List<Inst> Exts = [];        // extensions of the low bits, on the way
        public bool Low;                    // only the low bits of the phi are right, and nothing looks at the others
        public Range Values;                // minimum, maximum: of all that is compared
        public Dictionary<Inst, Special> Specials = [];
    }

    /// <summary>An addend that is summed up on its own: bytes through VSad, products of 16-bit numbers through VMulAdd.</summary>
    private sealed class Special { public Inst A = null!; public Inst? B; public bool Sad, Minus; public Inst[] Sums = []; }

    private readonly Dictionary<Inst, List<Inst>> _users = [];
    private readonly HashSet<Inst> _liveOut = [];
    private readonly Dictionary<Inst, Reduction> _reductions = [];
    private readonly Dictionary<Inst, Reduction> _inReduction = [];

    private void FindUsers()
    {
        foreach (Block b in _f.Blocks)
        {
            bool inside = _l.In.Contains(b);
            foreach (Inst i in b.Insts)
            {
                if (inside) { Use(i.A, i); Use(i.B, i); Use(i.C, i); if (i.Args != null) foreach (Inst a in i.Args) Use(a, i); continue; }
                Out(i.A); Out(i.B); Out(i.C);
                if (i.Args != null) foreach (Inst a in i.Args) Out(a);
            }
        }
        void Use(Inst? v, Inst by)
        {
            if (v == null || !Inside(v)) return;
            if (!_users.TryGetValue(v, out List<Inst>? l)) _users[v] = l = [];
            l.Add(by);
        }
        void Out(Inst? v) { if (v != null && Inside(v)) _liveOut.Add(v); }
    }

    private List<Inst> Users(Inst v) => _users.GetValueOrDefault(v) ?? [];

    private bool FindReduction(Inst phi)
    {
        var r = new Reduction { Phi = phi };
        Inst next = Next(phi);
        if (!Inside(next) || next == phi) return false;
        if (phi.Ty is Ty.F32 or Ty.F64)
        {
            // In order: next = ((phi + x) + y) ...
            for (Inst v = next; v != phi;)
            {
                if (!Inside(v) || !Always(v.Block)) return ConditionalSum(r, next);
                if (v.Op == Op.FAdd && Leads(v.B!, phi) && !Leads(v.A!, phi)) { r.Chain.Add((v, v.A!)); r.Nodes.Add(v); v = v.B!; }
                else if (v.Op is Op.FAdd or Op.FSub && Leads(v.A!, phi)) { r.Chain.Add((v, v.B!)); r.Nodes.Add(v); v = v.A!; }
                else return ConditionalSum(r, next);
                if (r.Chain.Count > 8) return false;
            }
            r.Chain.Reverse();
            r.Ordered = true;
            return Closed(r, next) && r.Chain.TrueForAll(c => c.I.Block.LoopHead == _l.Head || !_outer);
        }
        r.Bits = TypeBits(phi.Ty);
        r.Values = RangeOf(First(phi));
        if (!Member(r, next) || r.Op == default) return false;
        if (r.Op is Op.Slt or Op.Sgt or Op.Ult or Op.Ugt)
        {
            // Only numbers from the start and from outside go round: where they all fit, extensions do nothing.
            if (r.Exts.Exists(e => Extended(e.Op) is var x && (r.Values.Lo < x.Lo || r.Values.Hi > x.Hi))) return false;
            if (r.Op is Op.Slt or Op.Sgt || r.Values.Lo >= 0) r.Bits = Math.Min(r.Bits, r.Values.Fit);
            if (r.Bits == 64 && phi.Ty == Ty.I32) return false;
            foreach (Inst n in r.Nodes) if (!n.IsCmp) _ranges[n] = r.Values;
            _ranges[phi] = r.Values;
        }
        else if (r.Exts.Count > 0)
        {
            if (r.Exts.Exists(e => e.Op != r.Exts[0].Op)) return false;
            int low = r.Exts[0].Op is Op.SExt8 or Op.ZExt8 ? 8 : 16;
            r.Bits = r.Op == Op.Mul ? 16 : low;
            if (r.Exts.Count > 1 || r.Exts[0] != next)
            {
                if (_outer || !Users(phi).TrueForAll(r.Exts.Contains)) return false;
                r.Low = true;
            }
        }
        return Closed(r, next);
    }

    private static Range Extended(Op o) => o switch { Op.SExt8 => new(-128, 127), Op.ZExt8 => new(0, 255), Op.SExt16 => new(-32768, 32767), _ => new(0, 65535) };
    private static bool IsLowExt(Inst v) => v.Op is Op.SExt8 or Op.ZExt8 or Op.SExt16 or Op.ZExt16;

    /// <summary>if (c) s += x; as s += c ? x : -0.0.</summary>
    private bool ConditionalSum(Reduction r, Inst next)
    {
        if (_outer) return false;
        r.Nodes.Clear();
        r.Chain.Clear();
        if (next.Op == Op.Select ? !Take(next, next.A!, next.B!, next.C!) : !AsSelect(next, out Inst? c, out Inst? y, out Inst? n) || !Take(next, c, y, n)) return false;
        r.Ordered = true;
        return Closed(r, next);

        bool Take(Inst sel, Inst c, Inst yes, Inst no)
        {
            bool swap = yes == r.Phi;
            if (swap) (yes, no) = (no, yes);
            if (no != r.Phi || !Inside(yes)) return false;
            Inst x;
            if (yes.Op is Op.FAdd or Op.FSub && yes.A == r.Phi) x = yes.B!; else if (yes.Op == Op.FAdd && yes.B == r.Phi) x = yes.A!; else return false;
            r.Nodes.Add(sel);
            r.Nodes.Add(yes);
            r.Chain.Add((yes, x));
            _masked[yes] = (c, swap);
            return true;
        }
    }

    /// <summary>Addends that count only where a condition holds (or, inverted, does not).</summary>
    private readonly Dictionary<Inst, (Inst C, bool Inverted)> _masked = [];

    private bool Leads(Inst v, Inst phi)
    {
        for (int n = 0; n < 8; n++)
        {
            if (v == phi) return true;
            if (!Inside(v) || v.Op is not (Op.FAdd or Op.FSub)) return false;
            if (v.Op == Op.FAdd && v.B == phi) return true;
            v = v.A!;
        }
        return false;
    }

    /// <summary>Whether v is the phi combined with things that do not depend on it, by one associative operation.</summary>
    private bool Member(Reduction r, Inst v, int depth = 0)
    {
        if (v == r.Phi || r.Nodes.Contains(v)) return true;
        if (!Inside(v) || depth > 24 || v.Ty != r.Phi.Ty) return false;
        bool Kind(Op o) { if (r.Op == default) r.Op = o; return r.Op == o; }
        switch (v.Op)
        {
            case Op.Add or Op.Mul or Op.And or Op.Or or Op.Xor:
                if (Depends(v.A!, r.Phi) == Depends(v.B!, r.Phi)) return false;
                if (!Kind(v.Op)) return false;
                r.Nodes.Add(v);
                return Member(r, Depends(v.A!, r.Phi) ? v.A! : v.B!, depth + 1);
            case Op.SExt8 or Op.ZExt8 or Op.SExt16 or Op.ZExt16:
                r.Nodes.Add(v);
                r.Exts.Add(v);
                return Member(r, v.A!, depth + 1);
            case Op.Sub:
                if (Depends(v.B!, r.Phi) || !Kind(Op.Add)) return false;
                r.Nodes.Add(v);
                return Member(r, v.A!, depth + 1);
            case Op.Select or Op.Phi:
            {
                if (v.Op == Op.Phi && _outer) return InnerPhi(r, v, depth);
                Inst? c = v.A, a = v.B, b = v.C;
                if (v.Op == Op.Phi)
                {
                    if (v.Block == _l.Head) return false;
                    if (!AsSelect(v, out c, out a, out b))
                    {
                        // More than two ways: all members, and no condition on them depends on the phi (Closed sees to that).
                        r.Nodes.Add(v);
                        return Array.TrueForAll(v.Args!, x => Member(r, x, depth + 1));
                    }
                }
                if (Depends(c!, r.Phi))
                {
                    // x < m ? x : m
                    if (!c!.IsCmp || c.A == c.B || c.Op is Op.Eq or Op.Ne) return false;
                    Inst m = Depends(c.A!, r.Phi) ? c.A! : c.B!, x = m == c.A ? c.B! : c.A!;
                    if (Depends(x, r.Phi)) return false;
                    // The comparison may see an extension of what is selected.
                    bool ext = IsLowExt(m) && (a == m.A || b == m.A);
                    if (ext) { r.Nodes.Add(m); r.Exts.Add(m); }
                    Inst old = ext ? m.A! : m;
                    if (!(a == old && b == x || a == x && b == old)) return false;
                    Op o = c.Op switch { Op.Sle => Op.Slt, Op.Sge => Op.Sgt, Op.Ule => Op.Ult, Op.Uge => Op.Ugt, var y => y };
                    // Selects the smaller one: "first < second ? first : second".
                    if (a != (ext && m == c.A ? old : c.A)) o = o switch { Op.Slt => Op.Sgt, Op.Sgt => Op.Slt, Op.Ult => Op.Ugt, _ => Op.Ult };
                    if (!Kind(o)) return false;
                    r.Nodes.Add(v);
                    r.Nodes.Add(c);
                    _minmax[v] = (o, x, old);
                    Range g = RangeOf(x);
                    r.Values = new(Math.Min(r.Values.Lo, g.Lo), Math.Max(r.Values.Hi, g.Hi));
                    return Member(r, old, depth + 1);
                }
                r.Nodes.Add(v);
                return Member(r, a!, depth + 1) && Member(r, b!, depth + 1);
            }
            default: return false;
        }
    }

    private bool InnerPhi(Reduction r, Inst v, int depth)
    {
        r.Nodes.Add(v);
        return Array.TrueForAll(v.Args!, x => Member(r, x, depth + 1));
    }

    /// <summary>Minima and maxima of a reduction: the comparison that selects, the new value and the old one.</summary>
    private readonly Dictionary<Inst, (Op Op, Inst X, Inst M)> _minmax = [];

    private bool Depends(Inst v, Inst phi)
    {
        if (v == phi) return true;
        if (!Inside(v)) return false;
        var seen = new HashSet<Inst>();
        var work = new Stack<Inst>();
        work.Push(v);
        while (work.TryPop(out Inst? x))
        {
            if (x == phi) return true;
            if (!Inside(x) || x.Op == Op.Phi && x.Block == _l.Head || !seen.Add(x)) continue;
            if (seen.Count > 400) return true;
            if (x.A != null) work.Push(x.A);
            if (x.B != null) work.Push(x.B);
            if (x.C != null) work.Push(x.C);
            if (x.Args != null) foreach (Inst a in x.Args) work.Push(a);
        }
        return false;
    }

    /// <summary>Nothing but the reduction itself looks at its unfinished sums.</summary>
    private bool Closed(Reduction r, Inst next)
    {
        foreach (Inst n in r.Nodes.Append(r.Phi))
        {
            if (n != next && _liveOut.Contains(n)) return false;
            foreach (Inst u in Users(n)) if (!r.Nodes.Contains(u) && !(n == next && u == r.Phi)) return false;
        }
        foreach (Inst n in r.Nodes) _inReduction[n] = r;
        _reductions[r.Phi] = r;
        return true;
    }

    // ---- what has to be widened ----

    /// <summary>Which values need vectors, and in how many bits (from their users: at most, and at least).</summary>
    private readonly Dictionary<Inst, (int Most, int Least)> _need = [];
    private readonly Dictionary<Inst, int> _width = [];
    private readonly Dictionary<Inst, Range> _ranges = [];
    private readonly HashSet<Inst> _lanes = [];     // values needed as scalars of each lane

    private Range RangeOf(Inst v)
    {
        if (_ranges.TryGetValue(v, out Range r)) return r;
        // |-32768| needs all bits of its lane, as a number without a sign.
        if (v.Op == Op.Select && v.Ty == Ty.I32 && Absolute(v) is { } x && RangeOf(x) is { Lo: > int.MinValue } of) return _ranges[v] = new(0, Math.Max(-of.Lo, of.Hi));
        return _ranges[v] = Range.Get(v);
    }

    private void Need(Inst v, int bits)
    {
        if (Uniform(v)) return;
        _need[v] = _need.TryGetValue(v, out var n) ? (Math.Max(n.Most, bits), Math.Min(n.Least, bits)) : (bits, bits);
    }

    private bool Analyze()
    {
        if (_l.Body.Count > 24) return false;
        if (_outer && _l.Exit != _l.Latch) return false;
        int size = 0;
        foreach (Block b in _l.Body)
        {
            size += b.Insts.Count;
            if (b.Term.Op is not (Op.Br or Op.CondBr)) return false;
            foreach (Inst i in b.Insts)
                if (i.Volatile || i.IsVec || i.IsVecOp || i.B is { IsVec: true } || i.Op is Op.Call or Op.Syscall or Op.AsmOp or Op.MemCopy or Op.MemZero or Op.Trap or Op.VMaskStore) return false;
        }
        if (size > 600) return false;
        if (!CountIterations()) return false;
        _at = _checks;
        FindUsers();
        foreach (Inst p in _l.Head.Insts)
        {
            if (p.Op != Op.Phi) break;
            if (Lin(p) == null && !FindReduction(p)) return false;
        }
        if (!Memory()) return false;
        _direct = _l.Exit == _l.Latch && _liveOut.All(CanFinish);
        return Widths();
    }

    /// <summary>Whether the value after the last iteration can be had from the vector loop.</summary>
    private bool CanFinish(Inst v)
    {
        foreach (Reduction r in _reductions.Values) if (v == Next(r.Phi)) return true;
        if (Lin(v) is not null) return v.Op != Op.Load || Uniform(v);
        return !_inReduction.ContainsKey(v) && !(v.Op == Op.Phi && v.Block == _l.Head) && Always(v.Block) && !_outer;
    }

    private bool _direct;       // the vector loop may do the last iteration

    private bool Widths()
    {
        foreach (Reduction r in _reductions.Values)
        {
            if (r.Ordered) foreach (var (i, x) in r.Chain) Need(x, TypeBits(x.Ty));
            else Need(Next(r.Phi), r.Bits);
            if (r.Low) _direct = false;
        }
        if (_direct) foreach (Inst v in _liveOut) if (Lin(v) == null && !_inReduction.ContainsKey(v)) Need(v, TypeBits(v.Ty));
        foreach (Block b in _l.Body)
            foreach (Inst i in b.Insts)
            {
                if (_outer && i.Op == Op.Phi && b != _l.Head && Lin(i) == null && (Users(i).Count > 0 || _liveOut.Contains(i))) Need(i, TypeBits(i.Ty));
                if (i.Op == Op.CondBr && b != _l.Exit && !Uniform(i.A!))
                {
                    if (_outer) return false;
                    if (!NeedMask(i.A!)) return false;
                }
            }
        // Users before what they use.
        for (int k = _l.Body.Count - 1; k >= 0; k--)
        {
            List<Inst> l = _l.Body[k].Insts;
            for (int j = l.Count - 1; j >= 0; j--)
            {
                Inst i = l[j];
                if (i.Op == Op.Store) { if (!Uniform(i.B!)) Need(i.B!, 8 * Passes.SizeOf(i.Mem)); }
                else if (_need.TryGetValue(i, out var n))
                {
                    if (Lin(i) is not null) { if (!NoWrap(i) || !_outer && !CanStart(i)) return false; _width[i] = Math.Min(n.Most, TypeBits(i.Ty)); }
                    else if (!Width(i, n.Most, n.Least)) return false;
                }
            }
        }
        return true;
    }

    /// <summary>A condition as a mask.</summary>
    private bool NeedMask(Inst c)
    {
        if (Uniform(c)) return true;
        if (c.IsCmp || c.IsFCmp) { Need(c, 8); return true; }
        if (IsLogic(c)) return NeedMask(c.A!) && NeedMask(c.B!);
        Need(c, RangeOf(c).Fit);
        return c.Ty == Ty.I32;
    }

    /// <summary>and, or, xor of truth values.</summary>
    private bool IsLogic(Inst c) => Inside(c) && c.Op is Op.And or Op.Or or Op.Xor && RangeOf(c.A!) is { Lo: 0, Hi: 1 } && RangeOf(c.B!) is { Lo: 0, Hi: 1 };

    /// <summary>Picks the lanes in which a value is computed, given the bits its users read, and tells its operands.</summary>
    private bool Width(Inst i, int d, int least)
    {
        Inst a = i.A!, b = i.B!;
        int type = TypeBits(i.Ty);
        if (i.Ty is Ty.F32 or Ty.F64)
        {
            _width[i] = type;
            switch (i.Op)
            {
                case Op.Load: return true;
                case Op.FAdd or Op.FSub or Op.FMul or Op.FDiv or Op.FMin or Op.FMax or Op.FCopysign: Need(a, type); Need(b, type); return true;
                case Op.Fma: Need(a, type); Need(b, type); Need(i.C!, type); return true;
                case Op.FNeg or Op.FAbs or Op.FSqrt or Op.FRound: Need(a, type); return true;
                case Op.FExt: Need(a, 32); return true;
                case Op.FTrunc: Need(a, 64); return true;
                case Op.BitsF: Need(a, type); return true;
                case Op.SIToF: Need(a, 32); return RangeOf(a).FitsSigned(32);
                case Op.UIToF: Need(a, 32); return RangeOf(a) is { Lo: >= 0, Hi: <= int.MaxValue };
                case Op.Select: Need(b, type); Need(i.C!, type); return NeedMask(a);
                case Op.Phi: foreach (Inst x in i.Args!) Need(x, type); return Phi(i);
                default: return false;
            }
        }
        if (i.Ty is not (Ty.I32 or Ty.I64)) return false;
        Range r = RangeOf(i);
        int w = Math.Min(Math.Min(d, r.Fit), type);
        // A reduction's own values keep the width of the phi.
        if (_inReduction.TryGetValue(i, out Reduction? red)) w = red.Bits;
        switch (i.Op)
        {
            case Op.Load:
                w = 8 * Passes.SizeOf(i.Mem);
                // Loads extend for nothing: straight to what every user wants.
                if (least > w && Always(i.Block)) w = least;
                _width[i] = w;
                return true;
            case Op.Phi:
                if (i.Block == _l.Head) { _width[i] = _reductions.TryGetValue(i, out Reduction? own) ? own.Bits : w; return true; }
                if (_outer && red == null) w = type;
                _width[i] = w;
                foreach (Inst x in i.Args!) Need(x, w);
                return Phi(i);
            case Op.Add or Op.Sub:
                if (red != null && red.Op == Op.Add && IsSpecial(red, i)) { _width[i] = w; Need(Members(red, i), w); return true; }
                _width[i] = w;
                Need(a, w);
                Need(b, w);
                return true;
            case Op.And or Op.Or or Op.Xor: _width[i] = w; Need(a, w); Need(b, w); return true;
            case Op.Neg or Op.Not: _width[i] = w; Need(a, w); return true;
            case Op.SExt or Op.ZExt or Op.Trunc or Op.SExt8 or Op.ZExt8 or Op.SExt16 or Op.ZExt16:
                if (red != null) { _width[i] = w; Need(a, w); return true; }
                _width[i] = w;
                Need(a, w);
                return true;
            case Op.Mul:
                _width[i] = w = Math.Max(w, 16);
                Need(a, w);
                Need(b, w);
                return true;
            case Op.Shl:
                w = Math.Max(w, 16);
                if (!Uniform(b)) { w = type; Need(b, 32); }
                _width[i] = w;
                Need(a, w);
                return true;
            case Op.Sar or Op.Shr:
            {
                if (Average(i) is var (x, y, aw))
                {
                    _width[i] = aw;
                    Need(x, aw);
                    Need(y, aw);
                    return true;
                }
                Range ra = RangeOf(a);
                int full = i.Op == Op.Shr && ra.Lo < 0 ? type : Math.Min(ra.Fit, type);
                w = full;
                if (!Uniform(b)) { w = type; Need(b, 32); if (i.Op == Op.Sar && w == 64) return false; }
                else if (b.IsConst && (b.Imm & type - 1) + d <= type) w = Math.Min(w, (int)BitOperations.RoundUpToPowerOf2((uint)((b.Imm & type - 1) + d)));
                _width[i] = w = Math.Max(w, 16);
                if (w < full) _inexact.Add(i);
                Need(a, w);
                return true;
            }
            case Op.Rotl: if (!b.IsConst) return false; _width[i] = type; Need(a, type); return true;
            case Op.Select:
                _width[i] = w;
            {
                if (_minmax.TryGetValue(i, out var mm)) { Need(mm.X, w); Need(mm.M, w); return true; }
                if (red == null && Absolute(i) is { } v && !RangeOf(v).FitsUnsigned(32) && RangeOf(v).FitsSigned(32))
                {
                    foreach (int k in (ReadOnlySpan<int>)[8, 16, 32]) if (RangeOf(v).FitsSigned(k)) { _width[i] = k; break; }
                    _abs[i] = v;
                    Need(v, _width[i]);
                    return true;
                }
                if (red == null && a.IsCmp && a.Op is not (Op.Eq or Op.Ne) && (a.A == b && a.B == i.C || a.A == i.C && a.B == b) && CompareAs(a) is (<= 32, var sg) how)
                {
                    // Which one the comparison picks: "less" keeps the smaller one.
                    bool less = a.Op is Op.Slt or Op.Sle or Op.Ult or Op.Ule == (a.A == b);
                    _minmax[i] = (sg ? less ? Op.Slt : Op.Sgt : less ? Op.Ult : Op.Ugt, a.A!, a.B!);
                    _width[i] = how.Bits;
                    Need(a.A!, how.Bits);
                    Need(a.B!, how.Bits);
                    return true;
                }
                Need(b, w);
                Need(i.C!, w);
                return NeedMask(a);
            }
            case >= Op.Eq and <= Op.Uge:
            {
                var (cw, _) = CompareAs(i);
                _width[i] = cw;
                Need(a, cw);
                Need(b, cw);
                return true;
            }
            case >= Op.FEq and <= Op.FLe: _width[i] = TypeBits(a.Ty); Need(a, TypeBits(a.Ty)); Need(b, TypeBits(a.Ty)); return true;
            case Op.FToSI: _width[i] = 32; if (i.Ty != Ty.I32) return false; Need(a, TypeBits(a.Ty)); return true;
            case Op.FBits: _width[i] = type; Need(a, type); return true;
            default: return false;
        }

        // Where ways meet, the conditions decide.
        bool Phi(Inst p) => true;
    }

    private readonly Dictionary<Inst, Inst> _abs = [];

    /// <summary>Shifts whose lanes hold only the bits that somebody reads.</summary>
    private readonly HashSet<Inst> _inexact = [];

    /// <summary>The lanes in which a comparison is right, and whether as signed numbers.</summary>
    private (int Bits, bool Signed) CompareAs(Inst c)
    {
        Range x = RangeOf(c.A!), y = RangeOf(c.B!);
        int type = TypeBits(c.A!.Ty);
        bool unsigned = c.Op is >= Op.Ult and <= Op.Uge;
        // As unsigned numbers, negative ones are large: then only the whole type will do.
        if (unsigned && (x.Lo < 0 || y.Lo < 0)) return (type, false);
        foreach (int w in (ReadOnlySpan<int>)[8, 16, 32])
        {
            if (w >= type) break;
            if (x.FitsSigned(w) && y.FitsSigned(w)) return (w, true);
            if (x.FitsUnsigned(w) && y.FitsUnsigned(w)) return (w, false);
        }
        return (type, !unsigned);
    }

    /// <summary>(x + y + 1) >> 1 of unsigned bytes or 16-bit numbers.</summary>
    private (Inst X, Inst Y, int Bits)? Average(Inst i)
    {
        if (!i.B!.IsConst || i.B.Imm != 1 || i.A is not { Op: Op.Add, B: { IsConst: true, Imm: 1 }, A: { Op: Op.Add } s } || !Inside(i.A) || !Inside(s)) return null;
        Range x = RangeOf(s.A!), y = RangeOf(s.B!);
        int w = Math.Max(x.Fit, y.Fit);
        return x.Lo >= 0 && y.Lo >= 0 && w <= 16 ? (s.A!, s.B!, w) : null;
    }

    private static Inst Members(Reduction r, Inst add) => add.A == r.Phi || r.Nodes.Contains(add.A!) ? add.A! : add.B!;

    /// <summary>Whether a sum's addend is better summed up on its own.</summary>
    private bool IsSpecial(Reduction r, Inst add)
    {
        Inst m = Members(r, add), x = m == add.A ? add.B! : add.A!;
        // Only where it always counts: not between the arms of a select.
        if (_outer || r.Bits < 32 || !Always(add.Block) || Uniform(x) || !Unconditional(r, add)) return false;
        while (x.Op is Op.SExt or Op.ZExt && Inside(x)) x = x.A!;
        if (Lin(x) != null) return false;
        var s = new Special { Minus = add.Op == Op.Sub };
        if (RangeOf(x).FitsUnsigned(8) && !(x.IsCmp || x.IsFCmp))
        {
            s.Sad = true;
            (s.A, s.B) = Difference(x) is var (p, q) ? (p, q) : (x, null);
            Need(s.A, 8);
            if (s.B != null) Need(s.B, 8);
        }
        else if (r.Phi.Ty == Ty.I32 && x.Op == Op.Mul && RangeOf(x.A!).FitsSigned(16) && RangeOf(x.B!).FitsSigned(16) && !Uniform(x.A!) && Users(x).Count == 1)
        {
            (s.A, s.B) = (x.A!, x.B!);
            Need(s.A, 16);
            Need(s.B, 16);
        }
        else return false;
        r.Specials[add] = s;
        return true;
    }

    private static bool Unconditional(Reduction r, Inst add)
    {
        foreach (Inst n in r.Nodes) if (n.Op is Op.Select or Op.Phi) return false;
        return r.Nodes.Contains(add);
    }

    /// <summary>|p - q| of unsigned bytes, in the forms that abs takes.</summary>
    private (Inst P, Inst Q)? Difference(Inst x)
    {
        if (Absolute(x) is not { Op: Op.Sub } d || !Inside(d)) return null;
        return RangeOf(d.A!).FitsUnsigned(8) && RangeOf(d.B!).FitsUnsigned(8) ? (d.A!, d.B!) : null;
    }

    /// <summary>The v of v &lt; 0 ? -v : v.</summary>
    private Inst? Absolute(Inst x)
    {
        Inst? c = x.A, y = x.B, n = x.C;
        if (x.Op != Op.Select && !AsSelect(x, out c, out y, out n)) return null;
        if (c == null || y == null || n == null || !c.IsCmp || !c.B!.IsConst) return null;
        // v < 0, v < 1 (or v <= 0): negated when true. v > -1, v > 0: when false.
        Inst v = c.A!;
        bool negatedIfTrue = c.Op == Op.Slt && c.B.Imm is 0 or 1 || c.Op == Op.Sle && c.B.Imm is 0 or -1;
        bool negatedIfFalse = c.Op == Op.Sgt && c.B.Imm is 0 or -1 || c.Op == Op.Sge && c.B.Imm is 0 or 1;
        Inst neg = negatedIfTrue ? y : n, pos = negatedIfTrue ? n : y;
        if (!negatedIfTrue && !negatedIfFalse || pos != v) return null;
        bool isNeg = neg.Op == Op.Neg && neg.A == v || neg.Op == Op.Sub && v.Op == Op.Sub && neg.A == v.B && neg.B == v.A;
        return isNeg ? v : null;
    }
}
