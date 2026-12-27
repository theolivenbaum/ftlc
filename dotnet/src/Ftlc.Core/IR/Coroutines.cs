using System.Runtime.InteropServices;
using Ftlc.Support;

namespace Ftlc.IR;

/// <summary>Cuts the actors of coroutines at their suspensions: there the function returns, and a switch at its start goes
/// on after the last one. What lives through a suspension moves to the frame, behind what the front end put there.</summary>
public sealed class Coroutines
{
    // Offsets in struct __ftl_coro, coroutine.hpp.
    public static int StateAt => 2 * Ftlc.Target.Current.PtrSize;
    public static int CmdAt => StateAt + 6;
    public static int BegunAt => StateAt + 7;
    private const int FrameAlign = 16, MaxRecipe = 32;

    private readonly Function _f;
    private readonly bool _optimize;
    private long _size;
    private readonly Inst _frame;
    private readonly Block _dispatch;
    private readonly List<(Block Before, Block After, Inst Code)> _cuts = [];

    /// <summary>All of a program's, before any other pass.</summary>
    public static void Split(List<Function> fs, int level)
    {
        Dictionary<Front.Func, Function>? actors = null;
        foreach (Function f in fs) if (f.Source.X is { Actor: true }) (actors ??= []).Add(f.Source, f);
        if (actors == null) return;
        foreach (Function f in fs)
            foreach (Block b in f.Blocks)
                foreach (Inst i in b.Insts)
                    if (i is { Op: Op.Call, Fn.X.Actor: true, Ty: Ty.I64 } && actors.Remove(i.Fn, out Function? actor))
                    {
                        long size = new Coroutines(actor, i.Args![0].Imm, level > 0).Run();
                        (i.Op, i.Fn, i.Args, i.Imm) = (Op.Const, null, null, size);
                    }
        if (actors.Count > 0) throw new InvalidOperationException("a coroutine without its first part");
    }

    private Coroutines(Function f, long size, bool optimize)
    {
        (_f, _size, _optimize) = (f, size, optimize);
        f.Pos = f.Source.Pos;
        Block entry = f.Entry;
        _frame = entry.Insts.First(i => i.Op == Op.Arg);
        // What must hold after every way in goes to a block before the first.
        _dispatch = new Block { Id = f.NextBlock++, Of = entry.Of };
        foreach (Inst i in entry.Insts) if (i.Op is Op.Arg or Op.Alloca) { i.Block = _dispatch; _dispatch.Insts.Add(i); }
        entry.Insts.RemoveAll(i => i.Op is Op.Arg or Op.Alloca);
        f.Blocks.Insert(0, _dispatch);
    }

    private long Run()
    {
        ForwardFrame();
        Cut();
        Dispatch();
        bool[] cyclic = _optimize ? Cyclic() : [];
        PlaceLocals(cyclic);
        SpillValues();
        DescribeFrame();
        if (Verifier.Enabled) Verifier.Check(_f, "splitting a coroutine");
        return Up(_size, FrameAlign);
    }

    private static long Up(long n, long a) => (n + a - 1) / a * a;

    private long Slot(long size, long align)
    {
        _size = Up(_size, Math.Clamp(align, 1, FrameAlign));
        long at = _size;
        _size += size;
        return at;
    }

    // ---- operands by number ----

    private static int Count(Inst i) => 3 + (i.Args?.Length ?? 0);
    private static Inst? Get(Inst i, int k) => k switch { 0 => i.A, 1 => i.B, 2 => i.C, _ => i.Args![k - 3] };
    private static void Set(Inst i, int k, Inst v) { if (k == 0) i.A = v; else if (k == 1) i.B = v; else if (k == 2) i.C = v; else i.Args![k - 3] = v; }

