using Ftlc.Front;
using Ftlc.IR;
using Ftlc.Support;

namespace Ftlc.Backend.Wasm;

/// <summary>WebAssembly for one function. Single-use values stay on the operand stack; addresses are 64-bit values as in the
/// IR and become 32-bit ones where a module with a 32-bit memory uses them.</summary>
public sealed partial class WasmCodegen : ICodeGen, IStructureSink
{
    // jmp_buf: the frame it belongs to, the call to go on after, the value, the function.
    private const int JbFrame = 0, JbState = 8, JbValue = 12, JbFunction = 24;
    /// <summary>Below this nothing is ever mapped: an offset this small, moved into the instruction, cannot hide a wrap.</summary>
    private const int MaxOffset = 65536;
    private const int MaxInlineCopy = 64;

    private static readonly bool Wide = Target.Current.PtrSize == 8;
    private static readonly char Adr = WasmSig.Address;
    /// <summary>From the 32-bit arithmetic opcodes to those of address size.</summary>
    private static readonly int AdrArith = Wide ? Wop.I64Add - Wop.I32Add : 0;

    private readonly WasmBuffer _c = new();
    private readonly List<CodeReloc> _relocs = [];
    private readonly List<string> _types = [];
    private readonly Dictionary<Inst, long> _allocaAt = [];
    private Function _f = null!;
    private WasmLocals _l = null!;
    private long _frame;
    private int _align, _fp, _oldSp, _state, _caught;
    private bool _jumps;
    private readonly Dictionary<char, Stack<int>> _free = [];
    // A jump that may turn out to go where its block ends.
    private int _brAt, _brDepth, _ends;

