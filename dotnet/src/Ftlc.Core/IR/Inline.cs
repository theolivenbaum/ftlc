using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>Whole-program inlining, callees before callers.</summary>
public sealed partial class Inliner(IReadOnlyList<Function> functions, IEnumerable<Var> vars, int level, bool forSize)
{
    private readonly Dictionary<Func, Function> _by = functions.ToDictionary(f => f.Source);
    private readonly Dictionary<Func, int> _refs = [];
    private readonly Dictionary<Func, int> _size = [];
    private const int Taken = 1 << 24;                      // its address, as so many calls
    private readonly HashSet<Func> _recursive = [];         // those on a cycle of calls
    private readonly HashSet<Inst> _exposed = [];           // calls of such functions that came with the body of one

    public void Run()
    {
        Constants();
        _hot = Profile.Hot(functions);
        foreach (Function f in functions)
            foreach (Block b in f.Blocks)
                foreach (Inst i in b.Insts)
                    if (i.Fn != null) _refs[i.Fn] = _refs.GetValueOrDefault(i.Fn) + (i.Op == Op.Call ? 1 : Taken);
        // Post-order over calls; a function on the stack is part of a cycle and is not inlined into itself.
        var state = new Dictionary<Func, int>();
        // The cycles, by Tarjan: what a function reaches that is still open.
        var low = new Dictionary<Func, (int Low, int Index)>();
        var open = new Stack<Func>();
        foreach (Function root in functions)
        {
            if (state.ContainsKey(root.Source)) continue;
            var stack = new Stack<(Function F, List<Func> Callees, int Next)>();
            Open(root.Source);
            stack.Push((root, Callees(root), 0));
            while (stack.TryPop(out var t))
            {
                if (t.Next < t.Callees.Count)
                {
                    stack.Push((t.F, t.Callees, t.Next + 1));
                    Func c = t.Callees[t.Next];
                    if (!state.ContainsKey(c) && _by.TryGetValue(c, out Function? g))
                    {
                        Open(c);
                        stack.Push((g, Callees(g), 0));
                    }
                    continue;
                }
                Func at = t.F.Source;
                var (reach, index) = low[at];
                foreach (Func c in t.Callees)
                    if (c == at) _recursive.Add(at);
                    else if (low.TryGetValue(c, out var l)) reach = Math.Min(reach, l.Low);
                low[at] = (reach, index);
                if (reach < index) _recursive.Add(at);
                else while (open.Pop() is var c)
                {
                    low.Remove(c);
                    if (c == at) break;
                    _recursive.Add(at);
                }
                Into(t.F, state);
                state[t.F.Source] = 2;
            }
        }

        void Open(Func f)
        {
            state[f] = 1;
            low[f] = (state.Count, state.Count);
            open.Push(f);
        }
    }

    private const int ColdLimit = 8, HotLimit = 200;
    private long _hot;                                      // see Profile
    private readonly HashSet<Block> _cold = [];             // of the function at hand: those that end the program, or leave it by an exception

    private void Cold(Function f)
    {
        _cold.Clear();
        var warm = new HashSet<Block>();
        var work = new Stack<Block>();
        foreach (Block b in f.Blocks) if (b.Term.Op == Op.Ret) { warm.Add(b); work.Push(b); }
        while (work.TryPop(out Block? b)) foreach (Block p in b.Preds) if (warm.Add(p)) work.Push(p);
        if (warm.Contains(f.Entry)) foreach (Block b in f.Blocks) if (!warm.Contains(b)) _cold.Add(b);
    }

