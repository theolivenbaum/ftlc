using System.Buffers.Binary;
using System.Text;
using Ftlc.Front;
using Ftlc.Support;

namespace Ftlc.IR;

public enum ProfileUse : byte { None, Generate, Use }

/// <summary>-fprofile-generate and -fprofile-use (src/ir/profile.cpp): how often each block ran, counted by the program itself and
/// written when it ends. Counts only guide the optimizer: a wrong one costs speed, never correctness.</summary>
public sealed class Profile
{
    /// <summary>What the counting program needs of the runtime.</summary>
    public static readonly string[] Roots = ["__ftl_prof_write", "__ftl_prof_thread", "__ftl_prof_thread_exit"];

    private readonly List<Function> _counted;
    private readonly byte[] _head;      // of the file: what the counts belong to
    private readonly int _blocks;

    /// <param name="functions">As lowered, before any pass changes them.</param>
    public Profile(IEnumerable<Function> functions)
    {
        _counted = [.. functions.Where(f => !f.Source.Runtime)];
        var shape = new MemoryStream();
        var w = new BinaryWriter(shape);
        var names = new StringBuilder();
        foreach (Function f in _counted)
        {
            w.Write(f.Name);
            w.Write(f.Blocks.Count);
            _blocks += f.Blocks.Count;
            foreach (Block b in f.Blocks)
            {
                w.Write(b.Insts.Count << 8 | b.Succs.Length);
                foreach (Inst i in b.Insts)
                {
                    w.Write((int)i.Op | (int)i.Ty << 8 | (int)i.Mem << 16 | i.OpCount << 24);
                    w.Write(i.Imm);
                }
            }
            names.Append(f.Blocks.Count).Append(' ').Append(f.Name).Append('\n');
        }
        Span<byte> digest = stackalloc byte[32];
        Sha256.Hash(shape.GetBuffer().AsSpan(0, (int)shape.Length), digest);
        string head = $"FTLPROF1 {Convert.ToHexStringLower(digest)} {_counted.Count} {_blocks}\n{names}";
        int length = Encoding.UTF8.GetByteCount(head);
        _head = Encoding.UTF8.GetBytes(head + new string(' ', -length & 7));
    }

    /// <summary>Makes every block count, and the program write the counts to <paramref name="path"/> (or where FTLC_PROFILE says).</summary>
    /// <param name="threads">Whether the program starts any: each thread counts for itself.</param>
    /// <returns>The variables that were made.</returns>
    public Var[] Instrument(IReadOnlyList<Function> functions, Func main, RuntimeFunctions runtime, string path, bool threads)
    {
        static Var Made(string name, long size, byte[]? data = null) => new()
        {
            Name = name, Ty = CType.ArrayOf(CType.Char, size), Global = true, Static = true, Defined = true, Runtime = true, Data = data, AddrTaken = true, Written = data == null, ReadOnly = data != null, Align = 8,
        };
        Var counts = Made("__ftl_prof_counts", 8L * (_blocks + 1)), total = Made("__ftl_prof_total", 8L * (_blocks + 1));
        Var head = Made("__ftl_prof_desc", _head.Length, _head), file = Made("__ftl_prof_path", Encoding.UTF8.GetByteCount(path) + 1, [.. Encoding.UTF8.GetBytes(path), 0]);
        counts.Tls = threads;
        Inst Address(Var v, long at = 0) => new(v.Tls ? Op.TlsAddr : Op.GlobalAddr, Ty.I64) { Sym = v, Imm = at };
        static Inst Number(long n) => new(Op.Const, Ty.I64) { Imm = n };

        static void Put(Block b, int at, params ReadOnlySpan<Inst> l)
        {
            foreach (Inst i in l) { i.Block = b; b.Insts.Insert(at++, i); }
        }
        // Behind the phis, the arguments and the locals.
        static int Start(Block b)
        {
            int at = 0;
            for (int k = 0; k < b.Insts.Count; k++) if (b.Insts[k].Op is Op.Phi or Op.Alloca or Op.Arg) at = k + 1;
            return at;
        }
        void Call(string of, Inst? before, string callee, params Inst[] args)
        {
            if (functions.FirstOrDefault(x => x.Source.Runtime ? x.Name == of : x.Source == main && of.Length == 0) is not { } g) return;
            Block b = before?.Block ?? g.Entry;
            Put(b, before != null ? b.Insts.IndexOf(before) : Start(b), [.. args, new Inst(Op.Call, Ty.None) { Fn = runtime[callee], Args = args }]);
        }

        // The end of the program: behind everything that it still does.
        Function exit = functions.First(f => f.Source == runtime["__ftl_exit"]);
        Inst last = exit.Blocks.SelectMany(b => b.Insts).Last(i => i.Op is Op.Syscall or Op.Call);
        long n = 0;
        foreach (Function f in _counted)
            foreach (Block b in f.Blocks)
            {
                Inst at = Address(counts, 8 * n++), one = Number(1);
                var old = new Inst(Op.Load, Ty.I64) { Mem = Mem.I64, A = at };
                var sum = new Inst(Op.Add, Ty.I64) { A = old, B = one };
                Put(b, Start(b), at, old, one, sum, new Inst(Op.Store, Ty.None) { Mem = Mem.I64, A = at, B = sum });
            }
        Call("__ftl_exit", last, "__ftl_prof_write", Address(head), Number(_head.Length), Address(total), Number(_blocks), Address(file));
        Call("", null, "__ftl_prof_thread", Address(counts), Number(_blocks));
        Call("__ftl_thread_main", null, "__ftl_prof_thread", Address(counts), Number(_blocks));
        Call("__ftl_thread_exit", null, "__ftl_prof_thread_exit", Address(counts), Address(total), Number(_blocks));
        return [counts, total, head, file];
    }

