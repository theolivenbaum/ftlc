using System.Buffers;
using System.Numerics;
using Ftlc.Front;
using Ftlc.IR;
using Ftlc.Support;

namespace Ftlc.Backend;

/// <summary>The machine code of one function. Addresses in it are relocations.</summary>
public class FuncCode
{
    public required string Name;
    public Func? Fn;
    public byte[] Code = [];
    public CodeReloc[] Relocs = [];
    public int[][] Tables = [];         // jump tables: offsets into the code
    public int[] Labels = [];           // of blocks whose address is taken, by AddrId
    public int Align;
    public long Address;
    public int Frame, Spills;           // bytes; slots
    public FuncDebug? Debug;
}

/// <summary>x86-64 code for one function, for a CPU with AVX2, BMI2 and FMA.</summary>
public sealed partial class Codegen(VectorPool vectors) : ICodeGen
{
    private const int S0 = R.R10, S1 = R.R11, F0 = 14, F1 = 15;     // never allocated

    private readonly Assembler _a = new();
    private Function _f = null!;
    private Folding _fold = null!;
    private RegAlloc _ra = null!;
    private readonly List<(int At, int Cc, Block To)> _jumps = [];
    private int[] _blockAt = [], _blockJump = [];       // code before each block, jumps before it
    private readonly List<Block[]> _tables = [];
    private int _slotBase, _frame, _saveAt;
    private bool _realign;
    /// <summary>-fstack-protector (1), -strong (2), -all (3), and what is called when a frame was overwritten.</summary>
    public int StackProtector { get; init; }
    public Func? StackCheckFailed { get; init; }
    private long _canary;               // -1: this function has none
    /// <summary>-fno-omit-frame-pointer</summary>
    public bool FramePointer { get; init; }
    /// <summary>-g</summary>
    public bool Debug { get; init; }
    private FuncDebug? _dbg;
    private bool _marker;               // rbp is saved first, for a debugger
    private readonly List<int> _dbgLines = [], _dbgFrame = [];    // jumps before each row

    public FuncCode Run(Function f, bool optimize)
    {
        _f = f;
        _optimize = optimize;
        _a.Reset();
        _jumps.Clear();
        _tables.Clear();
        _dbg = Debug ? new FuncDebug() : null;
        _dbgLines.Clear();
        _dbgFrame.Clear();
        _flagAt = _doneAt = _wideAt = -1;
        _bare = false;
        f.Rebuild();
        f.Dominators();
        if (f.Profiled) { Profile.Fill(f); Profile.ColdLast(f); }
        Block? main = optimize ? Split.EarlyExit(f) : null;
        _carries = optimize ? Carry.Run(f) : null;
        Allocate(f, optimize, main != null);
        if (optimize && Split.Reload(f, _fold, _ra)) Allocate(f, optimize, true);
        _here.Clear();          // (Of the function before.)
        if (optimize) _ra.FindHomes();
        _marker = FramePointer || (Debug && !optimize && f.Debug);
        if (_marker) _ra.UsedSaved |= 1 << R.Rbp;
        TailJumps.Find(f, _fold, optimize, StackArgs, ref _tails);
        Layout();
        if (_dbg != null && f.Debug) Line(f.Source.Pos);
        _before = main != null ? Before(main) : null;
        if (_before == null) Prologue(); else Arguments();
        bool homes = _ra.Homes.Count > 0;
        _blockAt = new int[f.Blocks.Count];
        _blockJump = new int[f.Blocks.Count];
        Thread();
        Sequence(optimize);
        for (int s = 0; s < f.Blocks.Count; s++)
        {
            int k = _sequence[s];
            Block b = f.Blocks[k];
            _blockAt[k] = _a.Pos;
            _blockJump[k] = _jumps.Count;
            if (k > 0 && _final[k] != b) continue;
            Block? next = null;
            for (int m = s + 1; m < f.Blocks.Count && next == null; m++) if (f.Blocks[_sequence[m]] is var x && _final[x.Order] == x) next = x;
            _flagAt = _doneAt = _wideAt = -1;
            EnterHomes(k);
            if (_before != null && b == main) Frame();
            _bare = _before != null && _before[k];
            if (_dbg != null && _before != null && b != main) { if (_bare) Frame(7, 8, 0, 0); else FrameOfBody(); }
            foreach (Inst i in b.Insts)
            {
                if (homes) MoveHomes(i.Num);
                if (_dbg != null && i.Pos != _dbgPos && i.Pos != 0 && i.Op is not (Op.Phi or Op.Arg or Op.Alloca) && !_fold.IsFolded(i)) Line(i.Pos);
                if (i == _tails[k]) { Call(i, true); break; }
                if (i.IsTerm) Terminator(b, i, next);
                else if (!_fold.IsFolded(i) && i.Op is not (Op.Phi or Op.Arg) && (i.Uses > 0 || i.HasEffect)) Emit(i);
            }
        }
        return Finish();
    }

