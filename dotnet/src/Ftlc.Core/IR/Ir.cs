using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text;
using Ftlc.Front;

namespace Ftlc.IR;

public enum Ty : byte { None, I32, I64, F32, F64, V128, V256 }

/// <summary>What a load or store moves. Narrow integers extend to the instruction's type; what is narrower than a vector
/// goes to its low bytes, the rest is zero. For vector instructions: the type of a lane.</summary>
public enum Mem : byte { I8, I16, I32, I64, F32, F64, V128, V256 }

public enum Op : byte
{
    Const, FConst, Arg, Alloca, GlobalAddr, FuncAddr, TlsAddr, LabelAddr,
    Load, Store,
    Add, Sub, Mul, SDiv, UDiv, SRem, URem, And, Or, Xor, Shl, Sar, Shr, Rotl, MulHS, MulHU,
    Neg, Not, Bswap, Clz, Ctz, Popcnt,
    SExt, ZExt, Trunc, SExt8, ZExt8, SExt16, ZExt16,
    Eq, Ne, Slt, Sle, Sgt, Sge, Ult, Ule, Ugt, Uge,
    FAdd, FSub, FMul, FDiv, FNeg, FAbs, FSqrt, FCopysign, FRound, Fma, FMin, FMax,
    FEq, FNe, FLt, FLe,
    SIToF, UIToF, FToSI, FToUI, FExt, FTrunc, FBits, BitsF,
    X86Int,                     // Imm: which one (0 crc32, 1 pdep, 2 pext, 3 bzhi, 4 bextr, 5 lzcnt), and the operand's bytes << 4
    // ---- vectors: see Vector.cs ----
    VConst, VSplat, VScalar, VInsert, VExtract,
    VAdd, VSub, VMul, VDiv, VMin, VMax, VAbs, VSqrt, VRound, VFma, VMulHi, VMulWide, VMulAdd, VSad, VAvg,
    VAnd, VOr, VXor, VAndNot, VShl, VShr, VSar, VShlV, VShrV, VSarV,
    VEq, VNe, VLt, VLe, VSelect, VMask,
    VWiden, VNarrow, VCvt, VLow, VHigh, VConcat, VReverse, VSplice, VZip, VUnzip,
    VX86,
    Select, Phi, Copy,      // Copy: only in the back end, see Split
    AddC, SubC,             // only in the back end, see Carry: A + B + the carry of C, which is the instruction before
    VMaskLoad, VMaskStore, VGather, VStr,
    Call, Syscall, AsmOp, MemCopy, MemZero, Trap,
    // terminators
    Br, CondBr, Switch, JumpTable, IndirectBr, Ret, Unreachable,
}

/// <summary>An instruction, and the SSA value it makes. Operands are A, B, C, then Args.</summary>
public sealed class Inst(Op op, Ty ty)
{
    public Op Op = op;
    public Ty Ty = ty;
    public Mem Mem;
    public bool Signed, Volatile;   // Signed, of a float comparison: a quiet one
    /// <summary>Add, Sub, Mul, Shl by a constant: signed overflow is undefined. A pass that changes the operands drops it.</summary>
    public bool Nsw;
    /// <summary>Arg: arrives as the extension, <see cref="Signed"/> or not, of its low byte or two (<see cref="Mem"/>).</summary>
    public bool Extended => Op == Op.Arg && Nsw;
    /// <summary>Load, Store: accesses with different nonzero tags do not touch the same object (strict aliasing).</summary>
    public byte Tag;
    /// <summary>Alloca: a power of two, or 0. (Where others have their tag.)</summary>
    public int Align { get => Tag == 255 ? -1 : Tag == 0 ? 0 : 1 << (Tag - 1); set => Tag = (byte)(value < 0 ? 255 : value == 0 ? 0 : System.Numerics.BitOperations.Log2((uint)value) + 1); }
    public bool Mark;               // (scratch)
    public Inst? A, B, C;
    public Inst[]? Args;
    /// <summary>Const: the value (I32: sign-extended). FConst: the bits. Load/Store: the offset. Alloca, MemCopy, MemZero:
    /// the size. GlobalAddr: the addend.</summary>
    public long Imm;
    // What it is about: one of these, as there are millions of instructions.
    private object? _of;
    public Var? Sym { get => _of as Var; set { if (value != null || _of is Var) _of = value; } }
    public Func? Fn { get => _of as Func; set { if (value != null || _of is Func) _of = value; } }
    public VecBits? Bits { get => _of as VecBits; set { if (value != null || _of is VecBits) _of = value; } }           // VConst
    public long[]? Cases { get => _of as long[]; set { if (value != null || _of is long[]) _of = value; } }             // Switch: lo, hi pairs; Targets[0] is the default
    public Block[]? Targets;
    public Block Block = null!;
    public int Pos;                 // in the source, with -g