    /// <summary>Gives the blocks their counts; false: the file is of another program.</summary>
    public bool Attach(ReadOnlySpan<byte> file)
    {
        if (file.Length != _head.Length + 8L * _blocks || !file.StartsWith(_head)) return false;
        file = file[_head.Length..];
        foreach (Function f in _counted)
        {
            f.Profiled = true;
            foreach (Block b in f.Blocks)
            {
                b.Count = (long)Math.Min(BinaryPrimitives.ReadUInt64LittleEndian(file), long.MaxValue / 64);
                file = file[8..];
            }
        }
        return true;
    }

    /// <summary>From this count on a block is one of those where the program spends its time.</summary>
    public static long Hot(IEnumerable<Function> functions)
    {
        long max = 0;
        foreach (Function f in functions) if (f.Profiled) foreach (Block b in f.Blocks) max = Math.Max(max, b.Count);
        return max == 0 ? long.MaxValue : Math.Max(1, max / 64);
    }

    /// <summary>Counts for the blocks that passes made since, from their neighbours'. After <see cref="Function.Dominators"/>.</summary>
    public static void Fill(Function f)
    {
        if (!f.Profiled) return;
        foreach (Block b in f.Blocks)
        {
            if (b.Count >= 0) continue;
            if (b.Idom is not { Count: >= 0 } up || up == b) { b.Count = 1; continue; }
            // What its predecessors that go nowhere else ran; else as often as what dominates it, more in a deeper loop.
            long sum = 0;
            foreach (Block p in b.Preds) sum = sum < 0 || p.Count < 0 || p.Succs.Length != 1 ? -1 : sum + p.Count;
            if (sum < 0)
            {
                sum = up.Count;
                for (int k = up.LoopDepth; k < Math.Min(b.LoopDepth, 8); k++) sum = Math.Min(sum * 8, long.MaxValue / 64);
                foreach (Block s in b.Succs) if (s.Count >= 0 && s.LoopDepth <= b.LoopDepth) sum = Math.Min(sum, s.Count);
            }
            b.Count = sum;
        }
    }

    /// <summary>How often a block runs, for each time that the function does: measured, or guessed from the loops around it.</summary>
    public static double Frequency(Function f, Block b) => f.Profiled && b.Count >= 0 && f.Entry.Count > 0
        ? Math.Max((double)b.Count / f.Entry.Count, 1.0 / 64) : Math.Pow(8, Math.Min(b.LoopDepth, 8));

    /// <summary>Puts what never ran behind the rest. After <see cref="Function.Dominators"/>; the order stays one in which what dominates comes first.</summary>
    public static void ColdLast(Function f)
    {
        if (!f.Profiled || f.Entry.Count <= 0) return;
        foreach (Block b in f.Blocks) b.Mark = b.Count == 0;
        // A block that ran is not moved in front of the one that dominates it, whatever the counts say.
        for (int k = f.Blocks.Count - 1; k > 0; k--) if (!f.Blocks[k].Mark) f.Blocks[k].Idom!.Mark = false;
        BlockList order = [.. f.Blocks.Where(b => !b.Mark), .. f.Blocks.Where(b => b.Mark)];
        for (int k = 0; k < order.Count; k++) order[k].Order = k;
        f.Blocks = order;
    }
}