    public FuncCode Run(Function f, bool optimize)
    {
        _f = f;
        _c.Clear();
        _relocs.Clear();
        _types.Clear();
        _allocaAt.Clear();
        _free.Clear();
        _frame = 0;
        _align = 16;
        _brAt = -1;
        _jumps = f.Blocks.Exists(b => b.Insts.Exists(WasmPasses.IsSetjmp));
        string sig = string.Concat(f.Params.Select(Wop.Char)) + ">" + (f.Ret == Ty.None ? "" : Wop.Char(f.Ret));
        if (sig != WasmSig.Of(f.Source)) throw new InvalidOperationException($"{f.Name}: its type is {sig}, callers expect {WasmSig.Of(f.Source)}");
        _l = new WasmLocals(f, shared: !_jumps);
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op != Op.Alloca) continue;
                int al = Math.Max(i.Align, 8);
                _align = Math.Max(_align, al);
                _frame = (_frame + al - 1) / al * al;
                _allocaAt[i] = _frame;
                _frame += Math.Max(i.Imm, 1);
            }
        _frame = (_frame + 15) & ~15L;
        if (_jumps) _frame = Math.Max(_frame, 16);
        if (_frame > 0) { _fp = _l.Add(Adr); _oldSp = _l.Add(Adr); Prologue(); }
        if (_jumps) Catcher(); else new WasmStructure(f, this).Run();
        // Whatever comes last left by a jump; the validator does not see that.
        _c.Byte(Wop.Unreachable);
        _c.Byte(Wop.End);

        var head = new WasmBuffer();
        List<char> types = _l.Types;
        int n = f.Params.Length, runs = 0;
        for (int k = n; k < types.Count; k++) if (k == n || types[k] != types[k - 1]) runs++;
        head.Uleb(runs);
        for (int k = n; k < types.Count;)
        {
            int e = k;
            while (e < types.Count && types[e] == types[k]) e++;
            head.Uleb(e - k);
            head.Byte(Wop.TypeOf(types[k]));
            k = e;
        }
        var relocs = _relocs.ToArray();
        for (int k = 0; k < relocs.Length; k++) relocs[k].At += head.Length;
        return new WasmCode { Name = f.Name, Fn = f.Source, Sig = sig, Types = [.. _types], Relocs = relocs, Code = [.. head.Bytes, .. _c.Bytes] };
    }

    private void Prologue()
    {
        Get(WasmModule.StackPointer, true);
        _c.Byte(Wop.LocalTee); _c.Uleb(_oldSp);
        AdrConst(_frame);
        _c.Byte(Wop.I32Add + 1 + AdrArith);
        if (_align > 16) { AdrConst(-_align); _c.Byte(Wop.I32And + AdrArith); }
        _c.Byte(Wop.LocalTee); _c.Uleb(_fp);
        Get(WasmModule.StackFloor, true);
        // Signed: a frame larger than the stack wraps below zero.
        _c.Byte(Wide ? 0x53 : 0x48);
        _c.Byte(Wop.If); _c.Byte(Wop.Empty);
        _c.Byte(Wop.Unreachable);
        _c.Byte(Wop.End);
        Get(_fp);
        Set(WasmModule.StackPointer, true);
    }

    private void Epilogue()
    {
        if (_frame == 0) return;
        Get(_oldSp);
        Set(WasmModule.StackPointer, true);
    }

    /// <summary>The function's code in a loop: a longjmp to one of its setjmps starts it again at that call.</summary>
    private void Catcher()
    {
        _state = _l.Add('i');
        _caught = _l.Add(Adr);
        _c.Byte(Wop.Loop); _c.Byte(Wop.Empty);
        _c.Byte(Wop.Block); _c.Byte(Wop.TypeOf(Adr));
        _c.Byte(Wop.TryTable); _c.Byte(Wop.Empty); _c.Byte(1);
        _c.Byte(0); _c.Byte(0); _c.Byte(0);                 // catch tag 0, to the block
        new WasmStructure(_f, this).Run();
        _c.Byte(Wop.End);
        _c.Byte(Wop.Unreachable);
        _c.Byte(Wop.End);
        Set(_caught);
        // Another function's, or another activation's: on to the next.
        Get(_caught); Memory(Wide ? Wop.I64Load : Wop.I32Load, JbFrame);
        Get(_fp);
        _c.Byte(Wide ? Wop.I64Eq + 1 : Wop.I32Ne);
        Get(_caught); Memory(Wop.I32Load, JbFunction);
        FunctionNumber();
        _c.Byte(Wop.I32Ne);
        _c.Byte(Wop.I32Or);
        _c.Byte(Wop.If); _c.Byte(Wop.Empty);
        Get(_caught); _c.Byte(Wop.Throw); _c.Byte(0);
        _c.Byte(Wop.End);
        Get(_fp); Set(WasmModule.StackPointer, true);
        Get(_caught); Memory(Wop.I32Load, JbState); Set(_state);
        _c.Byte(Wop.Br); _c.Byte(0);
        _c.Byte(Wop.End);
    }

    private void FunctionNumber()
    {
        _c.Byte(Wop.I32Const);
        Reloc(RelocKind.Call, fn: _f.Source);
    }

    // ---- small pieces ----

    private void Get(int n, bool global = false) { _c.Byte(global ? Wop.GlobalGet : Wop.LocalGet); _c.Uleb(n); }
    private void Set(int n, bool global = false) { _c.Byte(global ? Wop.GlobalSet : Wop.LocalSet); _c.Uleb(n); }
    private void I32(int v) { _c.Byte(Wop.I32Const); _c.Sleb(v); }
    private void I64(long v) { _c.Byte(Wop.I64Const); _c.Sleb(v); }
    private void AdrConst(long v) { if (Wide) I64(v); else I32((int)v); }

    private void Reloc(RelocKind kind, Func? fn = null, Var? sym = null, long addend = 0) =>
        _relocs.Add(new CodeReloc { At = _c.Length, Kind = kind, Fn = fn, Sym = sym, Addend = addend });

    /// <summary>A load or store; its alignment hint is the natural one.</summary>
    private void Memory(byte op, long offset)
    {
        _c.Byte(op);
        _c.Byte(op switch
        {
            0x28 or 0x2A or 0x34 or 0x35 or 0x36 or 0x38 or 0x3E => 2, 0x29 or 0x2B or 0x37 or 0x39 => 3,
            0x2E or 0x2F or 0x32 or 0x33 or 0x3B or 0x3D => 1, _ => 0,
        });
        _c.Uleb((ulong)offset);
    }

    private int Scratch(char t) => _free.TryGetValue(t, out var s) && s.TryPop(out int l) ? l : _l.Add(t);
    private void Release(char t, int l)
    {
        if (!_free.TryGetValue(t, out var s)) _free[t] = s = new();
        s.Push(l);
    }

    // ---- control flow ----

    void IStructureSink.Open(byte kind) { _brAt = -1; _c.Byte(kind); _c.Byte(Wop.Empty); }

    void IStructureSink.If(Block b, bool negate)
    {
        Condition(b.Term.A!, negate);
        _brAt = -1;
        _c.Byte(Wop.If); _c.Byte(Wop.Empty);
    }

    void IStructureSink.End(bool loop)
    {
        // A jump to the end that is reached anyway.
        if (_brAt >= 0 && !loop && _brDepth == _ends) { _c.Remove(_brAt, _c.Length - _ends - _brAt); _brAt = -1; }
        _c.Byte(Wop.End);
        _ends++;
    }

    void IStructureSink.Br(int depth)
    {
        _brAt = _c.Length;
        _brDepth = depth;
        _ends = 0;
        _c.Byte(Wop.Br);
        _c.Uleb(depth);
    }

    void IStructureSink.BrIf(Block b, bool negate, int depth)
    {
        Condition(b.Term.A!, negate);
        _brAt = -1;
        _c.Byte(Wop.BrIf);
        _c.Uleb(depth);
    }

    void IStructureSink.BrTable(Block b, int[] depths)
    {
        _brAt = -1;
        if (b.Term.A!.Ty == Ty.I32) Push(b.Term.A); else Low(b.Term.A);
        _c.Byte(Wop.BrTable);
        _c.Uleb(depths.Length - 1);
        foreach (int d in depths) _c.Uleb(d);
    }

    void IStructureSink.Return(Block b)
    {
        _brAt = -1;
        if (_tail) return;
        if (b.Term.A != null) Push(b.Term.A);
        Epilogue();
        _c.Byte(Wop.Return);
    }

    void IStructureSink.Unreachable() { _brAt = -1; _c.Byte(Wop.Unreachable); }

    void IStructureSink.Copies(Block b)
    {
        _brAt = -1;
        // All operands first, then all phis from the last on: a parallel move.
        var to = new Stack<int>();
        WasmLocals.Copies(b, (p, a) =>
        {
            int l = _l.Of(p);
            if (WasmPasses.IsUndefined(a) || (!WasmLocals.Remat(a) && !_l.IsDeferred(a) && _l.Of(a) == l)) return;
            Push(a);
            to.Push(l);
        });
        foreach (int l in to) Set(l);
    }

    private bool _tail;

    void IStructureSink.Code(Block b)
    {
        _brAt = -1;
        _tail = false;
        for (int k = 0; k < b.Insts.Count - 1; k++)
        {
            Inst i = b.Insts[k];
            if (WasmLocals.Skipped(i) || _l.IsDeferred(i)) continue;
            if (TailCall(b, k)) { _tail = true; return; }
            Value(i);
            if (i.Ty == Ty.None || i.Op is Op.Call or Op.AsmOp or Op.Syscall && i.Uses == 0) continue;
            if (i.Uses > 0) Set(_l.Of(i)); else _c.Byte(Wop.Drop);
        }
    }

    /// <summary>A call right before the return of its value, from a function without a frame, does not come back.</summary>
    private bool TailCall(Block b, int k)
    {
        Inst i = b.Insts[k];
        if (!_f.TailCalls || i.Op != Op.Call || _frame > 0 || k != b.Insts.Count - 2 || b.Term.Op != Op.Ret || (b.Term.A != null && b.Term.A != i)) return false;
        if ((i.Fn ?? (i.A!.Op == Op.FuncAddr ? i.A.Fn : null)) is { } f)
        {
            f = f.Resolved;
            if (BackEnd.Current.Provides(f) || Result(WasmSig.Of(f)) != (_f.Ret == Ty.None ? "" : Wop.Char(_f.Ret).ToString())) return false;
        }
        else if (i.Ty != _f.Ret) return false;
        Call(i, true);
        return true;
    }

    private static string Result(string sig) => sig[(sig.IndexOf('>') + 1)..];
}