    // ---- scratch of the passes and the back end ----
    public int Id = int.MaxValue;   // from Renumber; new ones have none
    public int Num;
    public int Uses;
    public Inst? Fwd;               // replaced by

    public bool IsConst => Op == Op.Const;
    public bool IsTerm => Op >= Op.Br;
    public bool IsCmp => Op is >= Op.Eq and <= Op.Uge;
    public bool IsFCmp => Op is >= Op.FEq and <= Op.FLe;
    public bool Is64 => Ty is Ty.I64 or Ty.F64;
    public bool IsVec => Ty >= Ty.V128;
    public bool IsVecOp => Op is >= Op.VConst and <= Op.VX86 or Op.VMaskLoad or Op.VMaskStore or Op.VGather or Op.VStr;

    public int OpCount => (A != null ? 1 : 0) + (B != null ? 1 : 0) + (C != null ? 1 : 0) + (Args?.Length ?? 0);

    /// <summary>What it was replaced by, in the end.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Inst Resolve() => Fwd == null ? this : ResolveSlow();

    private Inst ResolveSlow()
    {
        Inst r = this;
        while (r.Fwd != null) r = r.Fwd;
        for (Inst x = this; x.Fwd != null && x.Fwd != r;) (x, x.Fwd) = (x.Fwd, r);
        return r;
    }

    public void ResolveOps()
    {
        // (Most often there is nothing to write.)
        if (A is { Fwd: not null }) A = A.ResolveSlow();
        if (B is { Fwd: not null }) B = B.ResolveSlow();
        if (C is { Fwd: not null }) C = C.ResolveSlow();
        if (Args is { } a) for (int k = 0; k < a.Length; k++) if (a[k].Fwd != null) a[k] = a[k].ResolveSlow();
    }

    /// <summary>Must stay although nothing uses its value.</summary>
    public bool HasEffect => IsTerm || Op == Op.Call && Fn?.Sum is not { Writes: false, WritesParams: 0, Ends: true } || Op is Op.Store or Op.Syscall or Op.AsmOp or Op.MemCopy or Op.MemZero or Op.VMaskStore
        or Op.Trap || (Op == Op.Load && Volatile);

    /// <summary>The value depends on the operands alone. (Volatile arithmetic: also on the rounding mode.)</summary>
    public bool IsPure => !Volatile && (Op is >= Op.Const and <= Op.LabelAddr and not (Op.Alloca or Op.Arg) or >= Op.Add and <= Op.Select);

    /// <summary>A call that gives the same value for the same arguments, and does nothing else.</summary>
    public bool IsPureCall => Op == Op.Call && Ty != Ty.None && A == null && Fn?.Sum is { Writes: false, Reads: false, WritesParams: 0 };

    public bool WritesMemory => Op is Op.Store or Op.Call or Op.Syscall or Op.AsmOp or Op.MemCopy or Op.MemZero or Op.VMaskStore;

    public bool TouchesMemory => Op is Op.Load or Op.VMaskLoad or Op.VGather || WritesMemory;

    public Inst Clone()
    {
        var c = (Inst)MemberwiseClone();
        (c.Id, c.Num, c.Uses, c.Fwd, c.Mark, c.Block) = (int.MaxValue, 0, 0, null, false, null!);
        if (Args != null) c.Args = (Inst[])Args.Clone();
        if (Targets != null) c.Targets = (Block[])Targets.Clone();
        return c;
    }