    /// <summary>The actor's parameter, which is stored once, is itself.</summary>
    private void ForwardFrame()
    {
        Inst? home = null, store = null;
        foreach (Block b in _f.Blocks) foreach (Inst i in b.Insts) if (i.Op == Op.Store && i.B == _frame) { home = i.A; store = i; }
        if (home?.Op != Op.Alloca) return;
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                for (int k = 0; k < Count(i); k++) if (Get(i, k) == home && i != store && !(i is { Op: Op.Load, Imm: 0, Ty: Ty.I64 } && k == 0)) return;
        foreach (Block b in _f.Blocks) foreach (Inst i in b.Insts) if (i.Op == Op.Load && i.A == home) i.Fwd = _frame;
        _f.ResolveAll();
        foreach (Block b in _f.Blocks) b.Insts.RemoveAll(i => i.Fwd != null || i == store || i == home);
    }

    /// <summary>A block ends at each suspension; the next begins after it.</summary>
    private void Cut()
    {
        for (int n = 0; n < _f.Blocks.Count; n++)
        {
            Block b = _f.Blocks[n];
            int k = b.Insts.FindIndex(i => i.Op == Op.Call && i.Fn == _f.Source);
            if (k < 0) continue;
            var after = new Block { Id = _f.NextBlock++, Of = b.Of };
            after.Insts.AddRange(CollectionsMarshal.AsSpan(b.Insts)[(k + 1)..]);
            foreach (Inst i in after.Insts) i.Block = after;
            _f.Blocks.Insert(n + 1, after);
            Inst code = b.Insts[k].Args![0];
            b.Insts.RemoveRange(k, b.Insts.Count - k);
            // Phis after it see the new block instead.
            foreach (Block s in after.Succs) for (int j = 0; j < s.Preds.Count; j++) if (s.Preds[j] == b) s.Preds[j] = after;
            _cuts.Add((b, after, code));
        }
    }

    private void Dispatch()
    {
        var at = new List<Inst>();
        Block to = _dispatch;
        Inst Add(Inst i) => to.Add(i);
        for (int k = 0; k < _cuts.Count; k++)
        {
            to = _cuts[k].Before;
            Inst state = Add(new Inst(Op.Const, Ty.I32) { Imm = k + 1 });
            Add(new Inst(Op.Store, Ty.None) { A = _frame, B = state, Imm = StateAt, Mem = Mem.I32 });
            Add(new Inst(Op.Ret, Ty.None) { A = _cuts[k].Code });
        }
        to = _dispatch;
        Block entry = _f.Blocks[1];
        if (_cuts.Count == 0) { Add(new Inst(Op.Br, Ty.None) { Targets = [entry] }); }
        else
        {
            Inst s = Add(new Inst(Op.Load, Ty.I32) { A = _frame, Imm = StateAt, Mem = Mem.I32 });
            Add(new Inst(Op.Switch, Ty.None) { A = s, Targets = [entry, .. _cuts.Select(c => c.After)], Cases = [.. Enumerable.Range(0, 2 * _cuts.Count).Select(k => (long)(k / 2 + 1))], Signed = true });
        }
        _f.Rebuild();
        // Suspensions that nothing reaches are gone.
        _cuts.RemoveAll(c => c.Before.Order < 0);
        if (_dispatch.Term.Op != Op.Switch || _dispatch.Term.Targets!.Length == _cuts.Count + 1) return;
        var live = _cuts.ToHashSet();
        Inst sw = _dispatch.Term;
        sw.Targets = [entry, .. _cuts.Select(c => c.After)];
        sw.Cases = [.. _cuts.SelectMany(c => { long n = c.Before.Insts[^2].B!.Imm; return new[] { n, n }; })];
        _f.Rebuild();
        // Dropping one may leave others behind.
        int count = _cuts.Count;
        _cuts.RemoveAll(c => c.Before.Order < 0);
        if (_cuts.Count != count) Redispatch(entry);
    }

    private void Redispatch(Block entry)
    {
        for (int count = -1; count != _cuts.Count;)
        {
            count = _cuts.Count;
            Inst sw = _dispatch.Term;
            sw.Targets = [entry, .. _cuts.Select(c => c.After)];
            sw.Cases = [.. _cuts.SelectMany(c => { long n = c.Before.Insts[^2].B!.Imm; return new[] { n, n }; })];
            _f.Rebuild();
            _cuts.RemoveAll(c => c.Before.Order < 0);
        }
    }

