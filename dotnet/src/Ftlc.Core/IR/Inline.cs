using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>Whole-program inlining, callees before callers.</summary>
public sealed class Inliner(IReadOnlyList<Function> functions, int level)
{
    private readonly Dictionary<Func, Function> _by = functions.ToDictionary(f => f.Source);
    private readonly Dictionary<Func, int> _refs = [];
    private readonly Dictionary<Func, int> _size = [];

    public void Run()
    {
        foreach (Function f in functions)
            foreach (Block b in f.Blocks)
                foreach (Inst i in b.Insts)
                    if (i.Fn != null) _refs[i.Fn] = _refs.GetValueOrDefault(i.Fn) + (i.Op == Op.Call ? 1 : 1000);
        // Post-order over calls; a function on the stack is part of a cycle and is not inlined into itself.
        var state = new Dictionary<Func, int>();
        foreach (Function root in functions)
        {
            if (state.ContainsKey(root.Source)) continue;
            var stack = new Stack<(Function F, List<Func> Callees, int Next)>();
            state[root.Source] = 1;
            stack.Push((root, Callees(root), 0));
            while (stack.TryPop(out var t))
            {
                if (t.Next < t.Callees.Count)
                {
                    stack.Push((t.F, t.Callees, t.Next + 1));
                    Func c = t.Callees[t.Next];
                    if (!state.ContainsKey(c) && _by.TryGetValue(c, out Function? g))
                    {
                        state[c] = 1;
                        stack.Push((g, Callees(g), 0));
                    }
                    continue;
                }
                Into(t.F, state);
                state[t.F.Source] = 2;
            }
        }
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

    private bool Wanted(Function caller, Func callee, Dictionary<Func, int> state)
    {
        if (callee == caller.Source || callee.NoInline || state.GetValueOrDefault(callee) != 2 || !_by.TryGetValue(callee, out Function? g)) return false;
        if (g.NoPromote || g.HasLabels || g.Blocks.Count > 200) return false;
        if (callee.AlwaysInline) return true;
        int n = _size[callee];
        if (_refs.GetValueOrDefault(callee) == 1 && n <= 300) return true;
        return n <= (level >= 3 ? 60 : callee.Inline ? 45 : 25);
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
        for (int round = 0; round < 3; round++)
        {
            var sites = new List<Inst>();
            foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) if (i.Op == Op.Call && i.Fn != null && Wanted(f, i.Fn, state) && Matches(i, _by[i.Fn])) sites.Add(i);
            bool some = false;
            foreach (Inst c in sites)
            {
                if (size > 6000) break;
                size += _size[c.Fn!];
                Expand(f, c, _by[c.Fn!]);
                some = true;
            }
            if (!some) break;
            any = true;
            f.ResolveAll();
            f.Rebuild();
        }
        if (any) Optimizer.Clean(f);
        _size[f.Source] = Size(f);
    }