    public override string ToString()
    {
        var s = new StringBuilder();
        if (Ty != Ty.None) s.Append($"%{Id} = ");
        s.Append(Op);
        if (Ty != Ty.None) s.Append('.').Append(Ty);
        if (Op is Op.Load or Op.Store) s.Append('.').Append(Signed ? "s" : "").Append(Mem).Append(Volatile ? ".volatile" : "").Append(Tag != 0 ? $".t{Tag}" : "");
        if (IsVecOp) s.Append('.').Append(Signed ? "s" : "").Append(Mem);
        if (Bits != null) s.Append($" {Bits.A:x} {Bits.B:x} {Bits.C:x} {Bits.D:x}");
        if (Nsw) s.Append(".nsw");
        if (A != null) s.Append($" %{A.Id}");
        if (B != null) s.Append($" %{B.Id}");
        if (C != null) s.Append($" %{C.Id}");
        if (Args != null) s.Append(" (").Append(string.Join(", ", Args.Select(a => "%" + a.Id))).Append(')');
        if (Imm != 0 || Op is Op.Const or Op.FConst or Op.Arg) s.Append($" #{(Op == Op.FConst ? Ty == Ty.F32 ? BitConverter.Int32BitsToSingle((int)Imm) : BitConverter.Int64BitsToDouble(Imm) : Imm)}");
        if (Sym != null) s.Append(" @").Append(Sym.Name);
        if (Fn != null) s.Append(" @").Append(Fn.Name);
        if (Cases != null) s.Append(" cases ").Append(string.Join(",", Cases));
        if (Targets != null) s.Append(" -> ").Append(string.Join(", ", Targets.Select(b => "b" + b.Id)));
        return s.ToString();
    }
}

/// <summary>A list whose 'foreach' goes over a span: a List's own enumerator is a call for each element.</summary>
public sealed class InstList : List<Inst>
{
    public InstList() { }
    public InstList(int capacity) : base(capacity) { }
    public new Span<Inst>.Enumerator GetEnumerator() => CollectionsMarshal.AsSpan(this).GetEnumerator();
}

/// <inheritdoc cref="InstList"/>
public sealed class BlockList : List<Block>
{
    public BlockList() { }
    public BlockList(int capacity) : base(capacity) { }
    public new Span<Block>.Enumerator GetEnumerator() => CollectionsMarshal.AsSpan(this).GetEnumerator();
}

public sealed class Block
{
    public int Id;
    public InstList Insts = [];
    public BlockList Preds = [];
    // ---- scratch ----
    public int Order = -1;          // in reverse postorder; -1: unreachable
    public Block? Idom;
    public int DomDepth, DomIn, DomOut;
    public int LoopDepth;
    public double Freq;             // from Frequencies
    public Block? LoopHead;
    public Loop? Loop;              // the innermost one around it
    public bool Mark;
    internal int Next;               // (Rebuild) the successor to go on with, then the predecessors seen
    internal Block? From;           // (Rebuild) where the walk came from
    public bool Vector;             // of a loop that LoopVectorizer made
    public long Count = -1;         // how often it ran, with a profile; -1: not known

    public Inst Term => Insts[^1];
    public bool Closed => Insts.Count > 0 && Insts[^1].IsTerm;
    public ReadOnlySpan<Block> Succs => Insts.Count > 0 ? Insts[^1].Targets : default;

    public bool Dominates(Block b) => DomIn <= b.DomIn && b.DomOut <= DomOut;

    /// <summary>With -g: the function being lowered, whose position new instructions get.</summary>
    public Function? Of;

    public Inst Add(Inst i)
    {
        i.Block = this;
        if (Of != null) i.Pos = Of.Pos;
        Insts.Add(i);
        return i;
    }
}

/// <summary>A natural loop, found by <see cref="Function.Dominators"/>.</summary>
public sealed class Loop(Block head)
{
    public readonly Block Head = head;
    public Loop? Outer;
    public int Depth;
    public bool HasInner;
    public BlockList Body = [];       // in reverse postorder, those of inner loops too; the head first
    public List<Block> Latches = [];