    /// <summary>The blocks in loops that go round without a suspension.</summary>
    private bool[] Cyclic()
    {
        int n = _f.Blocks.Count, clock = 0;
        var cyclic = new bool[n];
        var order = new int[n];
        var low = new int[n];
        var on = new bool[n];
        var open = new List<int>();
        var walk = new Stack<(int B, int Next)>();
        Array.Fill(order, -1);
        for (int root = 0; root < n; root++)
        {
            if (order[root] >= 0) continue;
            walk.Push((root, 0));
            while (walk.TryPop(out var at))
            {
                var (b, next) = at;
                if (next == 0) { order[b] = low[b] = clock++; open.Add(b); on[b] = true; }
                ReadOnlySpan<Block> succs = _f.Blocks[b].Succs;
                if (next > 0 && on[succs[next - 1].Order]) low[b] = Math.Min(low[b], low[succs[next - 1].Order]);
                bool deeper = false;
                for (; next < succs.Length; next++)
                {
                    int t = succs[next].Order;
                    if (t == b) cyclic[b] = true;
                    if (order[t] < 0) { walk.Push((b, next + 1)); walk.Push((t, 0)); deeper = true; break; }
                    if (on[t]) low[b] = Math.Min(low[b], order[t]);
                }
                if (deeper || low[b] != order[b]) continue;
                int from = open.LastIndexOf(b);
                for (int k = from; k < open.Count; k++) { on[open[k]] = false; if (open.Count - from > 1) cyclic[open[k]] = true; }
                open.RemoveRange(from, open.Count - from);
            }
        }
        return cyclic;
    }

    private sealed class Local
    {
        public required Inst Slot;
        public bool Plain = true;                       // only loaded and stored, always as one scalar
        public bool Reaches, Loops, InFrame;
        public Inst? Access;
        public HashSet<int> Reads = [], Writes = [];    // blocks that read it before they write it; that write it
        public List<int> Through = [];                  // the suspensions that it lives through
        public long At = -1;
    }