    private static void Expand(Function f, Inst call, Function g)
    {
        f.Facts?.Inlined.Add((g.Name, call.Pos));
        Block at = call.Block;
        int k = at.Insts.IndexOf(call);
        Block cont = f.NewBlock();
        for (int n = k + 1; n < at.Insts.Count; n++) cont.Add(at.Insts[n]);
        at.Insts.RemoveRange(k, at.Insts.Count - k);
        foreach (Block s in cont.Succs)
            for (int n = 0; n < s.Preds.Count; n++) if (s.Preds[n] == at) s.Preds[n] = cont;
        var blocks = new Dictionary<Block, Block>();
        var map = new Dictionary<Inst, Inst>();
        foreach (Block b in g.Blocks) blocks[b] = f.NewBlock();
        var rets = new List<(Block B, Inst? V)>();
        var copies = new List<Inst>();
        foreach (Block b in g.Blocks)
        {
            Block to = blocks[b];
            to.Preds = [.. b.Preds.Select(p => blocks[p])];
            foreach (Inst i in b.Insts)
            {
                if (i.Op == Op.Arg) { map[i] = call.Args![(int)i.Imm]; continue; }
                Inst c = i.Clone();
                map[i] = c;
                if (i.Op == Op.Alloca)
                {
                    c.Block = f.Entry;
                    f.Entry.Insts.Insert(0, c);
                    continue;
                }
                copies.Add(c);
                if (i.Op == Op.Ret)
                {
                    rets.Add((to, i.A));
                    (c.Op, c.A, c.Targets) = (Op.Br, null, [cont]);
                }
                else if (c.Targets != null) for (int n = 0; n < c.Targets.Length; n++) c.Targets[n] = blocks[c.Targets[n]];
                to.Add(c);
            }
        }
        foreach (Inst c in copies)
        {
            if (c.A != null) c.A = map[c.A];
            if (c.B != null) c.B = map[c.B];
            if (c.C != null) c.C = map[c.C];
            if (c.Args != null) for (int n = 0; n < c.Args.Length; n++) c.Args[n] = map[c.Args[n]];
        }
        at.Add(new Inst(Op.Br, Ty.None) { Targets = [blocks[g.Entry]] });
        blocks[g.Entry].Preds = [at];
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
                v = new Inst(Op.Phi, call.Ty) { Block = cont, Args = [.. rets.Select(r => map[r.V!])] };
                cont.Insts.Insert(0, v);
            }
            call.Fwd = v;
        }
        if (at.Insts.Count == 0) throw new InvalidOperationException("empty block");
    }
}

public static class Optimizer
{
    private static void Verify(Function f, string after) { if (Verifier.Enabled) Verifier.Check(f, after); }

    /// <summary>The clean-up that runs before and after inlining.</summary>
    public static void Clean(Function f)
    {
        Passes.Cfg(f); Verify(f, "cfg");
        Simplify.Run(f); Verify(f, "simplify");
        for (int round = 0; round < 3; round++)
        {
            bool any = Promote.Run(f); Verify(f, "promote");
            any |= Simplify.Run(f); Verify(f, "simplify");
            any |= Passes.Gvn(f); Verify(f, "gvn");
            any |= Passes.Dce(f); Verify(f, "dce");
            any |= Passes.Cfg(f); Verify(f, "cfg");
            if (!any) break;
        }
    }

    public static void Early(Function f)
    {
        Clean(f);
        if (Passes.TailRecursion(f)) { Verify(f, "tailrec"); Clean(f); }
    }

    public static void Late(Function f) => Late(f, 1);

    public static void Late(Function f, int level)
    {
        if (Passes.Licm(f)) { Verify(f, "licm"); Passes.Gvn(f); Verify(f, "gvn"); }
        if (level >= 2) { f.Dominators(); if (SinkStores.Run(f)) Verify(f, "sink stores"); }
        if (Passes.IfConvert(f)) { Verify(f, "ifconvert"); Passes.Cfg(f); Verify(f, "cfg"); }
        Simplify.Run(f, late: true); Verify(f, "late simplify");
        Passes.Gvn(f); Verify(f, "gvn");
        Passes.Licm(f); Verify(f, "licm");
        Simplify.Run(f, late: true); Verify(f, "late simplify");
        Passes.Dce(f); Verify(f, "dce");
        Passes.Cfg(f); Verify(f, "cfg");
        if (level < 2) return;
        bool loops = LoopVectorizer.Run(f);
        if (loops) Verify(f, "vectorize");
        if (VectorSearch.Run(f)) { loops = true; Verify(f, "vector search"); }
        bool lines = Slp.Run(f);
        if (lines) Verify(f, "slp");
        if (!loops && !lines) return;
        Simplify.Run(f, late: true); Verify(f, "late simplify");
        Passes.Gvn(f); Verify(f, "gvn");
        Passes.Licm(f); Verify(f, "licm");
        Simplify.Run(f, late: true); Verify(f, "late simplify");
        Passes.Dce(f); Verify(f, "dce");
        Passes.Cfg(f); Verify(f, "cfg");
    }

    /// <summary>What the back end needs, at every level.</summary>
    public static void Prepare(Function f)
    {
        Passes.Switches(f); Verify(f, "switches");
        Passes.DemoteLabelPhis(f); Verify(f, "label phis");
        Passes.SplitCriticalEdges(f); Verify(f, "critical edges");
    }
}
