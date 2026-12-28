using Ftlc.Front;

namespace Ftlc.IR;

public sealed partial class Inliner
{
    private const int SelfLimit = 70, SelfGrown = 160;

    // ---- parameters that are always the same ----

    /// <summary>A parameter for which every call passes the same constant is that constant.</summary>
    private void Constants()
    {
        var known = new Dictionary<Func, Inst?[]>();        // null: differs
        var other = new HashSet<Func>();                    // called in ways not seen here
        foreach (Var v in vars) foreach (Reloc r in v.Relocs) if (r.Fn != null) other.Add(r.Fn.Resolved);
        foreach (Function f in functions)
            foreach (Block b in f.Blocks)
                foreach (Inst i in b.Insts)
                {
                    if (i.Fn == null) continue;
                    if (i.Op != Op.Call || !_by.TryGetValue(i.Fn, out Function? g) || !Matches(i, g)) { other.Add(i.Fn); continue; }
                    bool first = !known.TryGetValue(i.Fn, out Inst?[]? k);
                    if (first) known[i.Fn] = k = new Inst?[i.Args!.Length];
                    for (int n = 0; n < k!.Length; n++)
                    {
                        Inst a = i.Args![n];
                        if (i.Fn == f.Source && a.Op == Op.Arg && a.Imm == n)
                        {
                            // Passed on as it is: says nothing, unless it comes first.
                            if (first) k[n] = a;
                            continue;
                        }
                        if (first || k[n]?.Op == Op.Arg) k[n] = a.Op is Op.Const or Op.FConst or Op.FuncAddr ? a : null;
                        else if (k[n] is { } have && (have.Op != a.Op || have.Imm != a.Imm || have.Fn != a.Fn)) k[n] = null;
                    }
                }
        foreach (Function f in functions)
        {
            // Those that the system or the runtime's own code calls have callers that are not seen.
            if (!f.Source.Static || f.Source.Runtime || f.Source.Outside || other.Contains(f.Source) || !known.TryGetValue(f.Source, out Inst?[]? k)) continue;
            bool any = false;
            foreach (Inst i in f.Entry.Insts)
                if (i.Op == Op.Arg && k[(int)i.Imm] is { Op: not Op.Arg } c)
                {
                    (i.Op, i.Imm, i.Fn, i.Nsw, i.Mem, i.Signed) = (c.Op, c.Imm, c.Fn, false, default, false);
                    any = true;
                }
            if (any) Optimizer.Clean(f);
        }
    }

    // ---- recursion ----

    private static Function Copy(Function f)
    {
        var g = new Function { Name = f.Name, Source = f.Source, Ret = f.Ret, Params = f.Params, Profiled = f.Profiled };
        var blocks = new Dictionary<Block, Block>();
        var map = new Dictionary<Inst, Inst>();
        foreach (Block b in f.Blocks) (blocks[b] = g.NewBlock()).Count = b.Count;
        foreach (Block b in f.Blocks)
        {
            Block to = blocks[b];
            foreach (Block p in b.Preds) to.Preds.Add(blocks[p]);
            foreach (Inst i in b.Insts)
            {
                Inst c = map[i] = to.Add(i.Clone());
                for (int k = 0; k < c.Targets?.Length; k++) c.Targets[k] = blocks[c.Targets[k]];
            }
        }
        foreach (Block b in g.Blocks)
            foreach (Inst c in b.Insts)
            {
                if (c.A != null) c.A = map[c.A];
                if (c.B != null) c.B = map[c.B];
                if (c.C != null) c.C = map[c.C];
                for (int k = 0; k < c.Args?.Length; k++) c.Args[k] = map[c.Args[k]];
            }
        return g;
    }

    /// <summary>A small function that calls itself does some levels in one call.</summary>
    private void Itself(Function f)
    {
        if (f.Source.NoInline || f.Source.Runtime || f.NoPromote || f.HasLabels) return;
        for (int round = 0; round < 3; round++)
        {
            int size = Size(f);
            if (size > (round < 2 ? SelfLimit : SelfGrown)) return;
            var self = new List<Inst>();
            bool plain = true;          // computes only: nothing that could be done once is done again at each level
            foreach (Block b in f.Blocks)
                foreach (Inst i in b.Insts)
                    if (i.Op == Op.Alloca) return;
                    else if (i.Op is Op.Load or Op.Store || i.Op == Op.Call && i.Fn != f.Source || i.WritesMemory && i.Op != Op.Call) plain = false;
                    else if (i.Op == Op.Call && i.Fn == f.Source && Matches(i, f)) self.Add(i);
            if (self.Count is 0 or > 2 || size * (1 + self.Count) > (plain && self.Count == 1 ? 2 * SelfGrown : SelfGrown) || round == 2 && !(plain && self.Count == 1)) return;
            Function g = Copy(f);
            Number(g);
            foreach (Inst c in self) Expand(f, c, g);
            f.ResolveAll();
            f.Rebuild();
            Optimizer.Clean(f);
        }
    }

