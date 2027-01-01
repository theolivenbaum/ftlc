using System.Numerics;
using System.Runtime.InteropServices;
using Ftlc.Front;
using Ftlc.IR;
using Ftlc.Support;
using static Ftlc.Backend.A64;

namespace Ftlc.Backend;

/// <summary>ARM64 code for one function. An I32 in a register has zeros above it: every 32-bit instruction leaves it
/// so.</summary>
public sealed partial class A64Codegen(VectorPool vectors) : ICodeGen
{
    // Never allocated. S0 and S1 make addresses; S2 is also the target of an indirect call.
    private const int S0 = 15, S1 = 16, S2 = 17, F0 = 29, F1 = 30, F2 = 31;
    private const int V = 32, Slot = 100;        // places: integer registers, vector registers, slots

    private readonly A64Assembler _a = new();
    private Function _f = null!;
    private A64Folding _fold = null!;
    private RegAlloc _ra = null!;
    private int[] _blockAt = [];
    private readonly List<(int At, Block To, FixKind Kind)> _fixes = [];
    private readonly List<(int At, long Bits, int Size)> _literals = [];
    private readonly Dictionary<Inst, long> _allocaAt = [];
    private readonly List<(int A, int B, bool Float)> _saved = [];
    private bool _far;              // a function too large for short jumps
    private bool _record, _realign;
    private int _slotBase, _saveSize, _align;
    private long _frame;

    private enum FixKind : byte { Jump, Table, FarAddress }

    public FuncCode Run(Function f, bool optimize)
    {
        _f = f;
        f.Rebuild();
        f.Dominators();
        if (f.Profiled) { Profile.Fill(f); Profile.ColdLast(f); }
        _fold = new A64Folding(f, optimize);
        _ra = new RegAlloc(f, _fold, A64Registers.Instance);
        _ra.Run();
        TailJumps.Find(f, _fold, optimize, StackArgs, ref _tails);
        for (int k = 0; k < f.Blocks.Count; k++)        // (the system's functions return an int with anything above it)
            if (_tails[k] is { Fn: { } g } && (A64MachineCode.Import(g) != null || g.Ty.Variadic && Target.Current.Os == Os.MacOS)) _tails[k] = null;
        Layout();
        Thread();
        _blockAt = new int[f.Blocks.Count];
        _far = false;
        while (!Body()) _far = _far ? throw new CompileError($"error: '{f.Name}' is too large") : true;
        return new FuncCode
        {
            Name = f.Name, Fn = f.Source, Code = _a.Bytes(), Relocs = [.. _a.Relocs],
            Labels = [.. f.LabelBlocks.Select(b => b == null || b.Order < 0 || b.Order >= f.Blocks.Count || f.Blocks[b.Order] != b ? 0 : At(b))],
        };
    }

    private Inst?[] _tails = [];

    private int At(Block b) => _blockAt[_final[b.Order].Order];

