using System.Numerics;

namespace Ftlc.IR;

/// <summary>Addresses in loops, as sums of terms: what changes least is added first, so that it leaves the loop, and the part
/// that changes stays in the form of an operand. Multiples of a counter that no operand can express become counters.</summary>
public sealed class Addresses
{
    private readonly record struct Term(Inst V, long K, int Depth);

    private readonly List<Term> _terms = [];
    private readonly Dictionary<(Inst, long), Inst> _multiples = [];
    private readonly List<(Inst? After, Inst New)> _later = [];
    private long _const;
    private Block _b = null!;
    private List<Inst> _out = null!;

    public static bool Run(Function f)
    {
        LoopPasses.Preheaders(f);
        return f.Loops.Count > 0 && new Addresses().Go(f);
    }

    private bool Go(Function f)
    {
        bool any = false;
        foreach (Block b in f.Blocks)
        {
            if (b.Loop == null) continue;
            _b = b;
            _out = new List<Inst>(b.Insts.Count + 8);
            foreach (Inst i in b.Insts)
            {
                i.ResolveOps();
                if (i.Op is Op.Load or Op.Store && i.A!.Op == Op.Add) any |= Rebuild(i);
                _out.Add(i);
            }
            b.Insts = _out;
        }
        foreach (var (after, i) in _later) i.Block.Insts.Insert(after == null ? 0 : i.Block.Insts.IndexOf(after) + 1, i);
        return any;
    }

    /// <summary>The loop depth, seen from the current block, at which a value changes.</summary>
    private int DepthOf(Inst v)
    {
        if (v.Op is Op.GlobalAddr or Op.Alloca or Op.Const) return 0;
        Loop? l = _b.Loop;
        while (l != null && !l.Has(v.Block)) l = l.Outer;
        return l?.Depth ?? 0;
    }

    private bool Collect(Inst v, long k, int depth)
    {
        if (v.IsConst) { _const += v.Imm * k; return true; }
        if (depth < 8)
            switch (v.Op)
            {
                case Op.Add: return Collect(v.A!, k, depth + 1) && Collect(v.B!, k, depth + 1);
                case Op.Sub: return Collect(v.A!, k, depth + 1) && Collect(v.B!, -k, depth + 1);
                case Op.Shl when v.B!.IsConst && v.B.Imm is >= 0 and < 32: return Collect(v.A!, k << (int)v.B.Imm, depth + 1);
                case Op.Mul when v.B!.IsConst: return Collect(v.A!, k * v.B.Imm, depth + 1);
            }
        for (int n = 0; n < _terms.Count; n++)
            if (_terms[n].V == v) { _terms[n] = _terms[n] with { K = _terms[n].K + k }; return true; }
        if (_terms.Count == 8) return false;
        _terms.Add(new Term(v, k, DepthOf(v)));
        return true;
    }

    private static bool Scale(long k) => k is 1 or 2 or 4 or 8;

    private bool Rebuild(Inst i)
    {
        _terms.Clear();
        _const = 0;
        if (!Collect(i.A!, 1, 0)) return false;
        long imm = i.Imm + _const;
        if (imm is < int.MinValue / 2 or > int.MaxValue / 2) return false;
        _terms.RemoveAll(t => t.K == 0);
        if (_terms.Count == 0) return false;
        int depth = _b.Loop!.Depth;
        // Multiples of a counter of this loop, or of one around it, are counters themselves.
        for (int n = 0; n < _terms.Count; n++)
            if (_terms[n] is { Depth: > 0 } t && !Scale(t.K) && Multiple(t) is { } m) _terms[n] = new Term(m, 1, t.Depth);
        if (_terms.Count < 2 && _terms[0].K == 1) { (i.A, i.Imm) = (_terms[0].V, imm); return true; }
        // Shallow terms first; in the innermost loop one with a scale last.
        Term? last = null;
        for (int n = _terms.Count - 1; n >= 0; n--)
            if (_terms[n].Depth == depth && Scale(_terms[n].K) && (last == null || _terms[n].K > last.Value.K)) last = _terms[n];
        Term? symbol = null;
        foreach (Term t in _terms) if (t.V.Op == Op.GlobalAddr && t.K == 1) symbol = t;
        if (last is { } x) _terms.Remove(x);
        if (symbol is { } y && _terms.Count > 1) _terms.Remove(y); else symbol = null;
        Inst? sum = null;
        for (int d = 0; d <= depth; d++)
            foreach (Term t in _terms)
            {
                if (t.Depth != d) continue;
                if (t.K < 0 && sum != null) sum = Put(Op.Sub, sum, Times(t.V, -t.K));
                else sum = sum == null ? Times(t.V, t.K) : Put(Op.Add, sum, Times(t.V, t.K));
            }
        if (symbol is { } g) sum = Put(Op.Add, sum!, g.V);
        if (last is { } z) sum = sum == null ? Times(z.V, z.K) : Put(Op.Add, sum, Times(z.V, z.K));
        (i.A, i.Imm) = (sum, imm);
        return true;
    }

    private Inst Times(Inst v, long k)
    {
        if (k == 1) return v;
        return BitOperations.IsPow2(k) ? Put(Op.Shl, v, Constant(Ty.I32, BitOperations.Log2((ulong)k))) : Put(Op.Mul, v, Constant(Ty.I64, k));
    }

    private Inst Constant(Ty t, long v)
    {
        var i = new Inst(Op.Const, t) { Imm = v, Block = _b };
        _out.Add(i);
        return i;
    }

    private Inst Put(Op op, Inst a, Inst b)
    {
        var i = new Inst(op, Ty.I64) { A = a, B = b, Block = _b };
        _out.Add(i);
        return i;
    }

    /// <summary>A counter that runs along with another one, as a multiple of it.</summary>
    private Inst? Multiple(Term t)
    {
        if (_multiples.TryGetValue((t.V, t.K), out Inst? have)) return have;
        Inst p = t.V;
        if (p.Op != Op.Phi || p.Block.Loop is not { } l || l.Head != p.Block || l.Preheader is not { } pre || l.Latches.Count != 1 || p.Args!.Length != 2) return null;
        int back = l.Head.Preds.IndexOf(l.Latches[0]);
        Inst v = p.Args[back], start = p.Args[1 - back];
        if (v is not { Op: Op.Add, B: { IsConst: true } step } || v.A != p) return null;
        var q = new Inst(Op.Phi, Ty.I64) { Block = p.Block, Args = new Inst[2] };
        Inst At(Block b, Inst i) { i.Block = b; b.Insts.Insert(b.Insts.Count - 1, i); return i; }
        q.Args[1 - back] = start.IsConst ? At(pre, new Inst(Op.Const, Ty.I64) { Imm = start.Imm * t.K })
            : At(pre, new Inst(Op.Mul, Ty.I64) { A = start, B = At(pre, new Inst(Op.Const, Ty.I64) { Imm = t.K }) });
        // They go next to the other one's when the walk is over.
        var add = new Inst(Op.Add, Ty.I64) { A = q, B = At(pre, new Inst(Op.Const, Ty.I64) { Imm = step.Imm * t.K }), Block = v.Block };
        q.Args[back] = add;
        _later.Add((v, add));
        _later.Add((null, q));
        return _multiples[(t.V, t.K)] = q;
    }
}