    // ---- the test at the start of a function ----

    private const int GuardSize = 6;

    /// <summary>A function that starts with a test and returns at once for one outcome: the caller tests, and calls only for the other one.</summary>
    private void Guards(Function f)
    {
        if (f.HasLabels) return;
        List<(Inst Call, int Side)> sites = [], easy = [];
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op == Op.Call && i.Fn is { NoInline: false } fn && _by.TryGetValue(fn, out Function? g) && (g == f || Done(g, f)) && Matches(i, g) && Guard(g, out int length) is >= 0 and var side)
                    (length <= 1 ? easy : sites).Add((i, side));
        // (A comparison with zero, as free() begins, is hardly longer than the call.)
        if (sites.Count > 8) sites = easy; else sites.AddRange(easy);
        if (sites.Count == 0 || sites.Count > 100) return;
        // Copied first: the function may be the one that calls.
        var shapes = new Dictionary<Func, Function>();
        foreach (var (c, _) in sites) if (!shapes.ContainsKey(c.Fn!)) shapes[c.Fn!] = c.Fn == f.Source ? Copy(f) : _by[c.Fn!];
        foreach (var (c, side) in sites)
        {
            Function g = shapes[c.Fn!];
            Block at = c.Block;
            int k = at.Insts.IndexOf(c);
            Block early = f.NewBlock(), call = f.NewBlock(), cont = f.NewBlock();
            for (int n = k + 1; n < at.Insts.Count; n++) cont.Add(at.Insts[n]);
            at.Insts.RemoveRange(k, at.Insts.Count - k);
            foreach (Block s in cont.Succs) for (int n = 0; n < s.Preds.Count; n++) if (s.Preds[n] == at) s.Preds[n] = cont;
            var map = new Dictionary<Inst, Inst>();
            Block into = at;
            Inst test = Follow(g.Entry);
            into = early;           // (What is behind the test may not be possible before it.)
            Block from = g.Entry, to = test.Targets![side];
            Inst? result;
            while (true)
            {
                foreach (Inst i in to.Insts) if (i.Op == Op.Phi) map[i] = Of(i.Args![to.Preds.IndexOf(from)]); else break;
                Inst t = Follow(to);
                if (t.Op == Op.Ret) { result = t.A == null ? null : Of(t.A); break; }
                (from, to) = (to, t.Targets![0]);
            }
            at.Add(new Inst(Op.CondBr, Ty.None) { A = Of(test.A!), Targets = side == 0 ? [early, call] : [call, early] });
            early.Add(new Inst(Op.Br, Ty.None) { Targets = [cont] });
            early.Preds = [at];
            call.Preds = [at];
            Inst real = call.Add(c.Clone());
            call.Add(new Inst(Op.Br, Ty.None) { Targets = [cont] });
            cont.Preds = [early, call];
            if (c.Ty != Ty.None)
            {
                Inst v = new Inst(Op.Phi, c.Ty) { Block = cont, Args = [result!, real] };
                cont.Insts.Insert(0, v);
                c.Fwd = v;
            }

            Inst Of(Inst x) => map.GetValueOrDefault(x, x);
            Inst Follow(Block b)
            {
                foreach (Inst i in b.Insts)
                {
                    if (i.Op == Op.Phi) continue;
                    if (i.IsTerm) return i;
                    if (i.Op == Op.Arg) { map[i] = c.Args![(int)i.Imm]; continue; }
                    Inst x = i.Clone();
                    if (x.A != null) x.A = Of(x.A);
                    if (x.B != null) x.B = Of(x.B);
                    if (x.C != null) x.C = Of(x.C);
                    map[i] = into.Add(x);
                }
                throw new InvalidOperationException("block without an end");
            }
        }
        f.ResolveAll();
        f.Rebuild();
        Optimizer.Clean(f);
    }

    /// <summary>The side of the first test on which the function returns at once; -1: there is none.</summary>
    private static int Guard(Function g, out int all)
    {
        all = 0;
        if (g.NoPromote || g.HasLabels || g.Entry.Term is not { Op: Op.CondBr } t || !Plain(g.Entry, out int n) || n > GuardSize) return -1;
        for (int side = 0; side < 2; side++)
        {
            Block b = t.Targets![side];
            all = n;
            for (int steps = 0; steps < 4 && Plain(b, out int m); steps++)
            {
                if ((all += m) > GuardSize) break;
                if (b.Term.Op == Op.Ret) return side;
                if (b.Term.Op != Op.Br) break;
                b = b.Term.Targets![0];
            }
        }
        return -1;

        static bool Plain(Block b, out int n)
        {
            n = 0;
            foreach (Inst i in b.Insts)
            {
                if (i.Op is Op.Const or Op.FConst or Op.GlobalAddr or Op.FuncAddr or Op.Arg or Op.Phi || i.IsTerm) continue;
                if (!i.IsPure && !(i.Op == Op.Load && !i.Volatile)) return false;
                n++;
            }
            return true;
        }
    }
}