    public bool Has(Block b)
    {
        Loop? l = b.Loop;
        while (l != null && l.Depth > Depth) l = l.Outer;
        return l == this;
    }

    /// <summary>The only block that enters the loop, when it does nothing else afterwards.</summary>
    public Block? Preheader
    {
        get
        {
            Block? p = null;
            foreach (Block b in Head.Preds) if (!Has(b)) { if (p != null) return null; p = b; }
            return p is { Term.Op: Op.Br } ? p : null;
        }
    }
}

public sealed class Function
{
    public required string Name;
    public required Func Source;
    public BlockList Blocks = [];     // the first is the entry
    public Ty Ret;
    public Ty[] Params = [];
    public bool TailCalls;              // -O3: a call before a return need not come back
    public bool NoPromote;              // calls setjmp: locals stay in memory
    public bool HasLabels;              // the address of a block is taken
    public Block?[] LabelBlocks = [];
    public int NextBlock;
    // ---- the inliner's ----
    internal int Level;                 // in the call graph: one more than the highest that it calls
    internal int Size, Count;           // for the decision; of the numbered instructions
    internal Summary? NewSum;
    public List<Loop> Loops = [];       // outer ones first
    public List<ExcCheck>? Checks;      // C++: the tests of the exception flag, until it is known which are needed
    public List<Block>? Throwing;       // C++: those from which an exception leaves the function
    public List<(Block B, bool Seen)>? Throwers;        // C++: all those that throw, and whether something in the function sees it
    public Func? Uncaught;              // C++: what ends the program then
    public bool Throws;
    /// <summary>C++: calls through a table of virtual functions, the slot, and what can be in it.</summary>
    public List<(Inst Call, Func Slot, List<Func>? To)>? Virtual;
    public FunctionFacts? Facts;        // --facts
    public bool Rounding;               // -frounding-math
    public bool Profiled;               // blocks have counts, see Profile
    public bool Debug;                  // -g: instructions get positions
    public int Pos;
    /// <summary>The named locals that are in memory, for a debugger; indirect: their address is.</summary>
    public List<(Var V, Inst Slot, long Through)>? DebugVars;     // Through: -1, or the variable is so far from what the slot points to

    public Block Entry => Blocks[0];

    public Block NewBlock()
    {
        var b = new Block { Id = NextBlock++, Of = Debug ? this : null };
        Blocks.Add(b);
        return b;
    }

    /// <summary>Drops unreachable blocks, orders the rest in reverse postorder, and rebuilds predecessor lists; phi
    /// operands follow their predecessors.</summary>
    public void Rebuild()
    {
        foreach (Block b in Blocks) { b.Order = -1; b.Mark = false; }
        // Most often little or nothing changes: what is as it was stays.
        BlockList order = Scratch.Mine.Order;
        Block at = Entry;
        (at.Mark, at.Next) = (true, 0);
        while (true)
        {
            ReadOnlySpan<Block> s = at.Succs;
            // Last successor first, so that the first one follows its block; or with a profile the one that runs more often.
            int n = at.Next, turn = Profiled && s.Length == 2 && s[0].Count >= 0 && s[1].Count > s[0].Count ? 0 : s.Length - 1;
            while (n < s.Length && s[Math.Abs(turn - n)].Mark) n++;
            if (n < s.Length)
            {
                Block t = s[Math.Abs(turn - n)];
                at.Next = n + 1;
                (t.Mark, t.Next) = (true, 0);
                if (t.From != at) t.From = at;
                at = t;
                continue;
            }
            order.Add(at);
            if (at == Entry) break;
            at = at.From!;
        }
        order.Reverse();
        Span<Block> all = CollectionsMarshal.AsSpan(order);
        for (int k = 0; k < all.Length; k++) (all[k].Order, all[k].Next) = (k, 0);
        // Mark: the list of predecessors is not what it was.
        foreach (Block b in all) b.Mark = false;
        bool any = false;
        foreach (Block b in all)
            foreach (Block s in b.Succs)
            {
                if (s.Mark) continue;
                Span<Block> p = CollectionsMarshal.AsSpan(s.Preds);
                if (s.Next > 0 && p[s.Next - 1] == b) continue;     // two ways from the same block
                if (s.Next < p.Length && p[s.Next] == b) s.Next++;
                else any = s.Mark = true;
            }
        foreach (Block b in all) if (!b.Mark && b.Next != b.Preds.Count) any = b.Mark = true;
        if (any) NewPreds(all);
        if (!Same<Block>(all, CollectionsMarshal.AsSpan(Blocks))) Blocks = [.. order];
        order.Clear();
    }