    /// <summary>False: a jump does not reach.</summary>
    private bool Body()
    {
        _a.Reset();
        _fixes.Clear();
        _literals.Clear();
        _lastMem = -2;
        Prologue();
        List<Block> blocks = _f.Blocks;
        for (int k = 0; k < blocks.Count; k++)
        {
            Block b = blocks[k];
            _blockAt[k] = _a.Pos;
            _lastMem = -2;
            if (k > 0 && _final[k] != b) continue;
            Block? next = null;
            for (int m = k + 1; m < blocks.Count && next == null; m++) if (_final[m] == blocks[m]) next = blocks[m];
            foreach (Inst i in b.Insts)
            {
                if (i == _tails[k]) { Call(i, true); break; }
                if (i.IsTerm) Terminator(b, i, next);
                else if (!_fold.IsFolded(i) && i.Op is not (Op.Phi or Op.Arg) && (i.Uses > 0 || i.HasEffect)) Emit(i);
            }
        }
        // Constants after the code, the large ones first.
        foreach (int size in (ReadOnlySpan<int>)[8, 4])
        {
            var at = new Dictionary<long, int>();
            foreach (var (from, bits, n) in _literals)
            {
                if (n != size) continue;
                if (!at.TryGetValue(bits, out int p))
                {
                    if (size == 8 && _a.Pos % 8 != 0) _a.Put(Udf);
                    at[bits] = p = _a.Pos;
                    _a.Put((uint)bits);
                    if (size == 8) _a.Put((uint)(bits >> 32));
                }
                if (!Aim(ref _a.Code[from / 4], p - from)) return false;
            }
        }
        foreach (var (from, to, kind) in _fixes)
        {
            ref uint w = ref _a.Code[from / 4];
            if (kind == FixKind.Table) w = (uint)(At(to) - (int)w);
            else if (kind == FixKind.Jump) { if (!Aim(ref w, At(to) - from)) return false; }
            else
            {
                // adr d, .; add or sub twice.
                int d = At(to) - from, r = (int)(w & 31), n = Math.Abs(d);
                if (n >= 1 << 24) throw new CompileError($"error: '{_f.Name}' is too large");
                _a.Code[from / 4 + 1] = AddI(true, r, r, n & 0xFFF000, sub: d < 0);
                _a.Code[from / 4 + 2] = AddI(true, r, r, n & 0xFFF, sub: d < 0);
            }
        }
        return true;
    }

    // ---- frame: stack arguments, slots, locals; then the saved registers with fp and lr first, where fp points ----

