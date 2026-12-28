using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>
/// Whole-program inlining, callees before callers. In parallel: the functions of one level of the call graph, which only call those
/// of lower levels. (Of the calls on a cycle those that a depth-first walk meets on its way back do not count.) What a function sees of
/// the others is what the levels below made of them, so the number of threads changes nothing.
/// </summary>
public sealed partial class Inliner(IReadOnlyList<Function> functions, IEnumerable<Var> vars, int level, bool forSize, int threads)
{
    private readonly Dictionary<Func, Function> _by = functions.ToDictionary(f => f.Source);
    private readonly Dictionary<Func, int> _refs = [];
    private const int Taken = 1 << 24;                      // its address, as so many calls
    private readonly HashSet<Func> _recursive = [];         // those on a cycle of calls
    // Of the function at hand, for each thread its own.
    private HashSet<Inst> _exposed = [];                    // calls of functions on a cycle that came with the body of one
    private HashSet<Inst> _again = [];                      // calls that came with the body of a function with several callers
    private int _size;
    private Stack<Block> _work = new();
    private bool _anyCold;

    public void Run()
    {
        Constants();
        _hot = Profile.Hot(functions);
        foreach (Function f in functions)
            foreach (Block b in f.Blocks)
                foreach (Inst i in b.Insts)
                    if (i.Fn != null) _refs[i.Fn] = _refs.GetValueOrDefault(i.Fn) + (i.Op == Op.Call ? 1 : Taken);
        foreach (List<Function> all in Levels())
        {
            Parallel.For(0, all.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, Fork, (k, _, mine) =>
            {
                mine.Into(all[k]);
                return mine;
            }, _ => { });
            foreach (Function f in all) (f.Source.Sum, f.NewSum) = (f.NewSum, null);
        }
    }

    private Inliner Fork()
    {
        var w = (Inliner)MemberwiseClone();
        (w._exposed, w._again, w._work) = ([], [], new());
        return w;
    }

    /// <summary>The functions by level: one more than the highest that they call.</summary>
    private List<List<Function>> Levels()
    {
        var levels = new List<List<Function>>();
        // Post-order over calls, and the cycles by Tarjan: what a function reaches that is still open.
        var low = new Dictionary<Func, (int Low, int Index)>();
        var seen = new HashSet<Func>();
        var open = new Stack<Function>();
        var stack = new Stack<(Function F, List<Func> Callees, int Next)>();
        foreach (Function root in functions)
        {
            if (seen.Contains(root.Source)) continue;
            Open(root);
            while (stack.TryPop(out var t))
            {
                if (t.Next < t.Callees.Count)
                {
                    stack.Push((t.F, t.Callees, t.Next + 1));
                    Func c = t.Callees[t.Next];
                    if (!seen.Contains(c) && _by.TryGetValue(c, out Function? g)) Open(g);
                    continue;
                }
                Func at = t.F.Source;
                var (reach, index) = low[at];
                int high = 1;
                foreach (Func c in t.Callees)
                    if (c == at) _recursive.Add(at);
                    else if (_by.TryGetValue(c, out Function? g))
                    {
                        if (low.TryGetValue(c, out var l)) reach = Math.Min(reach, l.Low);
                        high = Math.Max(high, g.Level + 1);       // (0 when it is on the stack: it comes later.)
                    }
                low[at] = (reach, index);
                t.F.Level = high;
                while (levels.Count < high) levels.Add([]);
                levels[high - 1].Add(t.F);
                if (reach < index) { _recursive.Add(at); continue; }
                while (open.Pop() is var f)
                {
                    low.Remove(f.Source);
                    if (f == t.F) break;
                    _recursive.Add(f.Source);
                }
            }
        }
        return levels;

        void Open(Function f)
        {
            seen.Add(f.Source);
            low[f.Source] = (seen.Count, seen.Count);
            f.Level = 0;
            open.Push(f);
            stack.Push((f, Callees(f), 0));
        }
    }

    /// <summary>Whether a function is as it will be when this one is done.</summary>
    private static bool Done(Function g, Function forThis) => g.Level < forThis.Level;

    private const int Large = 6000;
    private const int ColdLimit = 14, Tiny = 20, HotLimit = 200;
    private long _hot;                                      // see Profile