    /// <summary>The same objects in the same order.</summary>
    internal static bool Same<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) where T : class
    {
        if (a.Length != b.Length) return false;
        for (int k = 0; k < a.Length; k++) if (!ReferenceEquals(a[k], b[k])) return false;
        return true;
    }

    private void NewPreds(ReadOnlySpan<Block> all)
    {
        List<BlockList> preds = Scratch.Mine.Preds;
        while (preds.Count < all.Length) preds.Add([]);
        foreach (Block b in all)
            foreach (Block s in b.Succs)
                if (s.Mark && preds[s.Order] is var l && (l.Count == 0 || l[^1] != b)) l.Add(b);
        foreach (Block b in all)
        {
            if (!b.Mark) continue;
            BlockList now = preds[b.Order];
            if (b.Insts.Count > 0 && b.Insts[0].Op == Op.Phi)
                foreach (Inst i in b.Insts)
                {
                    if (i.Op != Op.Phi) break;
                    var a = new Inst[now.Count];
                    for (int k = 0; k < a.Length; k++)
                    {
                        int at = b.Preds.IndexOf(now[k]);
                        if (at < 0) Scratch.Drop();
                        if (at < 0) throw new InvalidOperationException($"{Name}: b{b.Id} has a new predecessor b{now[k].Id} without a phi operand");
                        a[k] = i.Args![at];
                    }
                    i.Args = a;
                }
            CollectionsMarshal.SetCount(b.Preds, now.Count);
            CollectionsMarshal.AsSpan(now).CopyTo(CollectionsMarshal.AsSpan(b.Preds));
            now.Clear();
        }
    }

    private sealed class Scratch
    {
        [ThreadStatic] private static Scratch? _mine;
        public static Scratch Mine => _mine ??= new Scratch();
        public static void Drop() => _mine = null;
        public readonly Stack<Block> Work = new();
        public readonly BlockList Order = [];
        public readonly List<BlockList> Preds = [];
    }

    /// <summary>Dominators (Cooper, Harvey, Kennedy) and natural loops. After <see cref="Rebuild"/>.</summary>
    public void Dominators()
    {
        if (AsLastTime()) return;
        foreach (Block b in Blocks) { b.Idom = null; b.LoopDepth = 0; b.LoopHead = null; b.Loop = null; }
        Entry.Idom = Entry;
        for (bool changed = true; changed;)
        {
            changed = false;
            for (int k = 1; k < Blocks.Count; k++)
            {
                Block b = Blocks[k];
                Block? d = null;
                foreach (Block p in b.Preds)
                {
                    if (p.Idom == null) continue;
                    if (d == null) { d = p; continue; }
                    Block x = p;
                    while (x != d)
                    {
                        while (x.Order > d.Order) x = x.Idom!;
                        while (d.Order > x.Order) d = d.Idom!;
                    }
                }
                if (b.Idom != d) { b.Idom = d; changed = true; }
            }
        }
        // The tree: the first child of each, and the next of the same parent.
        int[] links = System.Buffers.ArrayPool<int>.Shared.Rent(2 * Blocks.Count);
        Span<int> child = links.AsSpan(0, Blocks.Count), next = links.AsSpan(Blocks.Count, Blocks.Count);
        child.Clear();
        for (int k = 1; k < Blocks.Count; k++) { int up = Blocks[k].Idom!.Order; next[k] = child[up]; child[up] = k; }
        int clock = 0, at = 0;
        Entry.DomDepth = 0;
        Entry.DomIn = clock++;
        while (true)
        {
            Block b = Blocks[at];
            if (child[at] is var c and > 0)
            {
                child[at] = next[c];
                Blocks[c].DomDepth = b.DomDepth + 1;
                Blocks[c].DomIn = clock++;
                at = c;
                continue;
            }
            b.DomOut = clock++;
            if (at == 0) break;
            at = b.Idom!.Order;
        }
        System.Buffers.ArrayPool<int>.Shared.Return(links);
        // Loops, from the innermost header out: a header's order is greater than that of the loop around it.
        Loops.Clear();
        Stack<Block> work = Scratch.Mine.Work;
        for (int k = Blocks.Count - 1; k >= 0; k--)
        {
            Block h = Blocks[k];
            Loop? l = null;
            foreach (Block p in h.Preds)
                if (h.Dominates(p)) { (l ??= new Loop(h)).Latches.Add(p); work.Push(p); }
            if (l == null) continue;
            while (work.TryPop(out Block? b))
            {
                Loop? x = b.Loop;
                if (x == l) continue;
                if (x == null)
                {
                    b.Loop = l;
                    if (b != h) foreach (Block p in b.Preds) work.Push(p);
                    continue;
                }
                // Part of an inner loop: that whole loop is inside.
                while (x.Outer != null) x = x.Outer;
                if (x == l) continue;
                x.Outer = l;
                l.HasInner = true;
                foreach (Block p in x.Head.Preds) if (!x.Head.Dominates(p)) work.Push(p);
            }
            h.Loop = l;
            Loops.Add(l);
        }
        Loops.Reverse();
        foreach (Loop l in Loops) l.Depth = l.Outer == null ? 1 : l.Outer.Depth + 1;
        if (Loops.Count == 0) return;
        foreach (Block b in Blocks)
        {
            if (b.Loop is not { } inner) continue;
            b.LoopDepth = inner.Depth;
            b.LoopHead = inner.Head;
            for (Loop? l = inner; l != null; l = l.Outer) l.Body.Add(b);
        }
    }

    private int[] _shape = [];
    private int _shapeSize;

    /// <summary>Whether the graph is the one that <see cref="Dominators"/> saw last, whose results are then still there.</summary>
    private bool AsLastTime()
    {
        int n = Blocks.Count;
        foreach (Block b in Blocks) n += b.Preds.Count;
        bool same = _shapeSize == n;
        _shapeSize = n;
        if (_shape.Length < n) _shape = new int[n + n / 8];
        int k = 0;
        foreach (Block b in Blocks)
        {
            // A block, then its predecessors.
            if (_shape[k] != ~b.Id) { _shape[k] = ~b.Id; same = false; }
            k++;
            foreach (Block p in b.Preds)
            {
                if (_shape[k] != p.Id) { _shape[k] = p.Id; same = false; }
                k++;
            }
        }
        return same;
    }

    public void Renumber()
    {
        int n = 0;
        foreach (Block b in Blocks) foreach (Inst i in b.Insts) i.Id = n++;
    }

    public void ResolveAll()
    {
        foreach (Block b in Blocks) foreach (Inst i in b.Insts) i.ResolveOps();
    }

    public void CountUses()
    {
        foreach (Block b in Blocks) foreach (Inst i in b.Insts) i.Uses = 0;
        foreach (Block b in Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.A != null) i.A.Uses++;
                if (i.B != null) i.B.Uses++;
                if (i.C != null) i.C.Uses++;
                if (i.Args != null) foreach (Inst a in i.Args) a.Uses++;
            }
    }

    public override string ToString()
    {
        Renumber();
        var s = new StringBuilder($"function {Name}\n");
        foreach (Block b in Blocks)
        {
            s.Append($"b{b.Id}: ; preds {string.Join(", ", b.Preds.Select(p => "b" + p.Id))}{(b.LoopDepth > 0 ? $" depth {b.LoopDepth}" : "")}\n");
            foreach (Inst i in b.Insts) s.Append("  ").Append(i).Append('\n');
        }
        return s.ToString();
    }
}