    private static List<Func> Callees(Function f)
    {
        var l = new List<Func>();
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) if (i.Op == Op.Call && i.Fn != null && !l.Contains(i.Fn)) l.Add(i.Fn);
        return l;
    }

    private static int Size(Function f)
    {
        int n = 0;
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) if (i.Op is not (Op.Const or Op.FConst or Op.Arg or Op.Br or Op.Phi or Op.GlobalAddr or Op.Alloca)) n++;
        return n;
    }

    private bool Wanted(Function caller, Inst call, Dictionary<Func, int> state)
    {
        Func callee = call.Fn!;
        if (callee == caller.Source || callee.NoInline || state.GetValueOrDefault(callee) != 2 || !_by.TryGetValue(callee, out Function? g)) return false;
        if (g.NoPromote || g.HasLabels || g.Blocks.Count > 200 || _exposed.Contains(call)) return false;
        if (callee.AlwaysInline) return true;
        // The length of what the caller was given is often known where the caller goes.
        if (callee is { Runtime: true, Name: "strlen" } && call.Args![0].Op == Op.Arg && caller.Source is { Runtime: false, Inline: true } && _refs.GetValueOrDefault(caller.Source) is > 0 and < Taken) return false;
        int n = _size[callee];
        if (_refs.GetValueOrDefault(callee) == 1 && n <= 300) return true;
        long ran = caller.Profiled ? call.Block.Count : -1;
        if (ran == 0) return n <= ColdLimit;
        if (forSize) return n <= 8 + (_refs.GetValueOrDefault(callee) == 1 ? 300 : call.Args!.Length);
        if (_cold.Contains(call.Block) && call.Block.LoopDepth == 0) return n <= ColdLimit;
        if (ran >= _hot && n <= HotLimit) return true;
        int limit = level >= 3 ? 60 : callee.Inline ? 45 : 25;
        // The runtime was written with its calls in mind.
        if (!caller.Source.Runtime || !callee.Runtime)
        {
            if (call.Block.LoopDepth > 0) limit += limit / 2;
            foreach (Inst a in call.Args!) if (a.Op is Op.Const or Op.FuncAddr) limit += 6;
        }
        return n <= limit;
    }

    /// <summary>A call through a cast function pointer can have another signature than the function: it stays a call.</summary>
    private static bool Matches(Inst c, Function g)
    {
        if ((c.Ty != g.Ret && c.Ty != Ty.None) || c.Args!.Length != g.Params.Length) return false;
        for (int k = 0; k < g.Params.Length; k++) if (c.Args[k].Ty != g.Params[k]) return false;
        return true;
    }

    private void Into(Function f, Dictionary<Func, int> state)
    {
        bool any = false;
        int size = Size(f);
        f.Dominators();
        for (int round = 0; round < 3; round++)
        {
            var sites = new List<Inst>();
            Cold(f);
            foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) if (i.Op == Op.Call && i.Fn != null && Wanted(f, i, state) && Matches(i, _by[i.Fn])) sites.Add(i);
            bool some = false;
            foreach (Inst c in sites)
            {
                if (size > 6000) break;
                size += _size[c.Fn!];
                Expand(f, c, _by[c.Fn!], _recursive.Contains(c.Fn!) ? this : null);
                some = true;
            }
            if (!some) break;
            any = true;
            f.ResolveAll();
            Calls.Run(f);
            f.Rebuild();
            f.Dominators();
        }
        _exposed.Clear();
        if (any) Optimizer.Clean(f);
        if (!forSize) { Itself(f); Guards(f); }
        f.Rebuild();
        f.Dominators();
        Summaries.Of(f);
        _size[f.Source] = Size(f);
    }

    private static void Expand(Function f, Inst call, Function g, Inliner? marks = null)
    {
        f.Facts?.Inlined.Add((g.Name, call.Pos));
        Block at = call.Block;
        int k = at.Insts.IndexOf(call);
        Block cont = f.NewBlock();
        cont.Count = at.Count;
        double scale = f.Profiled && g.Profiled && at.Count >= 0 && g.Entry.Count > 0 ? (double)at.Count / g.Entry.Count : -1;
        for (int n = k + 1; n < at.Insts.Count; n++) cont.Add(at.Insts[n]);
        at.Insts.RemoveRange(k, at.Insts.Count - k);
        foreach (Block s in cont.Succs)
            for (int n = 0; n < s.Preds.Count; n++) if (s.Preds[n] == at) s.Preds[n] = cont;
        // By number: its blocks, its instructions.
        var blocks = new Block[g.Blocks.Count];
        for (int n = 0; n < blocks.Length; n++) { g.Blocks[n].Order = n; blocks[n] = f.NewBlock(); if (scale >= 0 && g.Blocks[n].Count >= 0) blocks[n].Count = (long)Math.Min(g.Blocks[n].Count * scale, long.MaxValue / 64); }
        int count = 0;
        foreach (Block b in g.Blocks) foreach (Inst i in b.Insts) i.Num = count++;
        var map = new Inst[count];
        var rets = new List<(Block B, Inst? V)>();
        List<Inst>? allocas = null;
        foreach (Block b in g.Blocks)
        {
            Block to = blocks[b.Order];
            to.Preds.EnsureCapacity(b.Preds.Count);
            foreach (Block p in b.Preds) to.Preds.Add(blocks[p.Order]);
            to.Insts.EnsureCapacity(b.Insts.Count);
            foreach (Inst i in b.Insts)
            {
                if (i.Op == Op.Arg) { map[i.Num] = call.Args![(int)i.Imm]; continue; }
                Inst c = i.Clone();
                map[i.Num] = c;
                if (i.Op == Op.Alloca)
                {
                    c.Block = f.Entry;
                    (allocas ??= []).Add(c);
                    continue;
                }
                if (i.Op == Op.Ret)
                {
                    rets.Add((to, i.A));
                    (c.Op, c.A, c.Targets) = (Op.Br, null, [cont]);
                }
                else if (c.Targets != null) for (int n = 0; n < c.Targets.Length; n++) c.Targets[n] = blocks[c.Targets[n].Order];
                to.Add(c);
                // One level of a recursion only.
                if (marks != null && c.Op == Op.Call && c.Fn != null && marks._recursive.Contains(c.Fn)) marks._exposed.Add(c);
            }
        }
        foreach (Block to in blocks) foreach (Inst c in to.Insts)
        {
            if (c.A != null) c.A = map[c.A.Num];
            if (c.B != null) c.B = map[c.B.Num];
            if (c.C != null) c.C = map[c.C.Num];
            if (c.Args != null) for (int n = 0; n < c.Args.Length; n++) c.Args[n] = map[c.Args[n].Num];
        }
        if (allocas != null) { allocas.Reverse(); f.Entry.Insts.InsertRange(0, allocas); }
        at.Add(new Inst(Op.Br, Ty.None) { Targets = [blocks[g.Entry.Order]] });
        blocks[g.Entry.Order].Preds = [at];
        cont.Preds = [.. rets.Select(r => r.B)];
        if (call.Ty != Ty.None)
        {
            Inst v;
            if (rets.Count == 0)
            {
                v = new Inst(call.Ty is Ty.F32 or Ty.F64 ? Op.FConst : Op.Const, call.Ty);
                v.Block = f.Entry;
                f.Entry.Insts.Insert(0, v);
            }
            else
            {
                v = new Inst(Op.Phi, call.Ty) { Block = cont, Args = [.. rets.Select(r => map[r.V!.Num])] };
                cont.Insts.Insert(0, v);
            }
            call.Fwd = v;
        }
        if (at.Insts.Count == 0) throw new InvalidOperationException("empty block");
    }
}