    /// <summary>Unmarks the blocks that end the program, or leave the function by an exception.</summary>
    private void Cold(Function f)
    {
        foreach (Block b in f.Blocks) if (b.Mark = b.Term.Op == Op.Ret) _work.Push(b);
        while (_work.TryPop(out Block? b)) foreach (Block p in b.Preds) if (!p.Mark) { p.Mark = true; _work.Push(p); }
        _anyCold = f.Entry.Mark;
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

    private bool Wanted(Function caller, Inst call)
    {
        Func callee = call.Fn!;
        if (callee == caller.Source || callee.NoInline || !_by.TryGetValue(callee, out Function? g) || !Done(g, caller)) return false;
        if (g.NoPromote || g.HasLabels || g.Blocks.Count > 200 || _exposed.Contains(call)) return false;
        if (callee.AlwaysInline) return true;
        // The length of what the caller was given is often known where the caller goes.
        if (callee is { Runtime: true, Name: "strlen" } && call.Args![0].Op == Op.Arg && caller.Source is { Runtime: false, Inline: true } && _refs.GetValueOrDefault(caller.Source) is > 0 and < Taken) return false;
        int n = g.Size;
        bool once = _refs.GetValueOrDefault(callee) == 1 && !_again.Contains(call);
        // (But not what would keep a small function from its many callers: that is the slow way of one with a fast one.)
        if (once && n <= 300 && !(!forSize && n > ColdLimit && _refs.GetValueOrDefault(caller.Source) is > 1 and < Taken && _size <= Limit(caller.Source) && _size + n > Limit(caller.Source))) return true;
        long ran = caller.Profiled ? call.Block.Count : -1;
        if (ran == 0) return n <= ColdLimit;
        if (forSize) return n <= 8 + (once ? 300 : call.Args!.Length);
        if (_anyCold && !call.Block.Mark && call.Block.LoopDepth == 0) return n <= ColdLimit;
        if (ran >= _hot && n <= HotLimit) return true;
        int limit = Limit(callee);
        // The runtime was written with its calls in mind.
        if (!caller.Source.Runtime || !callee.Runtime)
        {
            if (callee.Runtime && _size <= 60 && (!_anyCold || call.Block.Mark)) limit += 8;       // its fast ways, such as those of free()
            if (call.Block.LoopDepth > 0) limit += limit / 2;
            foreach (Inst a in call.Args!) if (a.Op is Op.Const or Op.FuncAddr) limit += 6;
        }
        return n <= limit;
    }

    private int Limit(Func f) => level >= 3 ? 60 : f.Inline ? 45 : 25;

    /// <summary>A call through a cast function pointer can have another signature than the function: it stays a call.</summary>
    private static bool Matches(Inst c, Function g)
    {
        if ((c.Ty != g.Ret && c.Ty != Ty.None) || c.Args!.Length != g.Params.Length) return false;
        for (int k = 0; k < g.Params.Length; k++) if (c.Args[k].Ty != g.Params[k]) return false;
        return true;
    }

    private void Into(Function f)
    {
        bool any = false;
        int size = _size = Size(f);
        f.Dominators();
        for (int round = 0; round < 3; round++)
        {
            var sites = new List<Inst>();
            Cold(f);
            foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) if (i.Op == Op.Call && i.Fn != null && Wanted(f, i) && Matches(i, _by[i.Fn])) sites.Add(i);
            bool some = false;
            // The smallest first, as there may not be room for all.
            foreach (Inst c in sites.OrderBy(c => _by[c.Fn!].Size))
            {
                Function g = _by[c.Fn!];
                if (size > Large && (size > 4 * Large || g.Size > Tiny)) continue;       // (Those hardly longer than their calls.)
                size += g.Size;
                Expand(f, c, g, this, _recursive.Contains(c.Fn!));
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
        _again.Clear();
        if (any) Optimizer.Clean(f);
        if (!forSize) { Itself(f); Guards(f); }
        f.Rebuild();
        f.Dominators();
        f.NewSum = Summaries.Of(f);
        f.Size = Size(f);
        Number(f);
    }

    /// <summary>For <see cref="Expand"/>, which several threads do with one function: there it is only read.</summary>
    private static void Number(Function g)
    {
        for (int n = 0; n < g.Blocks.Count; n++) g.Blocks[n].Order = n;
        g.Count = 0;
        foreach (Block b in g.Blocks) foreach (Inst i in b.Insts) i.Num = g.Count++;
    }

    private static void Expand(Function f, Inst call, Function g, Inliner? marks = null, bool cycle = false)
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
        for (int n = 0; n < blocks.Length; n++)
        {
            blocks[n] = f.NewBlock();
            if (scale >= 0 && g.Blocks[n].Count >= 0) blocks[n].Count = (long)Math.Min(g.Blocks[n].Count * scale, long.MaxValue / 64);
        }
        var map = new Inst[g.Count];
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
                if (marks == null || c.Op != Op.Call || c.Fn == null) continue;
                if (cycle && marks._recursive.Contains(c.Fn)) marks._exposed.Add(c);
                if (marks._refs.GetValueOrDefault(g.Source) != 1 || marks._again.Contains(call)) marks._again.Add(c);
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