    private void PlaceLocals(bool[] cyclic)
    {
        var locals = new Dictionary<Inst, Local>();
        foreach (Inst i in _dispatch.Insts) if (i.Op == Op.Alloca) locals.Add(i, new Local { Slot = i });
        if (locals.Count == 0 || _cuts.Count == 0) return;
        int n = _f.Blocks.Count;
        // From where a suspension may still come.
        var resumedBy = new int[n];
        Array.Fill(resumedBy, -1);
        for (int k = 0; k < _cuts.Count; k++) resumedBy[_cuts[k].After.Order] = k;
        var reaches = new bool[n];
        var work = new Stack<Block>(_cuts.Select(c => c.Before));
        while (work.TryPop(out Block? b))
        {
            if (reaches[b.Order]) continue;
            reaches[b.Order] = true;
            foreach (Block p in b.Preds) if (p != _dispatch) work.Push(p);
            if (resumedBy[b.Order] is >= 0 and var k) work.Push(_cuts[k].Before);
        }
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                for (int k = 0; k < Count(i); k++)
                {
                    if (Get(i, k) is not { Op: Op.Alloca } a || !locals.TryGetValue(a, out Local? l)) continue;
                    bool load = i.Op == Op.Load && k == 0, store = i.Op == Op.Store && k == 0;
                    if (!(load || store) || i.Volatile || i.Imm != 0 || Passes.SizeOf(i.Mem) != a.Imm || l.Access != null && l.Access.Mem != i.Mem) l.Plain = false;
                    else
                    {
                        if (l.Access == null || (l.Access.Op == Op.Store && load)) l.Access = i;
                        if (load) { if (!l.Writes.Contains(b.Order)) l.Reads.Add(b.Order); }
                        else l.Writes.Add(b.Order);
                    }
                    l.Reaches |= reaches[b.Order];
                    if (_optimize) l.Loops |= cyclic[b.Order];
                }
        var seen = new int[n];
        int epoch = 0;
        foreach (Local l in locals.Values)
        {
            if (!l.Reaches) continue;
            if (!l.Plain) { l.InFrame = true; continue; }
            epoch++;
            foreach (int r in l.Reads) work.Push(_f.Blocks[r]);
            while (work.TryPop(out Block? b))
            {
                if (seen[b.Order] == epoch) continue;
                seen[b.Order] = epoch;
                if (resumedBy[b.Order] is >= 0 and var k)
                {
                    l.InFrame = true;
                    l.Through.Add(k);
                    Block s = _cuts[k].Before;
                    if (!l.Writes.Contains(s.Order)) work.Push(s);
                }
                foreach (Block p in b.Preds) if (p != _dispatch && !l.Writes.Contains(p.Order)) work.Push(p);
            }
        }
        foreach (Inst i in _dispatch.Insts)
        {
            if (i.Op != Op.Alloca || locals[i] is not { InFrame: true } l) continue;
            long natural = i.Imm >= 16 ? 16 : i.Imm >= 8 ? 8 : i.Imm >= 4 ? 4 : i.Imm >= 2 ? 2 : 1;
            l.At = Slot(i.Imm + Math.Max(i.Align - FrameAlign, 0), Math.Max(i.Align, natural));
            if (!l.Plain || !l.Loops || l.Access == null) continue;
            // Used in a loop: stays a local, and only suspensions save it.
            Inst x = l.Access;
            foreach (int k in l.Through)
            {
                var (before, after, _) = _cuts[k];
                Ty t = x.Op == Op.Load ? x.Ty : x.B!.Ty;
                int at = before.Insts.Count - 1;
                Inst v = Put(before, ref at, new Inst(Op.Load, t) { A = i, Mem = x.Mem, Signed = x.Signed });
                Put(before, ref at, new Inst(Op.Store, Ty.None) { A = _frame, B = v, Imm = l.At, Mem = x.Mem });
                at = 0;
                v = Put(after, ref at, new Inst(Op.Load, t) { A = _frame, Imm = l.At, Mem = x.Mem, Signed = x.Signed });
                Put(after, ref at, new Inst(Op.Store, Ty.None) { A = i, B = v, Mem = x.Mem });
            }
            l.InFrame = false;
        }
        foreach (Block b in _f.Blocks)
        {
            Dictionary<Inst, Inst>? made = null;
            for (int n1 = 0; n1 < b.Insts.Count; n1++)
            {
                Inst i = b.Insts[n1];
                for (int k = 0; k < Count(i); k++)
                {
                    if (Get(i, k) is not { Op: Op.Alloca } a || !locals.TryGetValue(a, out Local? l) || !l.InFrame) continue;
                    if (i.Op == Op.Phi)
                    {
                        Block p = b.Preds[k - 3];
                        int end = p.Insts.Count - 1;
                        Set(i, k, Address(p, ref end, l));
                        continue;
                    }
                    if (k == 0 && i.Op is Op.Load or Op.Store && a.Align <= FrameAlign) { i.A = _frame; i.Imm += l.At; continue; }
                    if (made == null || !made.TryGetValue(a, out Inst? at)) (made ??= [])[a] = at = Address(b, ref n1, l);
                    Set(i, k, at);
                }
            }
        }
        if (_f.DebugVars != null) foreach (Local l in locals.Values) if (l.InFrame) _inFrame[l.Slot] = l.At;
        _dispatch.Insts.RemoveAll(i => i.Op == Op.Alloca && locals[i].InFrame);
    }

    private readonly Dictionary<Inst, long> _inFrame = [];

    /// <summary>For a debugger: the frame's address stays in a variable of its own, from which it finds the others.</summary>
    private void DescribeFrame()
    {
        if (_f.DebugVars is not { } vars) return;
        var home = new Inst(Op.Alloca, Ty.I64) { Imm = 8, Align = 8 };
        for (int k = vars.Count - 1; k >= 0; k--)
        {
            var (v, slot, through) = vars[k];
            if (_inFrame.TryGetValue(slot, out long at) && through < 0 && slot.Align <= FrameAlign) vars[k] = (v, home, at);
            else if (!_dispatch.Insts.Contains(slot)) vars.RemoveAt(k);
        }
        foreach (var (v, at) in _f.Source.X!.InFrame ?? []) vars.Add((v, home, at));
        int from = _dispatch.Insts.FindIndex(i => i.Op is not (Op.Arg or Op.Alloca));
        Put(_dispatch, ref from, home);
        Put(_dispatch, ref from, new Inst(Op.Store, Ty.None) { A = home, B = _frame, Mem = Mem.I64 });
    }