    private void Layout()
    {
        _allocaAt.Clear();
        _saved.Clear();
        int outgoing = 0;
        _align = 16;
        bool calls = false;
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op == Op.Call) { outgoing = Math.Max(outgoing, StackArgs(i.Args!)); calls |= i != _tails[b.Order]; }
                else if (i.Op == Op.AsmOp && (i.Imm & 255) is AsmKind.ReturnAddr or AsmKind.FrameAddr) calls = true;
                // lr is the scratch register of the thread pointer.
                else if (Target.Current.Os == Os.MacOS && (i.Op == Op.TlsAddr || i.Op == Op.AsmOp && (i.Imm & 255) == AsmKind.ThreadPtr)) calls = true;
            }
        outgoing = (outgoing + 15) & ~15;       // for slots of 16 bytes
        _slotBase = outgoing;
        long size = outgoing + 8L * _ra.Slots;
        // lr is the scratch register for slots that are far away.
        if (size > 32000) calls = true;
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op == Op.Alloca && i.Uses > 0)
                {
                    int al = Math.Max(i.Align, 1);
                    if (i.Imm >= 16) al = Math.Max(al, 8);
                    _align = Math.Max(_align, al);
                    size = (size + al - 1) / al * al;
                    _allocaAt[i] = size;
                    size += i.Imm;
                }
        _realign = _align > 16;
        _record = calls || _realign || A64Registers.StackBytes(_f.Params) > 0;
        if (size > int.MaxValue / 2) throw new CompileError($"error: the locals of '{_f.Name}' are too large");
        _frame = (size + 15) & ~15L;
        if (_record) _saved.Add((Fp, Lr, false));
        Pairs(_ra.UsedSaved, false);
        Pairs(_ra.UsedSavedFloat, true);
        _saveSize = 16 * _saved.Count;

        void Pairs(uint set, bool fl)
        {
            while (set != 0)
            {
                int a = BitOperations.TrailingZeroCount(set);
                set &= set - 1;
                int b = set == 0 ? -1 : BitOperations.TrailingZeroCount(set);
                set &= set - 1;
                _saved.Add((a, b, fl));
            }
        }
    }

    private static int StackArgs(Inst[] args)
    {
        Span<Ty> t = args.Length <= 64 ? stackalloc Ty[args.Length] : new Ty[args.Length];
        for (int k = 0; k < t.Length; k++) t[k] = args[k].Ty;
        return A64Registers.StackBytes(t);
    }

    private void Prologue()
    {
        for (int k = 0; k < _saved.Count; k++)
        {
            var (a, b, fl) = _saved[k];
            int off = k == 0 ? -_saveSize : 16 * k, mode = k == 0 ? 3 : 2;
            if (b >= 0) _a.Put(Pair(false, fl, 3, a, b, Sp, off, mode));
            else if (k == 0) _a.Put(MemS(3, 0, fl, a, Sp, off) | 3u << 10);
            else _a.Put(Mem(3, 0, fl, a, Sp, off));
        }
        if (_record) _a.Put(MovSp(Fp, Sp));
        Down(_frame);
        if (_realign) { _a.Put(MovSp(S0, Sp)); _a.Put(LogI(Logic.And, true, Sp, S0, Bitmask((ulong)-(long)_align, true))); }
        var moves = new List<Move>();
        foreach (Inst i in _f.Entry.Insts)
            if (i.Op == Op.Arg && i.Uses > 0 && A64Registers.Instance.ArgReg(_f.Params, (int)i.Imm) is >= 0 and var r)
                moves.Add(new Move(LocOf(i), IsF(i) ? V + r : r, null, i.Ty));
        Parallel(moves);
        foreach (Inst i in _f.Entry.Insts)
        {
            if (i.Op != Op.Arg || i.Uses == 0 || A64Registers.Instance.ArgReg(_f.Params, (int)i.Imm) >= 0) continue;
            int off = _saveSize + A64Registers.StackBytes(_f.Params.AsSpan(0, (int)i.Imm));
            int t = IsF(i) ? DstF(i) : Dst(i);
            Access(3, 1, IsF(i), t, Encode(Fp, off, 3, S0));
            if (IsF(i)) DoneF(i, t); else Done(i, t);
        }
    }

    /// <summary>Moves sp down, touching every page on the way, so that the page that guards the stack is never jumped over.</summary>
    private void Down(long n)
    {
        const int Page = 4096;
        if (n > 8 * Page)
        {
            _a.Mov(true, S0, n / Page);
            _a.Put(AddI(true, Sp, Sp, Page, sub: true));
            _a.Put(Mem(3, 0, false, Zr, Sp, 0));
            _a.Put(AddI(true, S0, S0, 1, sub: true, flags: true));
            uint back = JumpIf(Ne);
            Aim(ref back, -12);
            _a.Put(back);
            n %= Page;
        }
        for (; n >= Page; n -= Page) { _a.Put(AddI(true, Sp, Sp, Page, sub: true)); _a.Put(Mem(3, 0, false, Zr, Sp, 0)); }
        if (n > 0) _a.Put(AddI(true, Sp, Sp, n, sub: true));
    }

    private void Epilogue(bool jump = false)
    {
        if (_realign || _record && _frame > 4095) _a.Put(MovSp(Sp, Fp));
        else if (_frame > 0) SumTo(Sp, Sp, _frame);
        for (int k = _saved.Count - 1; k >= 0; k--)
        {
            var (a, b, fl) = _saved[k];
            if (b >= 0) _a.Put(Pair(true, fl, 3, a, b, Sp, k == 0 ? _saveSize : 16 * k, k == 0 ? 1 : 2));
            else if (k == 0) _a.Put(MemS(3, 1, fl, a, Sp, _saveSize) | 1u << 10);
            else _a.Put(Mem(3, 1, fl, a, Sp, 16 * k));
        }
        if (!jump) _a.Put(Ret);
    }

    // ---- where values are ----

    private static bool IsF(Inst i) => RegAlloc.IsFloat(i.Ty);

    private int LocOf(Inst i)
    {
        Interval v = _ra.Of[i.Num]!;
        return v.Reg >= 0 ? v.Float ? V + v.Reg : v.Reg : v.Slot >= 0 ? Slot + v.Slot : -1;
    }

    private int RegOf(Inst i) => _fold.IsFolded(i) ? -1 : _ra.Of[i.Num]!.Reg;

    /// <summary>Loads (opc 1) or stores a slot.</summary>
    private void SlotAccess(int opc, bool v, int r, int slot, bool wide = false)
    {
        long off = _slotBase + 8L * slot;
        if (off <= 32760) Access(wide ? 4 : 3, opc, v, r, new M(Sp, off));
        else
        {
            _a.Mov(true, Lr, off);
            _a.Put(MemX(wide ? 4 : 3, opc, v, r, Sp, Lr));
        }
    }

    /// <summary>The register that holds an integer: its own, or <paramref name="scratch"/>. A folded truncation gives the whole
    /// value: who folds it reads 32 bits.</summary>
    private int Use(Inst v, int scratch)
    {
        if (v.Op == Op.Trunc && _fold.IsFolded(v)) v = v.A!;
        if (RegOf(v) is >= 0 and var r) return r;
        Into(scratch, v);
        return scratch;
    }

    /// <summary>The same, and the zero register for 0: only where 31 is not sp.</summary>
    private int UseZ(Inst v, int scratch) => v is { Op: Op.Const, Imm: 0 } or { Op: Op.FConst, Imm: 0 } ? Zr : Use(v, scratch);

    /// <summary>Puts an integer in a register. Needs no other register, and leaves the flags alone.</summary>
    private void Into(int r, Inst v)
    {
        if (!_fold.IsFolded(v))
        {
            Interval x = _ra.Of[v.Num]!;
            if (x.Reg >= 0) { if (x.Reg != r) _a.Put(MovR(true, r, x.Reg)); }
            else if (x.Slot >= 0) SlotAccess(1, false, r, x.Slot);
            else throw new InvalidOperationException($"{_f.Name}: value without a place: {v}");
            return;
        }
        Make(r, v);
    }

    private void Make(int r, Inst v)
    {
        switch (v.Op)
        {
            case Op.Const: _a.Mov(v.Ty == Ty.I64, r, v.Imm); break;
            case Op.GlobalAddr: _a.Address(r, null, v.Sym, v.Imm); break;
            case Op.FuncAddr: _a.Address(r, v.Fn, null, 0); break;
            case Op.LabelAddr:
                _fixes.Add((_a.Pos, _f.LabelBlocks[(int)v.Imm]!, _far ? FixKind.FarAddress : FixKind.Jump));
                _a.Put(Adr(r));
                if (_far) { _a.Put(0); _a.Put(0); }
                break;
            case Op.Alloca: SumTo(r, Sp, _allocaAt[v]); break;
            case Op.TlsAddr: ThreadAddress(r, v.Sym!, v.Imm); break;
            case Op.Trunc: _a.Put(MovR(false, r, Use(v.A!, r))); break;
            default: throw new InvalidOperationException($"{_f.Name}: folded {v}");
        }
    }

    /// <summary>r = n + off; r may be n.</summary>
    private void SumTo(int r, int n, long off)
    {
        bool sub = off < 0;
        long m = Math.Abs(off);
        if (FitsAdd(m)) { if (m != 0 || r != n) _a.Put(AddI(true, r, n, m, sub)); return; }
        if (m < 1 << 24)
        {
            _a.Put(AddI(true, r, n, m & 0xFFF000, sub));
            _a.Put(AddI(true, r, r, m & 0xFFF, sub));
            return;
        }
        int t = r != n && r != Sp ? r : n != S0 ? S0 : S1;
        _a.Mov(true, t, off);
        _a.Put(AddX(true, r, n, t, Lsl));
    }

    private int UseF(Inst v, int scratch)
    {
        if (RegOf(v) is >= 0 and var r) return r;
        IntoF(scratch, v);
        return scratch;
    }

    private void IntoF(int r, Inst v)
    {
        if (_fold.IsFolded(v)) { MakeF(r, v); return; }
        Interval x = _ra.Of[v.Num]!;
        if (x.Reg < 0) SlotAccess(1, true, r, x.Slot, v.IsVec);
        else if (x.Reg != r) _a.Put(v.IsVec ? VMov(r, x.Reg) : F1Op(0, true, r, x.Reg));
    }

    private static uint F1Op(int op, bool d, int rd, int n) => A64.F1(op, d, rd, n);

    private void MakeF(int r, Inst v)
    {
        bool d = v.Ty == Ty.F64;
        if (v.Op == Op.VConst) Constant(r, v.Bits!);
        else if (v.Imm == 0) _a.Put(VZero(r));
        else if (Imm8(v.Imm, d) is >= 0 and var imm) _a.Put(FmovI(d, r, imm));
        else if (!_far) { _literals.Add((_a.Pos, d ? v.Imm : (uint)v.Imm, d ? 8 : 4)); _a.Put(Literal(d ? 3 : 2, true, r)); }
        else
        {
            uint load = Literal(d ? 3 : 2, true, r), over = A64.Jump;
            Aim(ref load, 8);
            Aim(ref over, 12);
            _a.Put([load, over, (uint)v.Imm, (uint)(v.Imm >> 32)]);
        }
    }

    private int Dst(Inst i) => _ra.Of[i.Num]!.Reg is >= 0 and var r ? r : S0;

    private void Done(Inst i, int r)
    {
        Interval v = _ra.Of[i.Num]!;
        if (v.Reg >= 0) { if (v.Reg != r) _a.Put(MovR(true, v.Reg, r)); }
        else if (v.Slot >= 0) SlotAccess(0, false, r, v.Slot);
    }

    private int DstF(Inst i) => _ra.Of[i.Num]!.Reg is >= 0 and var r ? r : F0;

    private void DoneF(Inst i, int r)
    {
        Interval v = _ra.Of[i.Num]!;
        if (v.Reg >= 0) { if (v.Reg != r) _a.Put(i.IsVec ? VMov(v.Reg, r) : F1Op(0, true, v.Reg, r)); }
        else if (v.Slot >= 0) SlotAccess(0, true, r, v.Slot, i.IsVec);
    }

    // ---- memory operands ----

    /// <summary>[Base + Off], [Base + low bits of Sym + Off], or [Base + Index extended by Option, scaled by the size].</summary>
    private readonly record struct M(int Base, long Off = 0, int Index = -1, int Option = Lsl, bool Scaled = false, Var? Sym = null);

    /// <summary>[n + off] as an operand of an access of 1 &lt;&lt; size bytes; <paramref name="t"/> takes what does not fit.</summary>
    private M Encode(int n, long off, int size, int t)
    {
        if (A64Folding.Fits(off, size)) return new M(n, off);
        long low = off & 0xFFF, high = off - low;
        if ((low & (1L << size) - 1) == 0 && FitsAdd(Math.Abs(high))) { SumTo(t, n, high); return new M(t, low); }
        SumTo(t, n, off);
        return new M(t);
    }

    /// <summary>An address as an operand. Uses S0 and S1.</summary>
    private M Address(Inst p, long off, int size)
    {
        if (_fold.IsFolded(p))
        {
            switch (p.Op)
            {
                case Op.Alloca: return Encode(Sp, _allocaAt[p] + off, size, S0);
                case Op.GlobalAddr:
                {
                    Var s = p.Sym!.Resolved;
                    off += p.Imm;
                    bool low = Math.Max(s.Align, s.Ty.Align) >= 1 << size && (off & (1L << size) - 1) == 0;
                    if (!low) { _a.Address(S0, null, p.Sym, off); return new M(S0); }
                    _a.Reloc(Adrp(S0), RelocKind.Page, null, p.Sym, off);
                    return new M(S0, off, Sym: p.Sym);
                }
                case Op.Add when p.B!.IsConst: return AddressOf(p.A!, off + p.B.Imm);
                case Op.Add:
                {
                    var (b, x) = _fold.Index(p);
                    int rb = Use(b, S0);
                    bool scaled = false;
                    int option = Lsl;
                    if (_fold.IsFolded(x) && x.Op == Op.Shl) { scaled = true; x = x.A!; }
                    if (_fold.IsFolded(x) && x.Op is Op.SExt or Op.ZExt) { option = x.Op == Op.SExt ? Sxtw : Uxtw; x = x.A!; }
                    return new M(rb, 0, Use(x, S1), option, scaled);
                }
            }
        }
        return AddressOf(p, off);

        M AddressOf(Inst b, long o) => _fold.IsFolded(b) && b.Op is Op.Alloca or Op.GlobalAddr ? Address(b, o, size) : Encode(Use(b, S0), o, size, S0);
    }

    // The last plain access, for joining it with the next one into a pair.
    private int _lastMem = -2;
    private (int Size, int Opc, bool V, int T, int Base, long Off) _last;

    private void Access(int size, int opc, bool v, int t, in M m, bool isVolatile = false)
    {
        if (m.Sym != null) { _a.Reloc(Mem(size, opc, v, t, m.Base, 0), RelocKind.LowScaled, null, m.Sym, m.Off); return; }
        if (m.Index >= 0) { _a.Put(MemX(size, opc, v, t, m.Base, m.Index, m.Option, m.Scaled)); return; }
        bool plain = !isVolatile && size >= 2 && opc <= 1 && (m.Off & (1L << size) - 1) == 0;
        if (plain && _lastMem == _a.Count - 1 && _last.Size == size && _last.Opc == opc && _last.V == v && _last.Base == m.Base
            && Math.Abs(_last.Off - m.Off) == 1L << size && !(opc == 1 && (_last.T == t || !v && _last.T == m.Base)))
        {
            long low = Math.Min(_last.Off, m.Off);
            if (low >> size is >= -64 and < 64)
            {
                bool first = _last.Off == low;
                _a.Code[_a.Count - 1] = Pair(opc == 1, v, size, first ? _last.T : t, first ? t : _last.T, m.Base, (int)low);
                _lastMem = -2;
                return;
            }
        }
        if ((m.Off & (1L << size) - 1) == 0 && m.Off >= 0) _a.Put(Mem(size, opc, v, t, m.Base, m.Off));
        else _a.Put(MemS(size, opc, v, t, m.Base, (int)m.Off));
        if (!plain) return;
        _lastMem = _a.Count - 1;
        _last = (size, opc, v, t, m.Base, m.Off);
    }

    private void Load(Inst i)
    {
        int size = A64Folding.Size(i.Mem);
        M m = Address(i.A!, i.Imm, size);
        if (IsF(i))
        {
            int f = DstF(i);
            Access(size, 1, true, f, m, i.Volatile);
            DoneF(i, f);
            return;
        }
        int d = Dst(i), opc = i.Signed && size < 3 ? i.Ty == Ty.I64 ? 2 : size < 2 ? 3 : 1 : 1;
        Access(size, opc, false, d, m, i.Volatile);
        Done(i, d);
    }

    private void Store(Inst i)
    {
        Inst v = i.B!;
        int size = A64Folding.Size(i.Mem);
        if (v.Op == Op.FConst && _fold.IsFolded(v))
        {
            // Its bits, unless they are cheaper as a floating-point number.
            if (v.Imm == 0 || A64Assembler.MovLength(v.Imm, size == 3) <= 2)
            {
                int r = v.Imm == 0 ? Zr : S2;
                if (r != Zr) _a.Mov(size == 3, r, v.Imm);
                Access(size, 0, false, r, Address(i.A!, i.Imm, size), i.Volatile);
                return;
            }
        }
        bool fl = IsF(v);
        int s = fl ? UseF(v, F0) : UseZ(v, S2);
        Access(size, 0, fl, s, Address(i.A!, i.Imm, size), i.Volatile);
    }

    /// <summary>Copies a small fixed number of bytes, or zeroes them.</summary>
    private void Copy(Inst to, Inst? from, long n)
    {
        if (n <= 0) return;
        M d = Block(to, S0), s = from == null ? default : Block(from, S1);
        long at = 0;
        for (; n - at >= 32; at += 32)
        {
            if (from != null) _a.Put(Pair(true, true, 4, F0, F1, s.Base, (int)(s.Off + at)));
            else if (at == 0) _a.Put(VZero(F0));
            _a.Put(Pair(false, true, 4, F0, from == null ? F0 : F1, d.Base, (int)(d.Off + at)));
        }
        if (n - at >= 16)
        {
            if (from != null) _a.Put(Mem(4, 1, true, F0, s.Base, s.Off + at));
            else if (at == 0) _a.Put(VZero(F0));
            // Not a pair of integer registers: that reaches only half as far as Block allows.
            _a.Put(Mem(4, 0, true, F0, d.Base, d.Off + at));
            at += 16;
        }
        for (int size = 3; size >= 0; size--)
            if (n - at >= 1 << size)
            {
                // F0: every integer scratch register may hold an address.
                if (from != null) _a.Put(Mem(size, 1, true, F0, s.Base, s.Off + at));
                _a.Put(Mem(size, 0, from != null, from != null ? F0 : Zr, d.Base, d.Off + at));
                at += 1 << size;
            }

        // A base such that every piece has an encoding: aligned to 16 bytes, and near.
        M Block(Inst p, int t)
        {
            if (_fold.IsFolded(p) && p.Op == Op.Alloca && _allocaAt[p] is var o && o % 16 == 0 && o + n <= 1008 - 32) return new M(Sp, o);
            return new M(Use(p, t));
        }
    }

    // ---- moves that happen at once ----

    private readonly record struct Move(int To, int From, Inst? Make, Ty Ty);

    private Move Bring(int to, Inst v) => _fold.IsFolded(v) ? new Move(to, -1, v, v.Ty) : new Move(to, LocOf(v), null, v.Ty);

    private void Parallel(List<Move> all)
    {
        // A folded truncation reads a register, so it takes part.
        var moves = new List<Move>(all.Count);
        foreach (Move m in all) if (m.Make == null && m.To != m.From && m.To >= 0) moves.Add(m);
        while (moves.Count > 0)
        {
            int k = moves.FindIndex(m => !moves.Exists(o => o.From == m.To));
            if (k >= 0)
            {
                One(moves[k].To, moves[k].From, moves[k].Ty >= Ty.V128);
                moves.RemoveAt(k);
                continue;
            }
            // A cycle: one of its values waits in a scratch register.
            int c = moves[0].From, t = c is >= V and < V + 32 || moves[0].Ty >= Ty.V128 ? V + F1 : S1;
            One(t, c, moves[0].Ty >= Ty.V128);
            for (int n = 0; n < moves.Count; n++) if (moves[n].From == c) moves[n] = moves[n] with { From = t };
        }
        // Constants and addresses read no register, so they come last.
        foreach (Move m in all)
        {
            if (m.Make == null || m.To < 0) continue;
            if (m.To < V) Into(m.To, m.Make);
            else if (m.To < V + 32) IntoF(m.To - V, m.Make);
            else if (m.Make.Op == Op.VConst) { IntoF(F0, m.Make); SlotAccess(0, true, F0, m.To - Slot, true); }
            else
            {
                int r = m.Make.Imm == 0 && m.Make.Op is Op.Const or Op.FConst ? Zr : S0;
                if (r != Zr) { if (m.Make.Op == Op.FConst) _a.Mov(m.Make.Ty == Ty.F64, r, m.Make.Imm); else Into(r, m.Make); }
                SlotAccess(0, false, r, m.To - Slot);
            }
        }
    }

    private void One(int to, int from, bool wide)
    {
        bool toV = to is >= V and < V + 32, fromV = from is >= V and < V + 32;
        if (wide)
        {
            if (from >= Slot) { int r = to >= Slot ? F0 : to - V; SlotAccess(1, true, r, from - Slot, true); from = V + r; }
            if (to >= Slot) SlotAccess(0, true, from - V, to - Slot, true);
            else if (to != from) _a.Put(VMov(to - V, from - V));
        }
        else if (to >= Slot)
        {
            if (from >= Slot) { SlotAccess(1, false, S0, from - Slot); from = S0; }
            SlotAccess(0, fromV, fromV ? from - V : from, to - Slot);
        }
        else if (from >= Slot) SlotAccess(1, toV, toV ? to - V : to, from - Slot);
        else if (toV) _a.Put(fromV ? F1Op(0, true, to - V, from - V) : FromBits(true, to - V, from));
        else _a.Put(fromV ? ToBits(true, to, from - V) : MovR(true, to, from));
    }
}