    private void Allocate(Function f, bool optimize, bool copies)
    {
        _fold = new Folding(f, optimize);
        _ra = new RegAlloc(f, _fold, X64Registers.Instance) { Copies = copies, Reserved = FramePointer ? 1u << R.Rbp : 0 };
        _ra.Run();
        // A constant that got no register is as good where it is as in a slot, and need not be put there.
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op == Op.VConst && !_fold.IsFolded(i) && i.Uses > 0 && _ra.Of[i.Num] is { Slot: >= 0 }) _fold.InPlace(i);
    }

    // ---- for debuggers ----

    private int _dbgPos;

    private void Line(int pos)
    {
        _dbg!.Lines.Add((_a.Pos, _dbgPos = pos));
        _dbgLines.Add(_jumps.Count);
    }

    /// <summary>From here on the frame's address is reg + off; below 0: see <see cref="FuncDebug.Frame"/>.</summary>
    private void Frame(int reg, int off, int extra, int saved)
    {
        if (_dbg == null) return;
        _dbg.Frame.Add((_a.Pos, reg, off, extra, saved));
        _dbgFrame.Add(_jumps.Count);
    }

    private static int DwarfReg(int r) => r < 8 ? ((ReadOnlySpan<int>)[0, 2, 1, 3, 7, 6, 4, 5])[r] : r;

    /// <summary>The state between the prologue and the epilogue.</summary>
    private void FrameOfBody()
    {
        int n = BitOperations.PopCount(_ra.UsedSaved);
        if (_realign) Frame(7, -_saveAt - 1, 8 + 8 * n, n); else Frame(7, 8 + 8 * n + _frame, 0, n);
    }

    // ---- frame ----

    private bool[]? _before;        // blocks that run without a frame
    private bool _bare;

    /// <summary>The blocks in front of <paramref name="main"/>, if they can do without a frame.</summary>
    private bool[]? Before(Block main)
    {
        if (_ra.UsedSaved == 0 && _frame == 0) return null;
        var r = new bool[_f.Blocks.Count];
        for (int k = 0; k < _f.Params.Length; k++) if (RegAlloc.ArgReg(_f.Params, k) < 0) return null;
        foreach (Block b in _f.Blocks)
        {
            if (main.Dominates(b)) continue;
            r[b.Order] = true;
            foreach (Inst i in b.Insts)
            {
                if (i.Ty == Ty.None || _fold.IsFolded(i) || i.Uses == 0) continue;
                Interval v = _ra.Of[i.Num]!;
                if (v.Reg < 0 || !v.Float && (X64Registers.Instance.CallerSaved >> v.Reg & 1) == 0) return null;
            }
            // What goes on from here must be ready.
            foreach (Block s in b.Succs) if (s != main && main.Dominates(s)) return null;
        }
        return r;
    }

    // ---- layout ----

    private void Layout()
    {
        _allocaAt.Clear();
        _canary = -1;
        bool guarded = WantsCanary();
        int outgoing = 0, maxAlign = 16;
        long size = 0;
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op == Op.Call) outgoing = Math.Max(outgoing, StackArgs(i.Args!));
        _slotBase = outgoing;
        size = outgoing + 8L * _ra.Slots;
        if (_f.Blocks.Exists(b => b.Insts.Exists(i => i.Op is Op.VX86 or Op.VGather or Op.VStr))) { _parkAt = (int)size; size += 64; }
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op == Op.Alloca && i.Uses > 0 && (!guarded || !Array(i)))
                    Place(i);
        if (guarded)
        {
            // Arrays next to the canary: what runs over their end reaches it before anything else.
            // Those of characters come last, as nearly all overruns are theirs.
            var arrays = new List<Inst>();
            foreach (Block b in _f.Blocks) arrays.AddRange(b.Insts.Where(i => i.Op == Op.Alloca && i.Uses > 0 && Array(i)));
            foreach (Inst i in arrays) if (i.Align > 1) Place(i);
            foreach (Inst i in arrays) if (i.Align <= 1) Place(i);
            size = (size + 7) & ~7;
            _canary = size;
            size += 8;
        }
        static bool Array(Inst i) => i.Imm > 8 || (i.Align <= 1 && i.Imm > 1);
        void Place(Inst i)
        {
            int al = Math.Max(i.Align, 1);
            maxAlign = Math.Max(maxAlign, al);
            size = (size + al - 1) / al * al;
            _allocaAt[i] = size;
            size += i.Imm;
        }
        _realign = maxAlign > 16;
        if (_realign) { size = (size + 7) & ~7; _saveAt = checked((int)size); size += 8; }
        int pushes = BitOperations.PopCount(_ra.UsedSaved);
        size = (size + 15) & ~15;
        if (!_realign && (8 + 8 * pushes + size) % 16 != 0) size += 8;
        // A leaf without a frame need not align anything.
        if (size == 8 && outgoing == 0 && _ra.Slots == 0 && !_f.Blocks.Exists(b => b.Insts.Exists(i => i.Op == Op.Alloca || i.Op == Op.Call && i != _tails[b.Order]))) size = 0;
        if (size > int.MaxValue / 2) throw new CompileError($"error: the locals of '{_f.Name}' are too large");
        _frame = (int)size;
        _align = maxAlign;
    }

    private int _align;
    private int _parkAt;        // where the registers wait that an instruction with fixed ones takes
    private readonly Dictionary<Inst, long> _allocaAt = [];

    // The canary of the thread on Windows is set below the last four.
    private bool WantsCanary() => StackProtector != 0 && !(_f.Source.Runtime && _f.Name is "__ftl_ssp_init" or "__ftl_host_init" or "__ftl_win_set_tcb" or "__ftl_host_thread" or "__ftl_host_attach") && (StackProtector == 3
        || _f.Blocks.Exists(b => b.Insts.Exists(i => i.Op == Op.Alloca && i.Uses > 0 && (StackProtector == 2 || i is { Imm: >= 8, Align: <= 1 }))));

    private void Canary(int op) => _a.RM(op, S1, Windows.Win64.Canary, true);

    private static int StackArgs(Inst[] args)
    {
        Span<Ty> t = args.Length <= 64 ? stackalloc Ty[args.Length] : new Ty[args.Length];
        for (int k = 0; k < t.Length; k++) t[k] = args[k].Ty;
        return StackBytes(t);
    }

    private static int StackBytes(ReadOnlySpan<Ty> t)
    {
        int ints = 0, floats = 0, n = 0;
        foreach (Ty x in t)
            if (x is Ty.F32 or Ty.F64 ? floats++ >= 8 : ints++ >= 6) n += 8;
        return n;
    }

    private void Prologue() { Frame(); Arguments(); }

    private void Frame()
    {
        int pushed = 8 * BitOperations.PopCount(_ra.UsedSaved);
        if (_marker) Save(R.Rbp);
        // A debugger knows the end of the prologue by this.
        if (_marker) _a.MovRR(R.Rbp, R.Rsp);
        for (int r = 0; r < 16; r++) if ((_ra.UsedSaved >> r & 1) != 0 && !(_marker && r == R.Rbp)) Save(r);
        if (_realign)
        {
            _a.MovRR(S1, R.Rsp);
            Frame(11, 8 + pushed, 0, pushed / 8);
            Windows.Win64.Grow(_a, _frame);
            _a.AluRI(4, R.Rsp, -_align, true);
            _a.RM(0x89, S1, new MemRef(R.Rsp, _saveAt), true);
        }
        else if (_frame > 0) Windows.Win64.Grow(_a, _frame);
        if (_frame > 0) FrameOfBody();
        if (_canary >= 0)
        {
            Canary(0x8B);
            _a.RM(0x89, S1, new MemRef(R.Rsp, _canary), true);
        }
    }

    private void Arguments()
    {
        int pushed = 8 * BitOperations.PopCount(_ra.UsedSaved);
        // Arguments go to where the allocator put them; those on the stack last.
        var moves = new List<Move>();
        foreach (Inst i in _f.Entry.Insts)
            if (i.Op == Op.Arg && i.Uses > 0 && RegAlloc.ArgReg(_f.Params, (int)i.Imm) is >= 0 and var r)
                moves.Add(new Move(LocOf(i), RegAlloc.IsFloat(i.Ty) ? 16 + r : r, null, i.Ty));
        Parallel(moves);
        foreach (Inst i in _f.Entry.Insts)
        {
            if (i.Op != Op.Arg || i.Uses == 0 || RegAlloc.ArgReg(_f.Params, (int)i.Imm) >= 0) continue;
            int off = StackBytes(_f.Params.AsSpan(0, (int)i.Imm)) + 8 + pushed;
            MemRef m;
            if (_realign) { _a.RM(0x8B, S1, new MemRef(R.Rsp, _saveAt), true); m = new MemRef(S1, off); }
            else m = new MemRef(R.Rsp, off + _frame);
            Interval v = _ra.Of[i.Num]!;
            if (v.Float)
            {
                int t = v.Reg >= 0 ? v.Reg : F0;
                LoadF(t, m, i.Ty);
                DoneF(i, t);
            }
            else
            {
                int t = v.Reg >= 0 ? v.Reg : S0;
                _a.RM(0x8B, t, m, true);
                Done(i, t);
            }
        }
        LoadHomes(null, _f.Entry);
    }

    private void Save(int r)
    {
        _a.Push(r);
        if (_dbg == null) return;
        _dbg.Saves.Add(DwarfReg(r));
        Frame(7, 8 + 8 * _dbg.Saves.Count, 0, _dbg.Saves.Count);
    }

    private void Epilogue(Inst? tail = null)
    {
        if (_bare) { Leave(tail); return; }
        if (_canary >= 0)
        {
            _a.RM(0x8B, S1, new MemRef(R.Rsp, _canary), true);
            Canary(0x33);
            _a.Bytes([0x74, 5]);
            _a.Call(StackCheckFailed!);
        }
        int saved = BitOperations.PopCount(_ra.UsedSaved);
        void Restore(int r) { _a.Pop(r); Frame(7, 8 * saved, 0, --saved); }
        if (_realign) _a.RM(0x8B, R.Rsp, new MemRef(R.Rsp, _saveAt), true);
        else if (_frame > 0) _a.AluRI(0, R.Rsp, _frame, true);
        if (_frame > 0) Frame(7, 8 + 8 * saved, 0, saved);
        for (int r = 15; r >= 0; r--) if ((_ra.UsedSaved >> r & 1) != 0 && !(_marker && r == R.Rbp)) Restore(r);
        if (_marker) Restore(R.Rbp);
        Leave(tail);
        if (_dbg != null) FrameOfBody();
    }

    private void Leave(Inst? tail)
    {
        if (tail == null) _a.Byte(0xC3); else if (tail.Fn != null) _a.Jump(tail.Fn); else _a.JumpR(R.Rax);
    }

    // ---- where values are ----

    private MemRef SlotMem(int slot) => new(R.Rsp, _slotBase + 8L * slot);

    /// <summary>0-15 integer registers, 16-31 vector registers, 100 and up slots; -1: nowhere.</summary>
    private int LocOf(Inst i)
    {
        Interval v = _ra.Of[_fold.Value(i).Num]!;
        return v.Reg >= 0 ? v.Float ? 16 + v.Reg : v.Reg : v.Slot >= 0 ? 100 + v.Slot : -1;
    }

    private int RegOf(Inst i) => _fold.IsFolded(i = _fold.Value(i)) ? -1 : _ra.Of[i.Num]!.Reg;

    /// <summary>The integer register that holds a value: its own, or <paramref name="scratch"/>.</summary>
    private int Use(Inst v, int scratch)
    {
        if (RegOf(v) is >= 0 and var r) return r;
        Into(scratch, v);
        return scratch;
    }

    /// <summary>Puts a value in a register. Leaves the flags alone when <see cref="_keep"/> says so.</summary>
    private void Into(int r, Inst v)
    {
        if (_fold.Value(v) is var at && !_fold.IsFolded(at))
        {
            Interval x = _ra.Of[at.Num]!;
            if (x.Reg >= 0) _a.MovRR(r, x.Reg, v.Ty == Ty.I64 || x.Reg == r);
            else if (x.Slot >= 0) _a.RM(0x8B, r, SlotMem(x.Slot), v.Ty == Ty.I64);
            else throw new InvalidOperationException($"{_f.Name}: value without a place: {v}");
            return;
        }
        switch (v.Op)
        {
            case Op.Const when v.Imm == 0 && !_keep: _a.MovRI(r, 0); _flagAt = -1; break;
            case Op.Const: _a.MovRIKeepFlags(r, v.Ty == Ty.I32 ? (uint)v.Imm : v.Imm); break;
            case Op.GlobalAddr: _a.MovRAddr(r, RelocKind.VarAbs, v.Sym, null, v.Imm); break;
            case Op.FuncAddr: _a.MovRAddr(r, RelocKind.FuncAbs, null, v.Fn, 0); break;
            case Op.LabelAddr: _a.MovRAddr(r, RelocKind.LabelAbs, null, null, v.Imm); break;
            case Op.Alloca: _a.Lea(r, new MemRef(R.Rsp, _allocaAt[v])); break;
            case Op.TlsAddr:
                _a.RM(0x8B, r, Windows.Win64.ThreadPointer, true);
                _a.Lea(r, new MemRef(r) { HasReloc = true, Kind = RelocKind.TlsOff, Sym = v.Sym, Disp = v.Imm });
                break;
            case Op.Load: Load(v, r); break;
            default: throw new InvalidOperationException($"{_f.Name}: folded {v}");
        }
    }

    private int UseF(Inst v, int scratch)
    {
        if (RegOf(v) is >= 0 and var r) return r;
        IntoF(scratch, v);
        return scratch;
    }

    private void IntoF(int r, Inst v) => IntoF(r, v, v.Ty);

    private void IntoF(int r, Inst v, Ty t)
    {
        if (!_fold.IsFolded(v) && _ra.Of[v.Num]!.Reg is >= 0 and var s)
        {
            if (s != r) _a.VexRR(1, 0, 0x28, r, 0, s, l: t == Ty.V256);
            return;
        }
        if (v.Op == Op.VConst && _fold.IsFolded(v)) { Constant(r, v); return; }
        if (v is { Op: Op.FConst, Imm: 0 }) { _a.VexRR(1, 0, 0x57, r, r, r); return; }
        LoadF(r, MemF(v), v.Op == Op.Load && _fold.IsFolded(v) && v.IsVec ? Moved(v) : t);
    }

    /// <summary>What a load of a vector moves: all of it, or a scalar that leaves the rest zero.</summary>
    private static Ty Moved(Inst load) => load.Mem switch { Mem.V256 => Ty.V256, Mem.V128 => Ty.V128, Mem.I64 or Mem.F64 => Ty.F64, _ => Ty.F32 };

    private void LoadF(int r, in MemRef m, Ty t)
    {
        if (t >= Ty.V128) { _a.VexRM(1, 0, 0x10, r, 0, m, l: t == Ty.V256); return; }
        if (m.Tls) { TlsF(0x10, r, m, t); return; }
        _a.VexRM(1, t == Ty.F64 ? 3 : 2, 0x10, r, 0, m);
    }

    private void StoreF(int r, in MemRef m, Ty t)
    {
        if (t >= Ty.V128) { _a.VexRM(1, 0, 0x11, r, 0, m, l: t == Ty.V256); return; }
        if (m.Tls) { TlsF(0x11, r, m, t); return; }
        _a.VexRM(1, t == Ty.F64 ? 3 : 2, 0x11, r, 0, m);
    }

    private void TlsF(int op, int r, in MemRef m, Ty t)
    {
        MemRef n = m;
        n.Tls = false;
        _a.Byte(0x64);
        _a.VexRM(1, t == Ty.F64 ? 3 : 2, op, r, 0, n);
    }

    /// <summary>The memory a value is in: its slot, its constant, or the load folded into its user.</summary>
    private MemRef MemF(Inst v)
    {
        v = _fold.Value(v);
        if (!_fold.IsFolded(v)) return SlotMem(_ra.Of[v.Num]!.Slot);
        if (v.Op == Op.VConst) return Pool(v.Bits!, v.Ty);
        if (v.Op == Op.FConst) return new MemRef(R.None) { HasReloc = true, Kind = RelocKind.PoolAbs, Disp = v.Imm };
        return Address(v.A!, v.Imm);
    }

    private bool InMemory(Inst v) => _fold.IsFolded(v = _fold.Value(v)) ? v.Op is Op.Load or Op.FConst or Op.VConst : _ra.Of[v.Num]!.Reg < 0;

    /// <summary>An address as an operand. Uses S0, and for a moment S1.</summary>
    private MemRef Address(Inst p, long off, bool sum = false)
    {
        var m = new MemRef(R.None, off);
        Inst? idx = null, bas = null;
        int scale = 1;
        void Part(Inst x)
        {
            if (_fold.IsFolded(x))
                switch (x.Op)
                {
                    case Op.Const: m.Disp += x.Imm; return;
                    case Op.GlobalAddr when !m.HasReloc:
                        (m.HasReloc, m.Kind, m.Sym) = (true, RelocKind.VarAbs, x.Sym);
                        m.Disp += x.Imm;
                        return;
                    case Op.TlsAddr when !m.HasReloc && Target.Current.Os != Os.Windows:
                        (m.HasReloc, m.Kind, m.Sym, m.Tls) = (true, RelocKind.TlsOff, x.Sym, true);
                        m.Disp += x.Imm;
                        return;
                    case Op.Alloca when m.Base == R.None:
                        m.Base = R.Rsp;
                        m.Disp += _allocaAt[x];
                        return;
                    case Op.Shl when idx == null:
                        idx = x.A!;
                        scale = 1 << (int)x.B!.Imm;
                        return;
                }
            if (bas == null && m.Base == R.None) bas = x;
            else if (idx == null) idx = x;
            else if (bas == null) bas = x;
            else throw new InvalidOperationException($"{_f.Name}: address {p}");
        }
        if ((_fold.IsFolded(p) || sum) && p.Op == Op.Add) { Part(p.A!); Part(p.B!); }
        else Part(p);
        if (bas != null && m.Base != R.None && idx == null) (idx, bas) = (bas, null);
        if (bas != null && m.Base != R.None) throw new InvalidOperationException($"{_f.Name}: address of three parts {p}");
        if (bas != null) m.Base = Use(bas, S0);
        if (idx != null)
        {
            int s = m.Base == S0 ? S1 : S0;
            m.Index = Use(idx, s);
            m.Scale = scale;
            if (m.Index == S1)
            {
                // Both parts came from memory: one register is enough for their sum.
                _a.Lea(S0, new MemRef(S0) { Index = S1, Scale = scale });
                (m.Base, m.Index, m.Scale) = (S0, R.None, 1);
            }
        }
        if (m.Disp is < int.MinValue or > int.MaxValue)
        {
            if (m.Base == S0 || m.Index == S0 || m.HasReloc)
            {
                if (m.HasReloc) throw new CompileError($"error: an address in '{_f.Name}' is out of range");
                long d = m.Disp;
                m.Disp = 0;
                _a.Lea(S0, m);
                _a.MovRIKeepFlags(S1, d);
                _a.Lea(S0, new MemRef(S0) { Index = S1 });
                return new MemRef(S0);
            }
            _a.MovRIKeepFlags(S0, m.Disp);
            if (m.Base == R.None) return new MemRef(S0) { Index = m.Index, Scale = m.Scale };
            if (m.Index != R.None) { _a.Lea(S0, new MemRef(S0) { Index = m.Index, Scale = m.Scale }); }
            return new MemRef(m.Base) { Index = S0 };
        }
        return m;
    }

    /// <summary>The register to compute an integer result in.</summary>
    private int Dst(Inst i) => _ra.Of[i.Num]!.Reg is >= 0 and var r ? r : S1;
    private void Done(Inst i, int r)
    {
        Interval v = _ra.Of[i.Num]!;
        if (v.Reg >= 0 && v.Reg != r) _a.MovRR(v.Reg, r);
        if (v.Slot >= 0)
        {
            bool flags = _flagAt == _a.Pos && _flagReg == r;
            _a.RM(0x89, r, SlotMem(v.Slot), true);
            (_doneAt, _doneSlot, _doneReg) = (_a.Pos, v.Slot, r);
            if (flags) _flagAt = _a.Pos;
        }
    }

    /// <summary>The register that a value without one was just computed in; else -1. Reading its place would wait for the store.</summary>
    private int Held(Inst v) => _doneAt == _a.Pos && !_fold.IsFolded(v = _fold.Value(v)) && _ra.Of[v.Num]!.Slot == _doneSlot ? _doneReg : -1;

    private int _doneAt = -1, _doneSlot, _doneReg;      // a register that still has what was just stored

    private int DstF(Inst i) => _ra.Of[i.Num]!.Reg is >= 0 and var r ? r : F1;
    private void DoneF(Inst i, int r)
    {
        Interval v = _ra.Of[i.Num]!;
        if (v.Reg >= 0 && v.Reg != r) _a.VexRR(1, 0, 0x28, v.Reg, 0, r, l: i.Ty == Ty.V256);
        if (v.Slot >= 0) StoreF(r, SlotMem(v.Slot), i.IsVec ? i.Ty : Ty.F64);
    }

    // ---- moves that happen at once ----

    private readonly record struct Move(int To, int From, Inst? Make, Ty Ty);

    private Move Bring(int to, Inst v) => _fold.IsFolded(_fold.Value(v)) ? new Move(to, -1, v, v.Ty) : new Move(to, LocOf(v), null, v.Ty);

    private void Parallel(List<Move> all)
    {
        var moves = all.Where(m => m.Make == null && m.To != m.From && m.To >= 0).ToList();
        while (moves.Count > 0)
        {
            int k = moves.FindIndex(m => !moves.Exists(o => o.From == m.To));
            if (k >= 0)
            {
                One(moves[k]);
                moves.RemoveAt(k);
                continue;
            }
            // A cycle: one of its values waits in a scratch register.
            Move c = moves[0];
            int t = c.From is >= 16 and < 32 || c.Ty >= Ty.V128 ? 16 + F1 : S1;
            One(new Move(t, c.From, null, c.From >= 100 && c.Ty < Ty.V128 ? Ty.I64 : c.Ty));
            for (int n = 0; n < moves.Count; n++) if (moves[n].From == c.From) moves[n] = moves[n] with { From = t };
        }
        // Constants and addresses read no register, so they come last.
        foreach (Move m in all)
        {
            if (m.Make == null || m.To < 0) continue;
            if (m.To < 16) Into(m.To, m.Make);
            else if (m.To < 32) IntoF(m.To - 16, m.Make);
            else if (m.Ty >= Ty.V128) { IntoF(F0, m.Make); StoreF(F0, SlotMem(m.To - 100), m.Ty); }
            else if (m.Make.Op == Op.FConst)
            {
                _a.MovRIKeepFlags(S0, m.Make.Imm);
                _a.RM(0x89, S0, SlotMem(m.To - 100), true);
            }
            else
            {
                Into(S0, m.Make);
                _a.RM(0x89, S0, SlotMem(m.To - 100), true);
            }
        }
    }

    private void One(Move m)
    {
        bool toV = m.To is >= 16 and < 32, fromV = m.From is >= 16 and < 32;
        if (m.To >= 100)
        {
            MemRef d = SlotMem(m.To - 100);
            Ty t = m.Ty >= Ty.V128 ? m.Ty : Ty.F64;
            if (fromV) StoreF(m.From - 16, d, t);
            else if (m.Ty >= Ty.V128) { LoadF(F0, SlotMem(m.From - 100), t); StoreF(F0, d, t); }
            else if (m.From < 16) _a.RM(0x89, m.From, d, true);
            else
            {
                _a.RM(0x8B, S0, SlotMem(m.From - 100), true);
                _a.RM(0x89, S0, d, true);
            }
        }
        else if (m.From >= 100)
        {
            if (toV) LoadF(m.To - 16, SlotMem(m.From - 100), m.Ty >= Ty.V128 ? m.Ty : Ty.F64);
            else if (_doneAt == _a.Pos && _doneSlot == m.From - 100) _a.MovRR(m.To, _doneReg);
            else _a.RM(0x8B, m.To, SlotMem(m.From - 100), true);
        }
        else if (toV && fromV) _a.VexRR(1, 0, 0x28, m.To - 16, 0, m.From - 16, l: m.Ty == Ty.V256);
        else if (toV) _a.VexRR(1, 1, 0x6E, m.To - 16, 0, m.From, w: true);
        else if (fromV) _a.VexRR(1, 1, 0x7E, m.From - 16, 0, m.To, w: true);
        else _a.MovRR(m.To, m.From);
    }

    // ---- control flow ----

    private Block[] _final = [];

    /// <summary>Finds the blocks that do nothing but jump (most edges need no copies after all): who jumps to one goes on to
    /// where it leads.</summary>
    private void Thread()
    {
        _final = [.. _f.Blocks];
        foreach (Block b in _f.Blocks)
        {
            Block to = b;
            int steps = 0;
            while (steps++ < 16 && Empty(to) is { } n && n != b) to = n;
            // Endless empty loops stay as they are.
            if (steps <= 16 && Empty(to) == null) _final[b.Order] = to;
        }
    }

    private Block? Empty(Block b)
    {
        if (b.Term.Op != Op.Br) return null;
        foreach (Inst i in b.Insts)
            if (!i.IsTerm && (i.Op == Op.Phi || (!_fold.IsFolded(i) && (i.Uses > 0 || i.HasEffect)))) return null;
        Block to = b.Term.Targets![0];
        int at = to.Preds.IndexOf(b);
        if (Loads(b, to)) return null;
        foreach (Inst p in to.Insts)
        {
            if (p.Op != Op.Phi) break;
            if (p.Uses > 0 && p.Args![at] != p && (_fold.IsFolded(_fold.Value(p.Args[at])) || LocOf(p) != LocOf(p.Args[at]))) return null;
        }
        return to;
    }

    private void Jump(Block to, Block? next, int cc = -1)
    {
        if (cc < 0 && to == next) return;
        _jumps.Add((_a.Pos, cc, to));
    }

    private void Terminator(Block b, Inst i, Block? next)
    {
        switch (i.Op)
        {
            case Op.Br:
            {
                Block to = i.Targets![0];
                if (to.Insts[0].Op == Op.Phi)
                {
                    int at = to.Preds.IndexOf(b);
                    var moves = new List<Move>();
                    foreach (Inst p in to.Insts)
                    {
                        if (p.Op != Op.Phi) break;
                        if (p.Uses > 0 && p.Args![at] != p) Tell(moves, b, to, p, p.Args[at]);
                    }
                    Parallel(moves);
                }
                LoadHomes(b, to);
                if (Repeats(b, _final[to.Order], next)) Repeat(_final[to.Order], next); else Jump(_final[to.Order], next);
                break;
            }
            case Op.CondBr:
            {
                Block t = _final[i.Targets![0].Order], e = _final[i.Targets[1].Order];
                if (_fold.IsFolded(i.A!) && i.A!.Op == Op.FEq)
                {
                    Compare(i.A);
                    _jumps.Add((_a.Pos, 0xA, e));
                    _jumps.Add((_a.Pos, 0x5, e));
                    Jump(t, next);
                    break;
                }
                var (cc, parity) = Condition(i.A!);
                if (parity)
                {
                    // Not equal, or unordered.
                    _jumps.Add((_a.Pos, 0xA, t));
                    _jumps.Add((_a.Pos, 0x5, t));
                    Jump(e, next);
                }
                else if (t == next) Jump(e, next, cc ^ 1);
                else
                {
                    Jump(t, next, cc);
                    Jump(e, next);
                }
                break;
            }
            case Op.JumpTable:
            {
                int x = Use(i.A!, S0);
                _a.RM(0xFF, 4, new MemRef(R.None) { Index = x, Scale = 8, HasReloc = true, Kind = RelocKind.TableAbs, Disp = _tables.Count }, false);
                _tables.Add(i.Targets!);
                break;
            }
            case Op.IndirectBr: _a.RR(0xFF, 4, Use(i.A!, S0), false); break;
            case Op.Ret:
                if (i.A != null)
                {
                    if (i.A.Ty is Ty.F32 or Ty.F64) IntoF(0, i.A); else Into(R.Rax, i.A);
                }
                Epilogue();
                break;
            case Op.Unreachable: _a.Byte(0x0F); _a.Byte(0x0B); break;
            default: throw new InvalidOperationException($"{_f.Name}: terminator {i}");
        }
    }

    // The flags show how the value in a register compares with zero: valid when nothing was emitted since.
    private int _flagAt = -1, _flagReg;
    private bool _flagWide, _flagLogic, _keep;

    private void Flags(int reg, bool wide, bool logic) => (_flagAt, _flagReg, _flagWide, _flagLogic) = (_a.Pos, reg, wide, logic);

    /// <summary>test r, r; or the flags as they are. Returns the condition code to use for <paramref name="cc"/>.</summary>
    private int TestZero(int r, bool w, int cc)
    {
        if (_flagAt == _a.Pos && _flagReg == r && _flagWide == w)
        {
            if (_flagLogic || cc is 4 or 5) return cc;
            // Without the overflow: the sign alone.
            if (cc is 0xC or 0xD) return cc - 4;
        }
        _a.RR(0x85, r, r, w);
        return cc;
    }

    private static int Cc(Op o) => o switch
    {
        Op.Eq => 4, Op.Ne => 5, Op.Slt => 0xC, Op.Sge => 0xD, Op.Sle => 0xE, Op.Sgt => 0xF, Op.Ult => 2, Op.Uge => 3, Op.Ule => 6, Op.Ugt => 7,
        _ => throw new InvalidOperationException(o.ToString()),
    };

    /// <summary>Sets the flags for a condition; returns the condition code. For FEq and FNe that is the code of "not equal",
    /// which leaves out the unordered case.</summary>
    private int Compare(Inst c)
    {
        if (_fold.IsFolded(c) && (c.IsCmp || c.IsFCmp)) return CompareNow(c);
        if (Held(c) is >= 0 and var held) return TestZero(held, c.Ty == Ty.I64, 5);
        if (_fold.IsFolded(c) && Folding.Narrow(c)) { CompareNarrow(MemF(c), c.Mem, 0); return 5; }
        if (InMemory(c)) { _a.AluMI(7, MemF(c), 0, c.Ty == Ty.I64); return 5; }
        return TestZero(Use(c, S0), c.Ty == Ty.I64, 5);
    }

    private void CompareNarrow(in MemRef m, Mem size, int c)
    {
        _a.RM(size == Mem.I8 ? 0x80 : 0x83, 7, m, false, prefix: size == Mem.I16 ? 0x66 : 0);
        _a.Byte(c);
    }

    private int CompareNow(Inst c)
    {
        Inst x = c.A!, y = c.B!;
        if (c.IsFCmp)
        {
            // a < b is b > a, whose code is false for a NaN.
            if (c.Op is Op.FLt or Op.FLe) (x, y) = (y, x);
            int pp = x.Ty == Ty.F64 ? 1 : 0;
            byte op = c.Op is Op.FLt or Op.FLe && !c.Signed ? (byte)0x2F : (byte)0x2E;      // comisd: a NaN is invalid
            if (InMemory(y) && y is not { Op: Op.FConst, Imm: 0 } && MemF(y) is { Tls: false } m) _a.VexRM(1, pp, op, UseF(x, F1), 0, m);
            else
            {
                int ry = UseF(y, F0);
                _a.VexRR(1, pp, op, UseF(x, F1), 0, ry);
            }
            return c.Op switch { Op.FLt => 7, Op.FLe => 3, _ => 5 };
        }
        bool w = x.Ty == Ty.I64;
        int cc = Cc(c.Op);
        if (_fold.IsFolded(x) && Folding.Narrow(x))
        {
            MemRef m = MemF(x);
            if (y.IsConst) CompareNarrow(m, x.Mem, (int)y.Imm);
            else _a.RM(x.Mem == Mem.I8 ? 0x38 : 0x39, Use(y, S1), m, false, byteReg: x.Mem == Mem.I8, prefix: x.Mem == Mem.I16 ? 0x66 : 0);
            // What has zeros above is never negative: the order is that of the unsigned ones.
            return x.Signed ? cc : cc switch { 0xC => 2, 0xD => 3, 0xE => 6, 0xF => 7, _ => cc };
        }
        if (x.Op == Op.And && _fold.IsFolded(x))
        {
            Inst p = x.A!, q = x.B!;
            if (q.IsConst && Folding.Fits32(q))
            {
                // The low byte is enough when the sign does not matter and the register has one without a prefix.
                bool low = q.Imm is >= 0 and <= 0xFF && cc is 4 or 5;
                if (InMemory(p))
                {
                    if (low) { _a.RM(0xF6, 0, MemF(p), false); _a.Byte((int)q.Imm); }
                    else { _a.RM(0xF7, 0, MemF(p), w); _a.Int32((int)q.Imm); }
                }
                else
                {
                    int r = Use(p, S0);
                    if (low) { _a.RR(0xF6, 0, r, false, byteReg: r >= 4); _a.Byte((int)q.Imm); }
                    else { _a.RR(0xF7, 0, r, w); _a.Int32((int)q.Imm); }
                }
            }
            else
            {
                if (InMemory(q)) (p, q) = (q, p);
                int r = Use(q, S1);
                if (InMemory(p)) _a.RM(0x85, r, MemF(p), w); else _a.RR(0x85, r, Use(p, S0), w);
            }
            return cc;
        }
        if (y.IsConst && Folding.Fits32(y))
        {
            int held = Held(x);
            if (held < 0 && InMemory(x)) _a.AluMI(7, MemF(x), (int)y.Imm, w);
            else
            {
                int r = held >= 0 ? held : Use(x, S0);
                if (y.Imm == 0) return TestZero(r, w, cc);
                 _a.AluRI(7, r, (int)y.Imm, w);
            }
        }
        else if (InMemory(y))
        {
            MemRef m = MemF(y);
            _a.AluRM(7, Use(x, S1), m, w);
        }
        else if (InMemory(x))
        {
            MemRef m = MemF(x);
            _a.RM(0x39, Use(y, S1), m, w);
        }
        else
        {
            int ry = Use(y, S0);
            _a.AluRR(7, Use(x, S1), ry, w);
        }
        return cc;
    }

    /// <summary>Sets the flags: the condition holds when the code does, or, with Parity, also when the parity flag is set.</summary>
    private (int Cc, bool Parity) Condition(Inst c)
    {
        int cc = Compare(c);
        if (_fold.IsFolded(c))
        {
            if (c.Op == Op.FNe) return (5, true);
            if (c.Op == Op.FEq)
            {
                // Equal and ordered: into one flag. sete, setnp, and.
                _a.RR(0x0F94, 0, S0, false, true);
                _a.RR(0x0F9B, 0, S1, false, true);
                _a.RR(0x84, S1, S0, false, true);
                return (5, false);
            }
        }
        return (cc, false);
    }

    // ---- instructions ----

    private void Load(Inst i, int t)
    {
        MemRef m = Address(i.A!, i.Imm);
        bool w = i.Ty == Ty.I64;
        switch (i.Mem)
        {
            case Mem.I8: if (i.Signed) _a.RM(0x0FBE, t, m, w); else _a.RM(0x0FB6, t, m, false); break;
            case Mem.I16: if (i.Signed) _a.RM(0x0FBF, t, m, w); else _a.RM(0x0FB7, t, m, false); break;
            case Mem.I32: if (i.Signed && w) _a.RM(0x63, t, m, true); else _a.RM(0x8B, t, m, false); break;
            default: _a.RM(0x8B, t, m, true); break;
        }
    }

    private void Store(Inst i)
    {
        Inst v = i.B!;
        MemRef m = Address(i.A!, i.Imm);
        if (_fold.IsFolded(v) && v.Op is >= Op.Add and <= Op.Not) { Update(v, m, i.Mem); return; }
        if (v.Op is Op.Const or Op.FConst)
        {
            long c = v.Imm;
            switch (i.Mem)
            {
                case Mem.I8: _a.RM(0xC6, 0, m, false); _a.Byte((int)c); return;
                case Mem.I16: _a.RM(0xC7, 0, m, false, prefix: 0x66); _a.Byte((int)c); _a.Byte((int)c >> 8); return;
                case Mem.I32 or Mem.F32: _a.RM(0xC7, 0, m, false); _a.Int32((int)c); return;
                default:
                    if (c is >= int.MinValue and <= int.MaxValue) { _a.RM(0xC7, 0, m, true); _a.Int32((int)c); }
                    else { _a.MovRIKeepFlags(S1, c); _a.RM(0x89, S1, m, true); }
                    return;
            }
        }
        if (i.Mem is Mem.F32 or Mem.F64 || v.IsVec) { StoreF(UseF(v, F1), m, v.IsVec ? i.Mem switch { Mem.I32 => Ty.F32, Mem.I64 => Ty.F64, _ => v.Ty } : v.Ty); return; }
        int r = Use(v, S1);
        switch (i.Mem)
        {
            case Mem.I8: _a.RM(0x88, r, m, false, byteReg: true); break;
            case Mem.I16: _a.RM(0x89, r, m, false, prefix: 0x66); break;
            default: _a.RM(0x89, r, m, i.Mem == Mem.I64); break;
        }
    }

    /// <summary>[m] = [m] op b.</summary>
    private void Update(Inst v, in MemRef m, Mem size)
    {
        bool w = size == Mem.I64, one = size == Mem.I8;
        int prefix = size == Mem.I16 ? 0x66 : 0;
        if (v.Op is Op.Neg or Op.Not) { _a.RM(one ? 0xF6 : 0xF7, v.Op == Op.Neg ? 3 : 2, m, w, prefix: prefix); return; }
        if (v.Op == Op.Shl) { _a.RM(0xC1, 4, m, w); _a.Byte((int)v.B!.Imm & (w ? 63 : 31)); return; }
        int n = v.Op switch { Op.Add => 0, Op.Or => 1, Op.And => 4, Op.Sub => 5, _ => 6 };
        if (v.B!.IsConst)
        {
            int c = (int)v.B.Imm;
            if (one) { _a.RM(0x80, n, m, false); _a.Byte(c); }
            else if (c is >= -128 and <= 127) { _a.RM(0x83, n, m, w, prefix: prefix); _a.Byte(c); }
            else if (prefix != 0) { _a.RM(0x81, n, m, false, prefix: prefix); _a.Byte(c); _a.Byte(c >> 8); }
            else { _a.RM(0x81, n, m, w); _a.Int32(c); }
            return;
        }
        int r = Use(v.B, S1);
        _a.RM(n << 3 | (one ? 0 : 1), r, m, w, byteReg: one, prefix: prefix);
    }

    private bool Reads(Inst v, int reg)
    {
        if (!_fold.IsFolded(v)) return _ra.Of[v.Num]!.Reg == reg;
        bool any = false;
        _fold.VisitValue(v, u => any |= _ra.Of[u.Num]!.Reg == reg);
        return any;
    }

    /// <summary>d = a op b through the two-operand form.</summary>
    private void Alu(Inst i, int n, bool commutes)
    {
        Inst a = i.A!, b = i.B!;
        bool w = i.Ty == Ty.I64;
        int d = Dst(i);
        bool constant = b.IsConst && Folding.Fits32(b);
        if (_ra.Of[i.Num] is { Reg: < 0, Slot: >= 0 })
        {
            // Changes its slot in place; the upper half of a narrow one has to stay zero.
            int at = LocOf(i);
            if (commutes && !_fold.IsFolded(_fold.Value(b)) && LocOf(b) == at) (a, b) = (b, a);
            if ((w || !_fold.Extends) && !_fold.IsFolded(_fold.Value(a)) && LocOf(a) == at)
            {
                if (constant) _a.AluMI(n, MemF(a), (int)b.Imm, w); else _a.RM(n << 3 | 1, Use(b, S1), MemF(a), w);
                return;
            }
        }
        if (constant)
        {
            Into(d, a);
            _a.AluRI(n, d, (int)b.Imm, w);
            Flags(d, w, n is 1 or 4 or 6);
            Done(i, d);
            return;
        }
        if (Reads(b, d) && !(RegOf(a) == d))
        {
            if (commutes && RegOf(b) == d) (a, b) = (b, a);
            else d = S1;
        }
        else if (Reads(b, d) && RegOf(b) != d) d = S1;      // the address of b's load
        if (InMemory(b))
        {
            MemRef m = MemF(b);
            Into(d, a);
            _a.AluRM(n, d, m, w);
        }
        else
        {
            int r = Use(b, S0);
            Into(d, a);
            _a.AluRR(n, d, r, w);
        }
        Flags(d, w, n is 1 or 4 or 6);
        Done(i, d);
    }

    private void FloatOp(Inst i, int op, Inst a, Inst b, int pp)
    {
        int d = DstF(i);
        if (InMemory(b) && MemF(b) is { Tls: false } m) _a.VexRM(1, pp, op, d, UseF(a, F1), m);
        else
        {
            int r = UseF(b, F0);
            _a.VexRR(1, pp, op, d, UseF(a, F1), r);
        }
        DoneF(i, d);
    }

    /// <summary>An integer operand that the instruction may read from memory: d = op(rm).</summary>
    private void Unary(Inst i, int op, bool w, int prefix = 0, bool byteReg = false)
    {
        int d = Dst(i);
        _a.RR(op, d, Use(i.A!, S0), w, byteReg, prefix);
        Done(i, d);
    }

    private void Emit(Inst i)
    {
        int at = _a.Pos;
        bool flags = _flagAt == at;
        Make(i);
        // What leaves the flags alone (Into a register with zero does not, and says so).
        if (flags && _flagAt == at && _flagReg is not (S0 or S1) && i.Op is Op.Load or Op.Store or Op.SExt or Op.SExt8 or Op.SExt16 or Op.ZExt8 or Op.ZExt16 or Op.FAdd or Op.FSub or Op.FMul or Op.FDiv
            && !(i.Op == Op.Store && _fold.IsFolded(i.B!) && !Folding.Remat(i.B!)) && (i.Ty == Ty.None || RegOf(i) != _flagReg)) _flagAt = _a.Pos;
    }

    private void Make(Inst i)
    {
        bool w = i.Ty == Ty.I64;
        int pp = i.Ty == Ty.F64 ? 3 : 2;
        switch (i.Op)
        {
            case Op.Load:
                if (RegAlloc.IsFloat(i.Ty)) { int f = DstF(i); LoadF(f, Address(i.A!, i.Imm), i.IsVec ? Moved(i) : i.Ty); DoneF(i, f); }
                else { int d = Dst(i); Load(i, d); Done(i, d); }
                break;
            case Op.Store: Store(i); break;
            case Op.Copy: CopyTo(i); break;
            case Op.Add or Op.Sub when _carries != null && _carries.Contains(i): Alu(i, i.Op == Op.Add ? 0 : 5, i.Op == Op.Add); break;
            case Op.AddC or Op.SubC:
                _keep = true;
                Alu(i, i.Op == Op.AddC ? 2 : 3, i.Op == Op.AddC);
                _keep = false;
                break;
            case Op.Add:
            {
                Inst a = i.A!, b = i.B!;
                int d = Dst(i);
                if (_fold.IsFolded(a) && a.Op == Op.Shl || _fold.IsFolded(b) && b.Op == Op.Shl)
                {
                    MemRef m = Address(i, 0, true);
                    if (w) _a.Lea(d, m); else _a.Lea32(d, m);
                    Done(i, d);
                }
                else if (w && a.Op == Op.Alloca && b.IsConst && Folding.Fits32(b) && _fold.IsFolded(a))
                {
                    _a.Lea(d, new MemRef(R.Rsp, _allocaAt[a] + b.Imm));
                    Done(i, d);
                }
                else if (w && b.Op == Op.GlobalAddr && _fold.IsFolded(b))
                {
                    _a.Lea(d, new MemRef(Use(a, S0), b.Imm) { HasReloc = true, Kind = RelocKind.VarAbs, Sym = b.Sym });
                    Done(i, d);
                }
                else if (b.IsConst && Folding.Fits32(b) && RegOf(a) is >= 0 and var ra && ra != d)
                {
                    if (w) _a.Lea(d, new MemRef(ra, b.Imm)); else _a.Lea32(d, new MemRef(ra, b.Imm));
                    Done(i, d);
                }
                else if (RegOf(a) is >= 0 and var x && RegOf(b) is >= 0 and var y && x != d && y != d)
                {
                    var m = new MemRef(x) { Index = y };
                    if (w) _a.Lea(d, m); else _a.Lea32(d, m);
                    Done(i, d);
                }
                else Alu(i, 0, true);
                break;
            }
            case Op.Sub: Alu(i, 5, false); break;
            case Op.And: if (_fold.IsFolded(i.B!) && i.B!.Op is Op.Not or Op.Neg or Op.Add) Bits(i); else Alu(i, 4, true); break;
            case Op.Or: Alu(i, 1, true); break;
            case Op.Xor: Alu(i, 6, true); break;
            case Op.Mul: Mul(i); break;
            case Op.SDiv or Op.UDiv or Op.SRem or Op.URem or Op.MulHS or Op.MulHU: Divide(i); break;
            case Op.Const: { int d = Dst(i); _a.MovRIKeepFlags(d, i.Imm); Done(i, d); break; }     // see Folding: for a deeper loop
            case Op.Shl or Op.Shr or Op.Sar or Op.Rotl: Shift(i); break;
            case Op.Neg or Op.Not: { int d = Dst(i); Into(d, i.A!); _a.RR(0xF7, i.Op == Op.Neg ? 3 : 2, d, w); if (i.Op == Op.Neg) Flags(d, w, false); Done(i, d); break; }
            case Op.Bswap:
            {
                int d = Dst(i);
                Into(d, i.A!);
                _a.RR(0x0FC8 | d & 7, 0, d, w);
                // RR adds a ModRM byte that bswap does not have.
                _a.Pos--;
                Done(i, d);
                break;
            }
            case Op.Clz: Unary(i, 0x0FBD, w, 0xF3); break;
            case Op.Ctz: Unary(i, 0x0FBC, w, 0xF3); break;
            case Op.Popcnt: Unary(i, 0x0FB8, w, 0xF3); break;
            case Op.SExt:
                if (InMemory(i.A!) && !(i.A!.IsConst)) { int d = Dst(i); _a.RM(0x63, d, MemF(i.A), true); Done(i, d); }
                else Unary(i, 0x63, true);
                break;
            case Op.ZExt or Op.Trunc: { int d = Dst(i); int s = Use(i.A!, S0); _a.RR(0x8B, d, s, false); Done(i, d); break; }
            case Op.SExt8: Unary(i, 0x0FBE, w, byteReg: true); break;
            case Op.ZExt8: Unary(i, 0x0FB6, false, byteReg: true); break;
            case Op.SExt16: Unary(i, 0x0FBF, w); break;
            case Op.ZExt16: Unary(i, 0x0FB7, false); break;
            case >= Op.Eq and <= Op.Uge or Op.FLt or Op.FLe or Op.FEq or Op.FNe: SetCc(i); break;
            case Op.FAdd: FloatOp(i, 0x58, i.A!, i.B!, pp); break;
            case Op.FSub: FloatOp(i, 0x5C, i.A!, i.B!, pp); break;
            case Op.FMul: FloatOp(i, 0x59, i.A!, i.B!, pp); break;
            case Op.FDiv: FloatOp(i, 0x5E, i.A!, i.B!, pp); break;
            case Op.FMin: FloatOp(i, 0x5D, i.A!, i.B!, pp); break;
            case Op.FMax: FloatOp(i, 0x5F, i.A!, i.B!, pp); break;
            case Op.FSqrt: { int d = DstF(i), a = UseF(i.A!, F0); _a.VexRR(1, pp, 0x51, d, a, a); DoneF(i, d); break; }
            case Op.FNeg: { int d = DstF(i); _a.VexRM(1, 0, 0x57, d, UseF(i.A!, F1), Mask(i.Ty, true)); DoneF(i, d); break; }
            case Op.FAbs: { int d = DstF(i); _a.VexRM(1, 0, 0x54, d, UseF(i.A!, F1), Mask(i.Ty, false)); DoneF(i, d); break; }
            case Op.FCopysign:
            {
                int s = UseF(i.B!, F0);
                _a.VexRM(1, 0, 0x54, F0, s, Mask(i.Ty, true));
                int a = UseF(i.A!, F1);
                _a.VexRM(1, 0, 0x54, F1, a, Mask(i.Ty, false));
                int d = DstF(i);
                _a.VexRR(1, 0, 0x56, d, F1, F0);
                DoneF(i, d);
                break;
            }
            case Op.FRound:
            {
                int d = DstF(i), a = UseF(i.A!, F0);
                _a.VexRR(3, 1, i.Ty == Ty.F64 ? 0x0B : 0x0A, d, a, a);
                _a.Byte((int)i.Imm);
                DoneF(i, d);
                break;
            }
            case Op.Fma:
            {
                // F1 = a * b + c
                IntoF(F1, i.A!);
                int c;
                if (InMemory(i.C!)) { c = F0; IntoF(F0, i.C!); } else c = RegOf(i.C!);
                if (InMemory(i.B!))
                {
                    // vfmadd132: F1 = F1 * mem + c
                    MemRef m = MemF(i.B!);
                    _a.VexRM(2, 1, 0x99, F1, c, m, w: i.Ty == Ty.F64);
                }
                else _a.VexRR(2, 1, 0x99, F1, c, RegOf(i.B!), w: i.Ty == Ty.F64);
                DoneF(i, F1);
                break;
            }
            case Op.SIToF:
            {
                int d = DstF(i), s = Use(i.A!, S0);
                _a.VexRR(1, 0, 0x57, d, d, d);
                _a.VexRR(1, pp, 0x2A, d, d, s, w: i.A!.Ty == Ty.I64);
                DoneF(i, d);
                break;
            }
            case Op.UIToF: UnsignedToFloat(i, pp); break;
            case Op.FToSI: { int d = Dst(i); _a.VexRR(1, i.A!.Ty == Ty.F64 ? 3 : 2, 0x2C, d, 0, UseF(i.A, F0), w: w); Done(i, d); break; }
            case Op.FToUI: FloatToUnsigned(i); break;
            case Op.FExt or Op.FTrunc:
            {
                int d = DstF(i), from = i.Op == Op.FExt ? 2 : 3;
                if (i.Op == Op.FExt && _fold.IsFolded(i.A!) && i.A!.Op == Op.Load && MemF(i.A) is { Tls: false } m)
                {
                    _a.VexRR(1, 0, 0x57, d, d, d);
                    _a.VexRM(1, from, 0x5A, d, d, m);
                }
                else { int s = UseF(i.A!, F0); _a.VexRR(1, from, 0x5A, d, s, s); }
                DoneF(i, d);
                break;
            }
            case Op.FBits: { int d = Dst(i), s = UseF(i.A!, F0); _a.VexRR(1, 1, 0x7E, s, 0, d, w: w); Done(i, d); break; }
            case Op.BitsF: { int d = DstF(i), s = Use(i.A!, S0); _a.VexRR(1, 1, 0x6E, d, 0, s, w: i.Ty == Ty.F64); DoneF(i, d); break; }
            case Op.Select: Select(i); break;
            case Op.Call: Call(i); break;
            case Op.Syscall:
            {
                ReadOnlySpan<int> regs = [R.Rax, R.Rdi, R.Rsi, R.Rdx, R.R10, R.R8, R.R9];
                var moves = new List<Move>();
                for (int k = 0; k < i.Args!.Length; k++) moves.Add(Bring(regs[k], i.Args[k]));
                Parallel(moves);
                _a.Byte(0x0F); _a.Byte(0x05);
                if (i.Uses > 0) Done(i, R.Rax);
                break;
            }
            case Op.AsmOp: Asm(i); break;
            case Op.MemCopy: Copy(i.A!, i.B!, i.Imm); break;
            case Op.MemZero: Copy(i.A!, null, i.Imm); break;
            case >= Op.VConst and <= Op.VX86 or Op.VMaskLoad or Op.VMaskStore or Op.VGather or Op.VStr: Vector(i); break;
            case Op.Trap when i.Sym != null: throw new CompileError(i.Sym.Name);
            case Op.X86Int: X86Integer(i, w); break;
            case Op.Trap: _a.Byte(0x0F); _a.Byte(0x0B); break;
            default: throw new InvalidOperationException($"{_f.Name}: no code for {i}");
        }
    }

    /// <summary>~x &amp; y, x &amp; -x, x &amp; x - 1.</summary>
    private void Bits(Inst i)
    {
        bool w = i.Ty == Ty.I64;
        int d = Dst(i);
        Inst a = i.A!, b = i.B!;
        if (b.Op == Op.Not)
        {
            int x = Use(b.A!, S1);
            if (InMemory(a)) _a.VexRM(2, 0, 0xF2, d, x, MemF(a), w: w); else _a.VexRR(2, 0, 0xF2, d, x, Use(a, S0), w: w);
        }
        else
        {
            int n = b.Op == Op.Neg ? 3 : 1;
            if (InMemory(a)) _a.VexRM(2, 0, 0xF3, n, d, MemF(a), w: w); else _a.VexRR(2, 0, 0xF3, n, d, Use(a, S0), w: w);
        }
        Flags(d, w, b.Op == Op.Not);
        Done(i, d);
    }

    private static MemRef Mask(Ty t, bool sign) => new(R.None)
    {
        HasReloc = true, Kind = RelocKind.PoolAbs, Disp = t == Ty.F64 ? sign ? long.MinValue : long.MaxValue : sign ? 0x80000000L : 0x7FFFFFFF,
    };

    private HashSet<Inst>? _carries;        // see Carry
    private int _wideAt = -1;               // here rax has the low half of _wide's product still
    private Inst? _wide;

    private void Mul(Inst i)
    {
        bool w = i.Ty == Ty.I64;
        Inst a = i.A!, b = i.B!;
        int d = Dst(i);
        if (w && _wideAt == _a.Pos && _wide is { } h && (h.A == a && h.B == b || h.A == b && h.B == a)) { Done(i, R.Rax); return; }
        if (b.IsConst && Folding.Fits32(b))
        {
            int s = Use(a, S0), c = (int)b.Imm;
            if (c is 3 or 5 or 9)
            {
                var m = new MemRef(s) { Index = s, Scale = c - 1 };
                if (w) _a.Lea(d, m); else _a.Lea32(d, m);
            }
            else if (c is >= -128 and <= 127) { _a.RR(0x6B, d, s, w); _a.Byte(c); }
            else { _a.RR(0x69, d, s, w); _a.Int32(c); }
            Done(i, d);
            return;
        }
        if (Reads(b, d))
        {
            if (RegOf(b) == d && !InMemory(b)) { if (RegOf(a) != d) (a, b) = (b, a); }
            else d = S1;
        }
        if (InMemory(b))
        {
            if (Reads(b, d)) d = S1;
            MemRef m = MemF(b);
            Into(d, a);
            _a.RM(0x0FAF, d, m, w);
        }
        else
        {
            int r = Use(b, S0);
            Into(d, a);
            _a.RR(0x0FAF, d, r, w);
        }
        Done(i, d);
    }

    private void Divide(Inst i)
    {
        bool w = i.Ty == Ty.I64;
        // The other operand must be out of the way of rax and rdx.
        int r = Use(i.B!, S0);
        if (r is R.Rax or R.Rdx) { _a.MovRR(S0, r); r = S0; }
        Into(R.Rax, i.A!);
        switch (i.Op)
        {
            case Op.SDiv or Op.SRem:
                if (w) _a.Byte(0x48);
                _a.Byte(0x99);
                _a.RR(0xF7, 7, r, w);
                break;
            case Op.UDiv or Op.URem:
                _a.RR(0x33, R.Rdx, R.Rdx, false);
                _a.RR(0xF7, 6, r, w);
                break;
            default: _a.RR(0xF7, i.Op == Op.MulHS ? 5 : 4, r, w); break;
        }
        Done(i, i.Op is Op.SDiv or Op.UDiv ? R.Rax : R.Rdx);
        if (i.Op == Op.MulHU && w && RegOf(i) != R.Rax) (_wideAt, _wide) = (_a.Pos, i);
    }

    private void Shift(Inst i)
    {
        bool w = i.Ty == Ty.I64;
        int d = Dst(i);
        if (i.B!.IsConst)
        {
            int n = (int)i.B.Imm & (w ? 63 : 31);
            if (i.Op == Op.Shl && n is >= 1 and <= 3 && RegOf(i.A!) is >= 0 and var s && s != d)
            {
                MemRef m = n == 1 ? new MemRef(s) { Index = s } : new MemRef(R.None) { Index = s, Scale = 1 << n };
                if (w) _a.Lea(d, m); else _a.Lea32(d, m);
            }
            else
            {
                Into(d, i.A!);
                if (n != 0) _a.ShiftI(i.Op switch { Op.Shl => 4, Op.Shr => 5, Op.Sar => 7, _ => 0 }, d, n, w);
                if (n != 0 && i.Op != Op.Rotl) Flags(d, w, false);
            }
            Done(i, d);
            return;
        }
        if (i.Op == Op.Rotl)
        {
            Into(S1, i.A!);
            Into(R.Rcx, i.B);
            _a.RR(0xD3, 0, S1, w);
            Done(i, S1);
            return;
        }
        int c = Use(i.B, S0);
        // shlx 66, shrx F2, sarx F3
        int pp = i.Op == Op.Shl ? 1 : i.Op == Op.Shr ? 3 : 2;
        if (InMemory(i.A!) && !i.A!.IsConst) _a.VexRM(2, pp, 0xF7, d, c, MemF(i.A), w: w);
        else _a.VexRR(2, pp, 0xF7, d, c, Use(i.A!, S1), w: w);
        Done(i, d);
    }

    private void SetCc(Inst i)
    {
        int cc = CompareNow(i);
        int d = Dst(i);
        if (i.Op is Op.FEq or Op.FNe)
        {
            _a.RR(i.Op == Op.FEq ? 0x0F94 : 0x0F95, 0, S1, false, true);
            _a.RR(i.Op == Op.FEq ? 0x0F9B : 0x0F9A, 0, S0, false, true);
            _a.AluRR(i.Op == Op.FEq ? 4 : 1, S1, S0, false);
            _a.RR(0x0FB6, d, S1, false, true);
        }
        else
        {
            _a.RR(0x0F90 | cc, 0, d, false, true);
            _a.RR(0x0FB6, d, d, false, true);
        }
        Done(i, d);
    }

    private void Select(Inst i)
    {
        SelectNow(i);
        _keep = false;
    }

    private void SelectNow(Inst i)
    {
        Inst yes = i.B!, no = i.C!;
        if (i.Ty is Ty.F32 or Ty.F64)
        {
            var (fc, fp) = Condition(i.A!);
        _keep = true;
            // F1 = no; if (cond) F1 = yes. Loads and moves of vector registers leave the flags alone; zero is xorps, which does too.
            IntoF(F1, no);
            if (fp) { _a.Byte(0x7A); _a.Byte(2); }      // jp over the next jump
            _a.Byte(0x70 | fc ^ 1);
            _a.Byte(0);
            int at = _a.Pos;
            IntoF(F1, yes);
            Here(at);
            DoneF(i, F1);
            return;
        }
        bool w = i.Ty == Ty.I64;
        var (cc, parity) = Condition(i.A!);
        _keep = true;
        int d = Dst(i);
        if (RegOf(yes) == d && d != S1)
        {
            // d already holds the value for yes: replace it by the other one unless the condition holds.
            if (!parity)
            {
                if (InMemory(no) && !_fold.IsFolded(no)) _a.RM(0x0F40 | cc ^ 1, d, MemF(no), w);
                else _a.RR(0x0F40 | cc ^ 1, d, Use(no, S0), w);
                Done(i, d);
                return;
            }
            d = S1;
        }
        Into(d, no);
        if (InMemory(yes) && !_fold.IsFolded(yes))
        {
            _a.RM(0x0F40 | cc, d, MemF(yes), w);
            if (parity) _a.RM(0x0F4A, d, MemF(yes), w);
        }
        else
        {
            int r = Use(yes, S0);
            _a.RR(0x0F40 | cc, d, r, w);
            if (parity) _a.RR(0x0F4A, d, r, w);
        }
        Done(i, d);
    }

    private void UnsignedToFloat(Inst i, int pp)
    {
        int d = DstF(i);
        if (i.A!.Ty == Ty.I32)
        {
            _a.RR(0x8B, S0, Use(i.A, S0), false);
            _a.VexRR(1, 0, 0x57, d, d, d);
            _a.VexRR(1, pp, 0x2A, d, d, S0, w: true);
            DoneF(i, d);
            return;
        }
        int s = Use(i.A, S1);
        _a.VexRR(1, 0, 0x57, d, d, d);
        _a.RR(0x85, s, s, true);
        int big = JumpForward(0x8);                     // js
        _a.VexRR(1, pp, 0x2A, d, d, s, w: true);
        int end = JumpForward(-1);
        Here(big);
        // Halve, keeping the lost bit sticky; convert; double.
        _a.MovRR(S0, s);
        _a.ShiftI(5, S0, 1, true);
        _a.MovRR(S1, s);
        _a.AluRI(4, S1, 1, false);
        _a.AluRR(1, S0, S1, true);
        _a.VexRR(1, pp, 0x2A, d, d, S0, w: true);
        _a.VexRR(1, pp, 0x58, d, d, d);
        Here(end);
        DoneF(i, d);
    }

    private void FloatToUnsigned(Inst i)
    {
        Ty t = i.A!.Ty;
        int pp = t == Ty.F64 ? 3 : 2, d = Dst(i);
        int s = UseF(i.A, F1);
        MemRef two63 = new(R.None) { HasReloc = true, Kind = RelocKind.PoolAbs, Disp = t == Ty.F64 ? BitConverter.DoubleToInt64Bits(9223372036854775808.0) : BitConverter.SingleToInt32Bits(9223372036854775808f) };
        _a.VexRM(1, t == Ty.F64 ? 1 : 0, 0x2E, s, 0, two63);
        int big = JumpForward(3);                       // jae
        _a.VexRR(1, pp, 0x2C, d, 0, s, w: true);
        int end = JumpForward(-1);
        Here(big);
        _a.VexRM(1, pp, 0x5C, F0, s, two63);
        _a.VexRR(1, pp, 0x2C, d, 0, F0, w: true);
        _a.RR(0x0FBA, 7, d, true);                      // btc d, 63
        _a.Byte(63);
        Here(end);
        Done(i, d);
    }

    private int JumpForward(int cc)
    {
        _a.Byte(cc < 0 ? 0xEB : 0x70 | cc);
        _a.Byte(0);
        return _a.Pos;
    }

    private void Here(int from) => _a.Code[from - 1] = checked((byte)(sbyte)(_a.Pos - from));

    // ---- calls ----

    private void Call(Inst i, bool tail = false)
    {
        Inst[] args = i.Args!;
        Span<Ty> tys = args.Length <= 64 ? stackalloc Ty[args.Length] : new Ty[args.Length];
        for (int k = 0; k < tys.Length; k++) tys[k] = args[k].Ty;
        var moves = new List<Move>();
        for (int k = 0; k < args.Length; k++)
        {
            bool fl = tys[k] is Ty.F32 or Ty.F64;
            int r = RegAlloc.ArgReg(tys, k);
            if (r >= 0) { moves.Add(Bring(fl ? 16 + r : r, args[k])); continue; }
            var m = new MemRef(R.Rsp, StackBytes(tys[..k]));
            if (fl) StoreF(UseF(args[k], F0), m, Ty.F64);
            else _a.RM(0x89, Use(args[k], S0), m, true);
        }
        if (i.Fn == null) moves.Add(Bring(R.Rax, i.A!));
        Parallel(moves);
        if (tail) { Epilogue(i); return; }
        if (i.Fn is { Asm: { Inline: true } asm }) _a.Bytes(asm.Bytes.AsSpan(0, asm.Bytes.Length - 1));
        else if (i.Fn != null) _a.Call(i.Fn);
        else _a.CallR(R.Rax);
        if (i.Uses == 0) return;
        if (i.Ty is Ty.F32 or Ty.F64) DoneF(i, 0); else Done(i, R.Rax);
    }

    private void Asm(Inst i)
    {
        int kind = (int)(i.Imm & 255), size = (int)(i.Imm >> 8);
        if (kind == AsmKind.Barrier)
        {
            if (i.Uses > 0) { int d = Dst(i); _a.MovRI(d, 0); Done(i, d); }
            return;
        }
        var moves = new List<Move>();
        if (i.Args != null)
        {
            ReadOnlySpan<int> regs = [R.Rax, R.Rdi, R.Rsi, R.Rdx];
            for (int k = 0; k < i.Args.Length; k++) moves.Add(Bring(regs[k], i.Args[k]));
        }
        else
        {
            moves.Add(Bring(R.Rax, i.A!));
            moves.Add(Bring(R.Rdi, i.B!));
            moves.Add(Bring(R.Rsi, i.C!));
        }
        Parallel(moves);
        switch (kind)
        {
            case AsmKind.ReturnAddr:
                if (_realign) { _a.RM(0x8B, R.Rax, new MemRef(R.Rsp, _saveAt), true); _a.RM(0x8B, R.Rax, new MemRef(R.Rax, 8 * BitOperations.PopCount(_ra.UsedSaved)), true); }
                else _a.RM(0x8B, R.Rax, new MemRef(R.Rsp, _frame + 8 * BitOperations.PopCount(_ra.UsedSaved)), true);
                break;
            case AsmKind.FrameAddr: _a.Lea(R.Rax, new MemRef(R.Rsp)); break;
            default: AsmBytes.Emit(_a, kind, size, _f.Name); break;
        }
        if (i.Uses > 0) Done(i, R.Rax);
    }

    // ---- memory ----

    /// <summary>Copies a small fixed number of bytes, or zeroes them.</summary>
    private void Copy(Inst to, Inst? from, long n)
    {
        if (n <= 0) return;
        MemRef d = Address(to, 0), s = default;
        if (d.Tls) d = new MemRef(Use(to, S0));
        if (from != null)
        {
            // S0 may hold the first address already.
            if (_fold.IsFolded(from) && from.Op is Op.GlobalAddr or Op.Alloca) s = Address(from, 0);
            else s = new MemRef(Use(from, d.Base == S0 ? S1 : S0));
        }
        if (from == null) _a.VexRR(1, 0, 0x57, F0, F0, F0);
        long at = 0;
        void Chunk(long off, int size)
        {
            MemRef dm = d, sm = s;
            dm.Disp += off;
            sm.Disp += off;
            if (size >= 16)
            {
                if (from != null) _a.VexRM(1, 0, 0x10, F0, 0, sm, l: size == 32);
                _a.VexRM(1, 0, 0x11, F0, 0, dm, l: size == 32);
                return;
            }
            if (size == 8)
            {
                if (from != null) LoadF(F0, sm, Ty.F64);
                StoreF(F0, dm, Ty.F64);
                return;
            }
            if (size == 4)
            {
                if (from != null) LoadF(F0, sm, Ty.F32);
                StoreF(F0, dm, Ty.F32);
                return;
            }
            if (from == null)
            {
                _a.RM(size == 1 ? 0xC6 : 0xC7, 0, dm, false, prefix: size == 2 ? 0x66 : 0);
                _a.Byte(0);
                if (size == 2) _a.Byte(0);
                return;
            }
            // vpinsr and vpextr: no integer register is free.
            if (size == 2)
            {
                _a.VexRM(1, 1, 0xC4, F0, F0, sm);
                _a.Byte(0);
                _a.VexRM(3, 1, 0x15, F0, 0, dm);
                _a.Byte(0);
            }
            else
            {
                _a.VexRM(3, 1, 0x20, F0, F0, sm);
                _a.Byte(0);
                _a.VexRM(3, 1, 0x14, F0, 0, dm);
                _a.Byte(0);
            }
        }
        // A small struct was most often just written word by word: one load of several such words waits until all are in the cache.
        if (from != null && n <= 32) for (; n - at >= 8; at += 8) Chunk(at, 8);
        for (; n - at >= 32; at += 32) Chunk(at, 32);
        foreach (int size in (ReadOnlySpan<int>)[16, 8, 4, 2, 1])
        {
            if (n - at >= size) { Chunk(at, size); at += size; }
        }
    }

    // ---- the end ----

    /// <summary>Puts the jumps in, each as short as its distance allows.</summary>
    private FuncCode Finish()
    {
        int n = _jumps.Count;
        var isLong = new bool[n];
        int[] shift = ArrayPool<int>.Shared.Rent(n + 1);
        for (bool changed = true; changed;)
        {
            changed = false;
            shift[0] = 0;
            for (int j = 0; j < n; j++) shift[j + 1] = shift[j] + (isLong[j] ? _jumps[j].Cc < 0 ? 5 : 6 : 2);
            for (int j = 0; j < n; j++)
            {
                if (isLong[j]) continue;
                int to = _jumps[j].To.Order;
                long dist = (long)_blockAt[to] + shift[_blockJump[to]] - (_jumps[j].At + shift[j + 1]);
                if (dist is < -128 or > 127) { isLong[j] = true; changed = true; }
            }
        }
        var code = new byte[_a.Pos + shift[n]];
        int src = 0, dst = 0;
        for (int j = 0; j < n; j++)
        {
            var (at, cc, block) = _jumps[j];
            _a.Code.AsSpan(src, at - src).CopyTo(code.AsSpan(dst));
            dst += at - src;
            src = at;
            int to = block.Order, len = shift[j + 1] - shift[j];
            int dist = _blockAt[to] + shift[_blockJump[to]] - (at + shift[j + 1]);
            if (!isLong[j]) { code[dst] = (byte)(cc < 0 ? 0xEB : 0x70 | cc); code[dst + 1] = (byte)dist; }
            else
            {
                if (cc < 0) code[dst] = 0xE9; else { code[dst] = 0x0F; code[dst + 1] = (byte)(0x80 | cc); }
                BitConverter.TryWriteBytes(code.AsSpan(dst + len - 4), dist);
            }
            dst += len;
        }
        _a.Code.AsSpan(src, _a.Pos - src).CopyTo(code.AsSpan(dst));
        var relocs = _a.Relocs.ToArray();
        for (int k = 0, j = 0; k < relocs.Length; k++)
        {
            while (j < n && _jumps[j].At <= relocs[k].At) j++;
            relocs[k].At += shift[j];
        }
        int Place(Block b) => b.Order < 0 || b.Order >= _f.Blocks.Count || _f.Blocks[b.Order] != b ? 0 : _blockAt[_final[b.Order].Order] + shift[_blockJump[_final[b.Order].Order]];
        var result = new FuncCode
        {
            Frame = _frame, Spills = _ra.Slots,
            Name = _f.Name, Fn = _f.Source, Code = code, Relocs = relocs,
            Tables = [.. _tables.Select(t => t.Select(Place).ToArray())],
            Labels = [.. _f.LabelBlocks.Select(b => b == null ? 0 : Place(b))],
        };
        if (_dbg != null)
        {
            for (int k = 0; k < _dbg.Lines.Count; k++) _dbg.Lines[k] = (_dbg.Lines[k].At + shift[_dbgLines[k]], _dbg.Lines[k].Pos);
            for (int k = 0; k < _dbg.Frame.Count; k++) _dbg.Frame[k] = _dbg.Frame[k] with { At = _dbg.Frame[k].At + shift[_dbgFrame[k]] };
            if (_f.DebugVars != null) foreach (var (v, slot, through) in _f.DebugVars) if (_allocaAt.TryGetValue(slot, out long off)) _dbg.Vars.Add((v, off, through));
            result.Debug = _dbg;
        }
        ArrayPool<int>.Shared.Return(shift);
        return result;
    }
}