    private static Inst Put(Block b, ref int at, Inst i)
    {
        i.Block = b;
        b.Insts.Insert(at++, i);
        return i;
    }

    private Inst Address(Block b, ref int at, Local l)
    {
        int align = l.Slot.Align;
        Inst r = Put(b, ref at, new Inst(Op.Add, Ty.I64) { A = _frame, B = Put(b, ref at, new Inst(Op.Const, Ty.I64) { Imm = l.At + (align > FrameAlign ? align - 1 : 0) }) });
        return align <= FrameAlign ? r : Put(b, ref at, new Inst(Op.And, Ty.I64) { A = r, B = Put(b, ref at, new Inst(Op.Const, Ty.I64) { Imm = -align }) });
    }

    /// <summary>Values that are computed before a suspension and used after it: computed again when that takes only the
    /// frame's address and constants, else kept in the frame.</summary>
    private void SpillValues()
    {
        var uses = new List<(Inst Value, Inst User, int K)>();
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                for (int k = 0; k < Count(i); k++)
                    if (Get(i, k) is { } v && v.Block != _dispatch && (i.Op == Op.Phi ? b.Preds[k - 3] : b) != v.Block) uses.Add((v, i, k));
        var after = new HashSet<Block>(_cuts.Select(c => c.After));
        var recipes = new Dictionary<Inst, int>();
        var slots = new Dictionary<Inst, long>();
        var seen = new HashSet<Block>();
        var work = new Stack<Block>();
        foreach (var (v, user, k) in uses)
        {
            Block at = user.Op == Op.Phi ? user.Block.Preds[k - 3] : user.Block;
            if (!Crosses(v.Block, at)) continue;
            int n = user.Op == Op.Phi ? at.Insts.Count - 1 : at.Insts.IndexOf(user);
            if (Recipe(v) <= MaxRecipe) { Set(user, k, Again(v, at, ref n)); continue; }
            Mem m = v.Ty switch { Ty.I32 => Mem.I32, Ty.I64 => Mem.I64, Ty.F32 => Mem.F32, Ty.F64 => Mem.F64, Ty.V128 => Mem.V128, _ => Mem.V256 };
            if (!slots.TryGetValue(v, out long slot))
            {
                int size = Passes.SizeOf(m), def = v.Block.Insts.IndexOf(v) + 1;
                slots[v] = slot = Slot(size, Math.Min(size, FrameAlign));
                while (def < v.Block.Insts.Count && v.Block.Insts[def].Op == Op.Phi) def++;
                Inst st = new(Op.Store, Ty.None) { A = _frame, B = v, Imm = slot, Mem = m };
                Put(v.Block, ref def, st);
                if (at == v.Block) n++;
            }
            Set(user, k, Put(at, ref n, new Inst(Op.Load, v.Ty) { A = _frame, Imm = slot, Mem = m }));
        }

        bool Crosses(Block def, Block from)
        {
            seen.Clear();
            work.Clear();
            work.Push(from);
            while (work.TryPop(out Block? b))
            {
                if (b == def || !seen.Add(b)) continue;
                if (after.Contains(b)) return true;
                foreach (Block p in b.Preds) work.Push(p);
            }
            return false;
        }
        int Recipe(Inst v)
        {
            if (v.Block == _dispatch) return 0;
            if (!v.IsPure) return MaxRecipe + 1;
            if (recipes.TryGetValue(v, out int n)) return n;
            n = 1;
            for (int k = 0; k < Count(v) && n <= MaxRecipe; k++) if (Get(v, k) is { } o) n += Recipe(o);
            return recipes[v] = Math.Min(n, MaxRecipe + 1);
        }
        Inst Again(Inst v, Block b, ref int n)
        {
            if (v.Block == _dispatch) return v;
            Inst c = v.Clone();
            for (int k = 0; k < Count(v); k++) if (Get(v, k) is { } o) Set(c, k, Again(o, b, ref n));
            return Put(b, ref n, c);
        }
    }
}
