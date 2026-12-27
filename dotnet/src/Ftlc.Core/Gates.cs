using Ftlc.Front;
using Ftlc.IR;

namespace Ftlc;

/// <summary>Finds what a program needs of the runtime. The runtime asks __builtin_ftl_written(v), __builtin_ftl_threads_used() and
/// __builtin_ftl_x87_ld_used() in front of code for what most programs do not do; that code is followed only once the answer is
/// yes. A yes stays one, so the order does not matter.</summary>
internal sealed class Gates(Front.Program program, bool all, Action<Block> refs)
{
    private readonly Dictionary<object, List<Block>> _waiting = [];
    private readonly HashSet<object> _open = [];
    private readonly HashSet<Block> _seen = [];
    private readonly Stack<Block> _work = new();

    private bool IsOpen(object of) => all || _open.Contains(of) || of switch { Var v => v.Written, "long double" => program.LongDoubles, _ => false };

    /// <summary>Whether the program starts threads, or on Windows the system may.</summary>
    public bool Threads => IsOpen("threads") || Target.Current.Os == Os.Windows;

    public void Open(object of)
    {
        if (!_open.Add(of) || !_waiting.Remove(of, out List<Block>? l)) return;
        foreach (Block b in l) _work.Push(b);
        // (Called while a block is looked at: Follow goes on with these.)
    }

    public void Written(Var v)
    {
        if (v.Written) return;
        v.Written = true;
        Open(v);
    }

    /// <summary>Looks at what a function that is reachable leads to.</summary>
    public void Follow(Function f)
    {
        _work.Push(f.Entry);
        while (_work.TryPop(out Block? b))
        {
            if (_seen.Contains(b)) continue;
            if (Hook(b) is { } hook && !IsOpen(hook))
            {
                (System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_waiting, hook, out _) ??= []).Add(b);
                continue;
            }
            _seen.Add(b);
            foreach (Inst i in b.Insts)
            {
                Use(i.B);
                Use(i.C);
                if (i.Op != Op.Load) Use(i.A);
                if (i.Args != null) foreach (Inst a in i.Args) Use(a);
            }
            refs(b);
            if (b.Insts.Count == 0) continue;
            if (Closed(b.Term, out object? of, out int no))
            {
                (System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_waiting, of!, out _) ??= []).Add(b.Term.Targets![1 - no]);
                _work.Push(b.Term.Targets[no]);
            }
            else for (int k = b.Succs.Length - 1; k >= 0; k--) _work.Push(b.Succs[k]);
        }

        void Use(Inst? x) { if (x is { Op: Op.GlobalAddr or Op.TlsAddr, Sym: { } v }) Written(v.Resolved); }
    }

    /// <summary>The runtime calls a function that something else may have put in a variable, after a look that it is not null: where
    /// nothing did, the block is not reached.</summary>
    private static Var? Hook(Block b)
    {
        foreach (Inst i in b.Insts)
            if (i is { Op: Op.Call, Fn: null, A: { Op: Op.Load, Imm: 0, A: { Op: Op.GlobalAddr or Op.TlsAddr, Imm: 0, Sym.Resolved: { Gate: null, Relocs.Count: 0, Defined: true } v } } }
                && (v.Runtime || v.Library) && v.Ty.Size == Target.Current.PtrSize) return v;
        return null;
    }

    /// <summary>A branch on a question whose answer is no, as far as is known.</summary>
    private bool Closed(Inst t, out object? of, out int no)
    {
        of = null;
        no = 1;
        if (t.Op != Op.CondBr) return false;
        Inst c = t.A!;
        while (c is { Op: Op.Ne or Op.Eq, B: { IsConst: true, Imm: 0 } }) { if (c.Op == Op.Eq) no ^= 1; c = c.A!; }
        of = c is { Op: Op.Load, A: { Op: Op.GlobalAddr, Sym.Gate: { } g } } ? g : null;
        return of != null && !IsOpen(of);
    }

    /// <summary>Everything is known: puts the answers in. Without threads, thread-local variables are plain ones.</summary>
    public void Decide(List<Function> functions, HashSet<Var> vars)
    {
        bool plain = !Threads;      // (Windows calls back in threads of its own.)
        foreach (Function f in functions)
        {
            bool cut = false;
            foreach (Block b in f.Blocks) if (Hook(b) is { } hook && !IsOpen(hook)) { foreach (Inst i in b.Insts) i.Block = null!; b.Insts.Clear(); b.Add(new Inst(Op.Unreachable, Ty.None)); cut = true; }
            foreach (Block b in f.Blocks)
                if (b.Insts.Count > 0 && Closed(b.Term, out _, out int no)) { (b.Term.Op, b.Term.A, b.Term.Targets) = (Op.Br, null, [b.Term.Targets![no]]); cut = true; }
            foreach (Block b in f.Blocks)
                foreach (Inst i in b.Insts)
                {
                    if (i is { Op: Op.Load, A.Sym.Gate: { } of }) (i.Op, i.A, i.Imm, i.Mem, i.Signed) = (Op.Const, null, IsOpen(of) ? 1 : 0, Mem.I8, false);
                    if (plain && i.Op == Op.TlsAddr) i.Op = Op.GlobalAddr;
                }
            foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) if (i.Sym is { Gate: not null }) (i.Op, i.Sym, i.Imm) = (Op.Const, null, 0);
            if (cut) f.Rebuild();
        }
        if (plain) foreach (Var v in vars) v.Tls = false;
        _seen.Clear();      // (They would keep every function as it is now in memory.)
        _waiting.Clear();
    }
}
