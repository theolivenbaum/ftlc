using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>Decides which tests of the exception flag are needed (src/ir/exception_flag.cpp). A function throws when an exception
/// can leave it, of its own or of a function it calls, from where it can get to when what does not throw does not.</summary>
public sealed class Exceptions
{
    private readonly Dictionary<Func, Function> _of = [];
    private readonly Dictionary<Inst, List<Func>> _through = [];

    public static void Prune(List<Function> fs)
    {
        if (fs.Exists(f => f.Checks != null)) new Exceptions().Run(fs);
    }

    private bool Throws(Inst call) =>
        call.Fn != null ? Throws(call.Fn)
        : _through.TryGetValue(call, out List<Func>? to) ? to.Exists(Throws)
        : !(call.A is { Op: Op.Load, A.Sym: { Runtime: true } v } && v.Name.EndsWith("_hook", StringComparison.Ordinal));       // functions of the runtime itself

    private bool Throws(Func f) =>
        _of.TryGetValue(f, out Function? g) ? g.Throws || f.X == null && Backend.MachineCode.Is(f)
        : f.X != null;

    private void Run(List<Function> fs)
    {
        foreach (Function f in fs)
        {
            _of[f.Source] = f;
            if (f.Virtual != null) foreach (var (call, _, to) in f.Virtual) if (to != null) _through[call] = to;
            f.Virtual = null;
            if (f.Checks == null && f.Throwing == null) continue;
            var there = new HashSet<Block>(f.Blocks);
            f.Checks?.RemoveAll(c => !there.Contains(c.Call.Block));
        }
        for (bool more = true; more;)
        {
            more = false;
            foreach (Function f in fs)
                // Nothing leaves what ends the program.
                if (!f.Throws && f.Name != "__ftl_terminate_report" && Leaves(f)) f.Throws = more = true;
        }
        // What nobody sees ends the program where it is thrown: nothing has to be tested or cleaned up.
        bool seen = fs.Exists(f => f.Throwers?.Exists(t => t.Seen) == true || f.Checks?.Exists(c => c.Seen && Throws(c.Call)) == true);
        if (!seen) foreach (Function f in fs) End(f);
        foreach (Function f in fs)
        {
            f.Throwing = null;
            f.Throwers = null;
            if (f.Checks == null) continue;
            foreach (ExcCheck c in f.Checks)
                if (c.Test != c.Call && (!seen || !Throws(c.Call))) { c.Test.Op = Op.Const; c.Test.A = c.Test.B = null; c.Test.Imm = 0; }
            f.Checks = null;
        }
    }

    private static void End(Function f)
    {
        f.Throws = false;
        foreach (var (b, _) in f.Throwers ?? [])
        {
            b.Insts.RemoveAt(b.Insts.Count - 1);
            b.Add(new Inst(Op.Call, Ty.None) { Fn = f.Uncaught, Args = [] });
            b.Add(new Inst(Op.Unreachable, Ty.None));
        }
        foreach (ExcCheck c in f.Checks ?? [])
            if (c.Test == c.Call && c.Call.Block.Term is { Op: Op.Br } t) (t.Op, t.Targets) = (Op.Unreachable, null);
        f.Rebuild();
    }

    private bool Leaves(Function f)
    {
        if (f.Throwing == null && f.Checks?.Exists(c => c.Escapes && Throws(c.Call)) != true) return false;
        var ends = new HashSet<Block>(f.Throwing ?? []);
        var not = new HashSet<Inst>();
        foreach (ExcCheck c in f.Checks ?? [])
            if (Throws(c.Call)) { if (c.Escapes) ends.Add(c.Call.Block); }
            else if (c.Test != c.Call) not.Add(c.Test);
        var seen = new HashSet<Block> { f.Entry };
        var work = new Stack<Block>();
        work.Push(f.Entry);
        while (work.TryPop(out Block? b))
        {
            if (ends.Contains(b)) return true;
            if (b.Insts.Count == 0) continue;
            if (b.Term is { Op: Op.CondBr } t && not.Contains(t.A!)) { if (seen.Add(t.Targets![1])) work.Push(t.Targets[1]); }
            else foreach (Block s in b.Succs) if (seen.Add(s)) work.Push(s);
        }
        return false;
    }
}
