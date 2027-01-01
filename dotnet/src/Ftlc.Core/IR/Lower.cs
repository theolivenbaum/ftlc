using System.Numerics;
using System.Runtime.InteropServices;
using Ftlc.Front;
using Ftlc.Support;

namespace Ftlc.IR;

/// <summary>Typed trees to IR, one function at a time. Locals are allocas; memory-class values (structs, long double,
/// __int128) are represented by their address.</summary>
public sealed partial class Lower
{
    private readonly SourceMap _map;
    private readonly Func<string, Func> _runtime;
    private Block? _jump;       // the computed gotos of the function
    private Inst? _jumpTo;
    private Function _f = null!;
    private Func _src = null!;
    private Block _b = null!;
    /// <summary>-fwrapv; -fno-strict-aliasing.</summary>
    public bool Wrapv, AnyAlias;
    public required Func<string, Var> RuntimeVar { get; init; }
    private bool _wraps;            // now: atomic arithmetic wraps too
    private Inst? _sret;
    private Inst? _allocaMark;
    private int _allocas;

    private sealed class Scope
    {
        public Block? Break, Continue;
        public Clean? Due;
        public Stmt? Vla;           // a block with variable-length arrays or cleanups
        /// <summary>Those declared so far: the stack before an array, what runs on the way out.</summary>
        public List<(Inst? Mark, Expr? Cleanup)> Live = [];
    }

    private readonly Stack<Scope> _scopes = new();

    /// <summary>-g: instructions carry the position they come from.</summary>
    public bool Debug { get; init; }
    /// <summary>-g without optimization: also where variables are.</summary>
    public bool DebugVars { get; init; }

    public Lower(SourceMap map, Func<string, Func> runtime, Func<string, Var>? libVar = null, Func<string, Func>? libFunc = null) => (_map, _runtime, _libVar, _libFunc) = (map, runtime, libVar, libFunc);

    private CompileError Unsupported(int pos, string what) => _map.Error(pos, $"FTLC does not support {what} yet (C# port)");

    public static Ty TyOf(CType t) => t.Kind switch
    {
        TypeKind.Void => Ty.None,
        TypeKind.Float => Ty.F32,
        TypeKind.Double => Ty.F64,
        TypeKind.LDouble when !t.IsX87 => Ty.F64,
        TypeKind.Float16 or TypeKind.BFloat16 => Ty.F32,
        // Addresses have 64 bits in the IR whatever they take in memory.
        _ => t.IsMemory || t.IsPtr ? Ty.I64 : t.Size <= 4 && t.Kind != TypeKind.Func ? Ty.I32 : Ty.I64,
    };

    private static Mem MemOf(CType t) => t.Kind switch
    {
        TypeKind.Float => Mem.F32,
        TypeKind.Double or TypeKind.LDouble => Mem.F64,
        _ => t.Size switch { 1 => Mem.I8, 2 => Mem.I16, 4 => Mem.I32, _ => Mem.I64 },
    };

    // ---- building ----

    private Inst Emit(Op op, Ty ty, Inst? a = null, Inst? b = null, Inst? c = null, long imm = 0) =>
        _b.Add(new Inst(op, ty) { A = a, B = b, C = c, Imm = imm, Volatile = Rounding && op is (>= Op.FAdd and <= Op.FDiv) or Op.FSqrt or Op.Fma or Op.SIToF or Op.UIToF or Op.FTrunc || (Rounding && op == Op.FRound && (imm & 4) != 0) });

    private Inst I32(long v) => Emit(Op.Const, Ty.I32, imm: (int)v);
    private Inst I64(long v) => Emit(Op.Const, Ty.I64, imm: v);
    private Inst Int(Ty t, long v) => t == Ty.I32 ? I32(v) : I64(v);

    private Inst Float(Ty t, double v) =>
        Emit(Op.FConst, t, imm: t == Ty.F32 ? (int)FloatFormat.Bits64(v, CType.Float) : BitConverter.DoubleToInt64Bits(v));

    private Block NewBlock() => _f.NewBlock();

    private void Go(Block to)
    {
        if (!_b.Closed) _b.Add(new Inst(Op.Br, Ty.None) { Targets = [to] });
    }

    private void Start(Block b) => _b = b;

    private void CondGo(Inst c, Block t, Block f)
    {
        if (!_b.Closed) _b.Add(new Inst(Op.CondBr, Ty.None) { A = c, Targets = [t, f] });
    }

    private Inst Alloca(long size, int align)
    {
        var i = new Inst(Op.Alloca, Ty.I64) { Imm = size, Align = Math.Max(align, 1), Block = _f.Entry };
        _f.Entry.Insts.Insert(_allocas++, i);
        return i;
    }

    private Inst Offset(Inst a, long off) => off == 0 ? a : Emit(Op.Add, Ty.I64, a, I64(off));

    private Inst Load(Inst addr, CType t, long off = 0, byte tag = 0)
    {
        if (Atomic(t)) return AtomicLoad(Offset(addr, off), t);
        if (t.IsMemory) return Offset(addr, off);
        if (t.IsHalf) return LoadHalf(addr, t, off);
        if (t.IsPtr) return LoadPtr(addr, off, t.Volatile, tag);
        Inst i = Emit(Op.Load, TyOf(t), addr, imm: off);
        i.Mem = MemOf(t);
        i.Signed = t.IsInteger && !t.IsUnsigned;
        i.Volatile = t.Volatile;
        i.Tag = tag;
        return i;
    }

    private void Store(Inst addr, Inst v, CType t, long off = 0, byte tag = 0)
    {
        if (t.IsMemory)
        {
            Copy(Offset(addr, off), v, t.Size);
            return;
        }
        if (t.IsHalf) { StoreHalf(addr, v, t, off); return; }
        if (t.IsPtr && t.Size == 4) v = Emit(Op.Trunc, Ty.I32, v);
        Inst i = Emit(Op.Store, Ty.None, addr, v, imm: off);
        i.Mem = MemOf(t);
        i.Volatile = t.Volatile;
        i.Tag = tag;
    }

    private Inst LoadPtr(Inst addr, long off = 0, bool isVolatile = false, byte tag = 0)
    {
        bool narrow = Ftlc.Target.Current.PtrSize == 4;
        Inst i = Emit(Op.Load, narrow ? Ty.I32 : Ty.I64, addr, imm: off).With(narrow ? Mem.I32 : Mem.I64);
        i.Volatile = isVolatile;
        i.Tag = tag;
        return narrow ? Emit(Op.ZExt, Ty.I64, i) : i;
    }

    private void Copy(Inst to, Inst from, long size)
    {
        if (size <= 0 || to == from) return;
        if (size > 256) CallRuntime("memcpy", to, from, I64(size));
        else Emit(Op.MemCopy, Ty.None, to, from, imm: size);
    }

    /// <summary>The class of types that an access goes through, for alias analysis; 0: may be anything. Two different ones never
    /// touch the same object. A union on the way, or a cast in the expression itself, is respected.</summary>
    private byte TagOf(Expr e)
    {
        CType t = e.Ty;
        if (AnyAlias || _src.Runtime || t.Q is not (Quals.None or Quals.Const or Quals.Restrict or Quals.Const | Quals.Restrict)) return 0;
        byte tag = TagOf(t);
        for (Expr x = e; tag != 0;)
        {
            if (x.Kind == ExprKind.Member)
            {
                if (x.A!.Ty.Struct is not { IsUnion: false } s || Anonymous(s, x.Fld!)) return 0;
                x = x.A;
                continue;
            }
            if (x.Kind != ExprKind.Deref) break;
            Expr p = x.A!;
            for (;;)
            {
                if (p.Kind is ExprKind.Add or ExprKind.Sub) p = p.A!.Ty.IsPtr ? p.A : p.B!;
                else if (p.Kind == ExprKind.Cast && p.Ty.IsPtr)
                {
                    if (!p.A!.Ty.IsPtr || TagOf(p.A.Ty.Base!) != TagOf(p.Ty.Base!)) return 0;
                    p = p.A;
                }
                else break;
            }
            if (p.Kind is not (ExprKind.Decay or ExprKind.AddrOf)) break;
            x = p.A!;
        }
        return tag;
    }

    // A member of an anonymous union is found in the struct around it.
    private static bool Anonymous(StructDef s, Field f)
    {
        foreach (Field g in s.Fields) if (ReferenceEquals(f, g)) return false;
        return true;
    }

    private static byte TagOf(CType t) => t.Kind switch
    {
        TypeKind.Short or TypeKind.UShort => 1, TypeKind.Int or TypeKind.UInt => 2,
        TypeKind.Long or TypeKind.ULong or TypeKind.LLong or TypeKind.ULLong => 3,
        TypeKind.Float => 4, TypeKind.Double => 5, TypeKind.Ptr => 6, _ => 0,
    };

    private Inst Temp(CType t) => Alloca(t.Size, t.Align);

    private static bool HasLabel(Stmt? s) => s != null && (s.Kind is StmtKind.Label or StmtKind.Case or StmtKind.Default
        || HasLabel(s.Init) || HasLabel(s.Body) || HasLabel(s.Else) || (s.Items != null && s.Items.Exists(HasLabel)));

    // ---- functions ----

    public Function Run(Func src)
    {
        _src = src;
        _wraps = Wrapv;
        CType ret = src.Ty.Base!;
        _ub = Checks.On != 0 && !src.Runtime && !src.NoSanitize;
        _f = new Function { Name = src.Name, Source = src, NoPromote = src.CallsSetjmp, HasLabels = src.HasLabelAddr, LabelBlocks = new Block?[src.AddrLabels.Count], Debug = Debug && !src.Runtime, Rounding = Rounding, Pos = src.Pos };
        _scopes.Clear();
        _labelScopes = null;
        _allocas = 0;
        _sret = _allocaMark = null;
        ResetCxx();
        (_jump, _jumpTo) = (null, null);
        _b = _f.NewBlock();
        foreach (LabelDef l in src.AddrLabels) _f.LabelBlocks[l.AddrId] = LabelBlock(l);
        var ps = new List<Ty>();
        bool memRet = InMemory(ret);
        _result = memRet ? null : ResultPart(ret);
        _f.Ret = memRet ? Ty.None : _result is { } part ? TyOf(Held(part.Ty)) : TyOf(ret);
        Inst Arg(Ty t)
        {
            ps.Add(t);
            return Emit(Op.Arg, t, imm: ps.Count - 1);
        }
        if (memRet) _sret = Arg(Ty.I64);
        else if (_result != null) _sret = Temp(ret);
        Inst? va = src.VaPtr != null ? Arg(Ty.I64) : null;
        var args = new List<Inst[]>();
        foreach (Var p in src.Params) args.Add(PartsOf(p.Ty) is { } parts ? Array.ConvertAll(parts, x => Arg(TyOf(Held(x.Ty)))) : [Arg(TyOf(p.Ty))]);
        // Whoever calls passes chars and shorts extended: so do the conventions of these systems, or all compilers for them. (The
        // runtime is also called from here, with ints.)
        if (!src.Runtime && !src.Ty.OldStyle && !src.Ty.NoProto && Ftlc.Target.Current is { Os: Os.Linux or Os.MacOS } to && (to.Arch == Arch.X64 || to.Os == Os.MacOS || src.Static))
            for (int k = 0; k < args.Count; k++)
                if (src.Params[k].Ty is { IsInteger: true, Bits: 0, Size: 1 or 2 } t && args[k] is [{ Ty: Ty.I32 } x]) (x.Nsw, x.Mem, x.Signed) = (true, MemOf(t), !t.IsUnsigned);
        for (int k = 0; k < args.Count; k++)
        {
            Var p = src.Params[k];
            if (PartsOf(p.Ty) is { } parts)
            {
                p.Slot = Alloca(p.Ty.Size, Math.Max(p.Ty.Align, p.Align));
                for (int n = 0; n < parts.Length; n++) StorePart(p.Slot, parts[n], args[k][n]);
                continue;
            }
            // A memory-class parameter arrives as the address of a copy that is the callee's.
            if (p.Ty.IsMemory)
            {
                p.Slot = args[k][0];
                if (!DebugVars || !_f.Debug) continue;
                Inst at = Alloca(8, 8);
                Emit(Op.Store, Ty.None, at, args[k][0]).With(Mem.I64);
                (_f.DebugVars ??= []).Add((p, at, 0));
                continue;
            }
            p.Slot = Alloca(p.Ty.Size, Math.Max(p.Ty.Align, p.Align));
            // It arrives rounded: a signaling NaN stays one.
            if (p.Ty.Kind == TypeKind.BFloat16) { Emit(Op.Store, Ty.None, p.Slot, Emit(Op.Shr, Ty.I32, Emit(Op.FBits, Ty.I32, args[k][0]), I32(16))).With(Mem.I16); continue; }
            Store(p.Slot, args[k][0], p.Ty.Unq);
        }
        if (va != null)
        {
            src.VaPtr!.Slot = Alloca(8, 8);
            Store(src.VaPtr.Slot, va, src.VaPtr.Ty);
        }
        foreach (Var v in src.Locals) v.Slot = null;
        if (src.UsesVla || src.UsesAlloca) _allocaMark = CallRuntime("__ftl_alloca_mark");
        Statement(src.Body!);
        if (src.X is { Post: { } post }) Postconditions(post);
        if (!_b.Closed)
        {
            _f.Pos = src.End;
            // Falling off the end: 0 for main; otherwise the caller must not use the value.
            Release();
            Return(null);
        }
        EmitPads();
        foreach (Block b in _f.Blocks) if (!b.Closed) b.Add(new Inst(Op.Unreachable, Ty.None));
        _f.Params = [.. ps];
        src.Passed = (_f.Params, _f.Ret);
        if (DebugVars && _f.Debug) DescribeVars();
        _f.Rebuild();
        return _f;
    }

    private void DescribeVars()
    {
        List<(Var V, Inst Slot, long Through)> copies = _f.DebugVars ?? [], all = [];
        foreach (Var v in _src.Params.Concat(_src.Locals))
        {
            if (v.Name.Length == 0 || !(char.IsAsciiLetter(v.Name[0]) || v.Name[0] == '_') || v.Name.StartsWith("__", StringComparison.Ordinal) || v.Name == "vla.n") continue;
            if (copies.FindIndex(c => c.V == v) is >= 0 and var k) all.Add(copies[k]);
            else if (v.Slot is { Op: Op.Alloca } slot) all.Add((v, slot, v.Ty.IsVla ? 0 : -1));
        }
        _f.DebugVars = all;
    }

    private void Release()
    {
        if (_allocaMark != null) CallRuntime("__ftl_alloca_release", _allocaMark);
    }

    /// <summary>What nobody defines, and where it is first used.</summary>
    public Dictionary<Var, (Func User, int Pos)> UndefinedVars { get; } = [];
    public Dictionary<Func, (Func User, int Pos)> UndefinedFuncs { get; } = [];

    private Inst SlotOf(Var v)
    {
        if (v.Slot != null) return v.Slot;
        return v.Slot = v.Ty.IsVla ? Alloca(8, 8) : Alloca(v.Ty.Size, Math.Max(v.Ty.Align, v.Align));
    }

    private Inst VarAddr(Var v)
    {
        if (v.Place != null) return Addr(v.Place);
        if (!v.Global) return v.Ty.IsVla ? Emit(Op.Load, Ty.I64, SlotOf(v)).With(Mem.I64) : SlotOf(v);
        v = v.Resolved;
        if (v is { Defined: false, Data: null, Weak: true }) return I64(0);
        if (!v.Defined && v.Data == null) UndefinedVars.TryAdd(v, (_src, _f.Pos));
        Inst i = Emit(v.Tls ? Op.TlsAddr : Op.GlobalAddr, Ty.I64);
        i.Sym = v.Resolved;
        return i;
    }

    // ---- statements ----

    private void Statement(Stmt s)
    {
        if (_f.Debug && s.Kind is not (StmtKind.Block or StmtKind.Label or StmtKind.Case or StmtKind.Default)) _f.Pos = s.Pos;
        switch (s.Kind)
        {
            case StmtKind.Block:
            {
                Scope? scope = null;
                if (s.HasVla) _scopes.Push(scope = new Scope { Vla = s });
                Clean? due = _due;
                Stmt? around = _block;
                _block = s;
                foreach (Stmt x in CollectionsMarshal.AsSpan(s.Items)) Statement(x);
                RunDown(due);
                _block = around;
                if (scope != null) Leave(scope);
                return;
            }
            case StmtKind.Empty: return;
            case StmtKind.Expr: Discard(s.E!); return;
            case StmtKind.Decl: Declare(s); return;
            case StmtKind.Asm:
            {
                foreach (Expr a in s.E!.Args)
                    if (a.Kind == ExprKind.Assign) Value(a);
                    else if (!a.IsLvalue || a.Kind != ExprKind.Var) Value(a);
                Emit(Op.AsmOp, Ty.I64, I64(0), I64(0), I64(0), AsmKind.Barrier);
                return;
            }
            case StmtKind.Try or StmtKind.Cleanup: CxxStatement(s); return;
            case StmtKind.If when s.E is { Kind: ExprKind.Builtin, Name: "is_consteval" }: if (s.Else != null) Statement(s.Else); return;
            case StmtKind.If:
            {
                if (s.E!.Kind == ExprKind.Int && _b.Closed is false)
                {
                    // The arm not taken is reached only through labels in it.
                    Block after = NewBlock(), dead = NewBlock();
                    Stmt? live = s.E.I != 0 ? s.Body : s.Else, other = s.E.I != 0 ? s.Else : s.Body;
                    if (live != null) Statement(live);
                    if (!HasLabel(other)) return;
                    Go(after);
                    Start(dead);
                    if (other != null) Statement(other);
                    Go(after);
                    Start(after);
                    return;
                }
                Block t = NewBlock(), f = NewBlock(), end = s.Else == null ? f : NewBlock();
                Branch(s.E!, t, f);
                Start(t);
                Statement(s.Body!);
                Go(end);
                if (s.Else != null)
                {
                    Start(f);
                    Statement(s.Else);
                    Go(end);
                }
                Start(end);
                return;
            }
            case StmtKind.While or StmtKind.For:
            {
                Scope? around = null;
                if (s.Init is { HasVla: true } init)
                {
                    // What the first part declares lives as long as the loop.
                    _scopes.Push(around = new Scope { Vla = init });
                    foreach (Stmt x in init.Items!) Statement(x);
                }
                else if (s.Init != null) Statement(s.Init);
                Block body = NewBlock(), step = NewBlock(), end = NewBlock();
                // Tested once before the loop and then at its bottom, unless the condition is large or cannot be
                // lowered twice.
                int budget = 24;
                bool twice = s.E == null || Repeatable(s.E, ref budget);
                Block test = twice ? body : NewBlock();
                Go(twice && s.E != null ? test = NewBlock() : test);
                Start(test);
                if (s.E != null) Branch(s.E, body, end);
                if (twice) test = body;
                _scopes.Push(new Scope { Break = end, Continue = step, Due = _due });
                Start(body);
                Statement(s.Body!);
                Go(step);
                _scopes.Pop();
                Start(step);
                if (s.Step != null) { _f.Pos = s.Step.Pos; Discard(s.Step); }
                if (s.E != null) _f.Pos = s.E.Pos;
                if (twice && s.E != null) Branch(s.E, body, end); else Go(test);
                Start(end);
                if (around != null) Leave(around);
                return;
            }
            case StmtKind.DoWhile:
            {
                Block body = NewBlock(), test = NewBlock(), end = NewBlock();
                Go(body);
                _scopes.Push(new Scope { Break = end, Continue = test, Due = _due });
                Start(body);
                Statement(s.Body!);
                Go(test);
                _scopes.Pop();
                Start(test);
                _f.Pos = s.E!.Pos;
                Branch(s.E!, body, end);
                Start(end);
                return;
            }
            case StmtKind.Break or StmtKind.Continue:
            {
                foreach (Scope c in _scopes)
                {
                    if ((s.Kind == StmtKind.Break ? c.Break : c.Continue) is not { } to) continue;
                    Leave(c.Due);
                    LeaveTo(c, 0);
                    Go(to);
                    Dead();
                    return;
                }
                throw new InvalidOperationException("break without a loop");
            }
            case StmtKind.Return:
            {
                Inst? v = null;
                if (s.E != null)
                {
                    if (s.E.Ty.Kind == TypeKind.Void) Discard(s.E);
                    else if (_sret != null) ValueInto(s.E, _sret);
                    else
                    {
                        v = Value(s.E);
                        if (_src.ReturnsNonnull && s.E.Ty.IsPtr && Checked(Support.Checks.ReturnsNonnull)) UbCheck(Emit(Op.Eq, Ty.I32, v, I64(0)), Ub.NonnullReturn, s.E.Pos, null, null, null);
                        if (_f.Ret == Ty.None) v = null;
                    }
                }
                else if (_f.Ret != Ty.None) v = _f.Ret is Ty.F32 or Ty.F64 ? Float(_f.Ret, 0) : Int(_f.Ret, 0);
                Leave(_base);
                if (_src.HasCleanup) LeaveTo(null, 0);
                Release();
                if (_src.X?.Post != null) { ToPost(v); return; }
                Return(v);
                Dead();
                return;
            }
            case StmtKind.Goto:
                if (_src.UsesVla && !_b.Closed) ReleaseForGoto(s.Label!);
                if (_due != _base) GotoCxx(s.Label!);
                Go(LabelBlock(s.Label!));
                Dead();
                return;
            case StmtKind.Label:
            {
                Block b = LabelBlock(s.Label!);
                Go(b);
                Start(b);
                if (_src.X != null) _labelDue[s.Label!] = _due;
                Statement(s.Body!);
                return;
            }
            case StmtKind.GotoPtr:
            {
                Inst a = Value(s.E!);
                // One place jumps for all: each label would need the values of each jump otherwise. The code generator
                // puts a copy of the jump at the end of every block that comes here.
                _jumpTo ??= Alloca(8, 8);
                Emit(Op.Store, Ty.None, _jumpTo, a).Mem = Mem.I64;
                if (_jump == null)
                {
                    _jump = NewBlock();
                    Go(_jump);
                    Start(_jump);
                    Inst to = Emit(Op.Load, Ty.I64, _jumpTo);
                    to.Mem = Mem.I64;
                    _b.Add(new Inst(Op.IndirectBr, Ty.None) { A = to, Targets = _f.LabelBlocks! });
                }
                else Go(_jump);
                Start(NewBlock());
                return;
            }
            case StmtKind.Switch: Switch(s); return;
            case StmtKind.Case or StmtKind.Default:
                s.Block ??= NewBlock();
                Go(s.Block);
                Start(s.Block);
                Statement(s.Body!);
                return;
            default: throw new InvalidOperationException(s.Kind.ToString());
        }
    }

    private static bool Repeatable(Expr e, ref int budget)
    {
        if (--budget < 0 || e.Kind is ExprKind.StmtExpr or ExprKind.CompoundLit or ExprKind.LabelAddr or >= ExprKind.Obj or ExprKind.Init) return false;
        if (e.A != null && !Repeatable(e.A, ref budget)) return false;
        if (e.B != null && !Repeatable(e.B, ref budget)) return false;
        if (e.C != null && !Repeatable(e.C, ref budget)) return false;
        foreach (Expr a in e.Args) if (!Repeatable(a, ref budget)) return false;
        return true;
    }

    private Block LabelBlock(LabelDef l) => l.Block ??= NewBlock();

    private void Switch(Stmt s)
    {
        Inst v = Value(s.E!);
        Block end = NewBlock();
        var targets = new List<Block> { end };
        var cases = new List<long>();
        foreach (Stmt c in s.Cases!)
        {
            c.Block = NewBlock();
            if (c.Kind == StmtKind.Default) { targets[0] = c.Block; continue; }
            targets.Add(c.Block);
            cases.Add(c.Lo);
            cases.Add(c.Hi);
        }
        if (!_b.Closed) _b.Add(new Inst(Op.Switch, Ty.None) { A = v, Targets = [.. targets], Cases = [.. cases], Signed = !s.E!.Ty.IsUnsigned });
        Start(NewBlock());
        _scopes.Push(new Scope { Break = end, Due = _due });
        Statement(s.Body!);
        _scopes.Pop();
        Go(end);
        Start(end);
    }

    private Dictionary<LabelDef, (Stmt Block, int Before)[]>? _labelScopes;

    /// <summary>A goto that leaves the scope of variable-length arrays, also back to before their declaration, ends their
    /// life.</summary>
    private void ReleaseForGoto(LabelDef to)
    {
        if (_labelScopes == null)
        {
            _labelScopes = [];
            FindLabels(_src.Body!, []);
        }
        if (!_labelScopes.TryGetValue(to, out var at)) return;
        int k = 0;
        foreach (Scope c in _scopes.Reverse())
        {
            if (c.Vla == null) continue;
            int live = k < at.Length && at[k].Block == c.Vla ? at[k++].Before : -1;
            if (live >= 0 && c.Live.Count <= live) continue;
            LeaveTo(c, Math.Max(live, 0));
            return;
        }
    }

    /// <summary>What ends when control goes to where <paramref name="outer"/> has its first <paramref name="keep"/>
    /// declarations; from the innermost scope out.</summary>
    private void LeaveTo(Scope? outer, int keep)
    {
        if (_b.Closed) return;
        Inst? mark = null;
        // A cleanup may itself be left by a jump: it does not run twice.
        Scope[] all = [.. _scopes];
        foreach (Scope c in all)
        {
            for (int k = c.Live.Count - 1; k >= (c == outer ? keep : 0); k--)
            {
                if (c.Live[k].Cleanup is { } e) Discard(e);
                mark = c.Live[k].Mark ?? mark;
            }
            if (c == outer) break;
        }
        if (mark != null) CallRuntime("__ftl_alloca_release", mark);
    }

    private void Leave(Scope c)
    {
        LeaveTo(c, 0);
        _scopes.Pop();
    }

    private Inst StatementExpr(Expr e)
    {
        Scope? scope = null;
        if (e.Body!.HasVla) _scopes.Push(scope = new Scope { Vla = e.Body });
        Clean? due = _due;
        Stmt? around = _block;
        _block = e.Body;
        foreach (Stmt x in CollectionsMarshal.AsSpan(e.Body.Items)) Statement(x);
        Inst v = e.A == null ? I32(0) : Value(e.A);
        RunDown(due);
        _block = around;
        if (scope == null) return v;
        if (e.A != null && e.Ty.IsMemory)
        {
            Inst c = Temp(e.Ty);
            Copy(c, v, e.Ty.Size);
            v = c;
        }
        Leave(scope);
        return v;
    }

    /// <summary>For each label, the blocks with variable-length arrays around it and how many of these stand before it.</summary>
    private void FindLabels(Stmt? s, List<(Stmt Block, int Before)> around)
    {
        if (s == null) return;
        if (s.Kind == StmtKind.Label) _labelScopes![s.Label!] = [.. around];
        FindLabels(s.Init, around);
        FindLabels(s.Body, around);
        FindLabels(s.Else, around);
        if (s.Items == null) return;
        if (s.HasVla) around.Add((s, 0));
        foreach (Stmt x in s.Items)
        {
            FindLabels(x, around);
            if (s.HasVla && x is { Kind: StmtKind.Decl } && (x.V!.Ty.IsVla || x.Cleanup != null)) around[^1] = (s, around[^1].Before + 1);
        }
        if (s.HasVla) around.RemoveAt(around.Count - 1);
    }

    private void Declare(Stmt s)
    {
        Var v = s.V!;
        if (v.Ty.IsVla)
        {
            Inst size = Value(s.E!);
            // Not at the start of the block: a goto may enter it before the first of its arrays.
            // Neither where there is an alloca: what it gave lives until the function returns.
            Inst? mark = _f.Source.UsesAlloca ? null : CallRuntime("__ftl_alloca_mark");
            Inst p = CallRuntime("__ftl_alloca", size, I64(Math.Max(16, Math.Max(v.Align, v.Ty.Align))))!;
            Emit(Op.Store, Ty.None, SlotOf(v), p).Mem = Mem.I64;
            if (s.Lo != 0) CallRuntime("memset", p, I32(0), size);
            Register(s, mark);
            return;
        }
        Inst slot = SlotOf(v);
        if (s.E is { Ty.Kind: TypeKind.Void } and not { Kind: ExprKind.Init, A: null }) Discard(s.E);
        else if (s.E == null) { }
        else if (s.E.Kind == ExprKind.Init) InitInto(slot, v.Ty, s.E.Items!);
        else ValueInto(s.E, slot, v.Ty);
        if (s.Drop != null) Push(s.Drop, s.Hi != 0);
        if (s.Cleanup != null) Register(s, null);
    }

    private void Register(Stmt decl, Inst? mark)
    {
        foreach (Scope c in _scopes) if (c.Vla != null) { c.Live.Add((mark, decl.Cleanup)); return; }
    }

    private static bool IsZero(Expr e) => e.Kind switch
    {
        ExprKind.Int => e.I == 0,
        ExprKind.Float => BitConverter.DoubleToInt64Bits(e.F) == 0,
        ExprKind.LdConst => e.L == default,
        ExprKind.Quad => e.Quad == 0,
        ExprKind.Cast => e.Ty.IsScalar && e.A!.Kind == ExprKind.Int && e.A.I == 0,
        _ => false,
    };

    private void InitInto(Inst to, CType t, List<InitItem> items)
    {
        long covered = 0;
        bool bits = false;
        // Only what follows without a gap: two items for one place must not hide a place without any.
        foreach (InitItem i in items) { if (i.Offset == covered) covered += i.Ty.Size; bits |= i.Bits != null; }
        bool zeroed = t.Struct is not { NoBytes: true } && (covered < t.Size || bits || items.Count(i => IsZero(i.Value)) > 4);
        if (zeroed && t.Size > 256) CallRuntime("memset", to, I32(0), I64(t.Size));
        else if (zeroed && t.Size > 0) Emit(Op.MemZero, Ty.None, to, imm: t.Size);
        foreach (InitItem i in items)
        {
            if (i.Value.Ty.Kind == TypeKind.Void) { Discard(i.Value); continue; }
            if (i.Bits != null) { StoreBits(to, i.Offset, i.Bits, Value(i.Value)); continue; }
            // A later item for the same place (a designator again) must still overwrite, even with zero.
            if (zeroed && IsZero(i.Value) && !Overwrites(items, i)) continue;
            if (i.Value.Kind == ExprKind.Str && i.Ty.Kind == TypeKind.Array)
            {
                byte[] d = i.Value.V!.Data!;
                if (d.Length <= 32)
                {
                    int k = 0;
                    for (; k + 8 <= d.Length; k += 8) Emit(Op.Store, Ty.None, to, I64(BitConverter.ToInt64(d, k)), imm: i.Offset + k).Mem = Mem.I64;
                    if (k + 4 <= d.Length) { Emit(Op.Store, Ty.None, to, I32(BitConverter.ToInt32(d, k)), imm: i.Offset + k).Mem = Mem.I32; k += 4; }
                    for (; k < d.Length; k++) Emit(Op.Store, Ty.None, to, I32((sbyte)d[k]), imm: i.Offset + k).Mem = Mem.I8;
                }
                else Copy(Offset(to, i.Offset), VarAddr(i.Value.V), i.Ty.Size);
                continue;
            }
            if (i.Ty.IsMemory) ValueInto(i.Value, Offset(to, i.Offset));
            else Store(to, Value(i.Value), i.Ty.Unq, i.Offset);
        }
    }

    private static bool Overwrites(List<InitItem> items, InitItem x)
    {
        foreach (InitItem i in items)
        {
            if (i == x) return false;
            if (i.Offset < x.Offset + x.Ty.Size && x.Offset < i.Offset + i.Ty.Size) return true;
        }
        return false;
    }

    // ---- values ----

    /// <summary>For side effects only.</summary>
    private void Discard(Expr e)
    {
        switch (e.Kind)
        {
            case ExprKind.Comma: Discard(e.A!); Discard(e.B!); return;
            case ExprKind.Cast when e.Ty.Kind == TypeKind.Void || !e.A!.Ty.IsMemory: Discard(e.A!); return;
            case ExprKind.Cond:
            {
                Block t = NewBlock(), f = NewBlock(), end = NewBlock();
                Branch(e.A!, t, f);
                _cond++;
                Start(t); Discard(e.B!); Go(end);
                Start(f); Discard(e.C!); Go(end);
                _cond--;
                Start(end);
                return;
            }
            case ExprKind.IncDec when e.Post && !e.A!.Ty.IsMemory:
                IncDec(e, false);
                return;
            case ExprKind.Full: FullDiscard(e); return;
        }
        Value(e);
    }

    private void Branch(Expr c, Block t, Block f)
    {
        switch (c.Kind)
        {
            case ExprKind.Int: Go(c.I != 0 ? t : f); return;
            case ExprKind.LogNot: Branch(c.A!, f, t); return;
            case ExprKind.LogAnd or ExprKind.LogOr when c.A!.Kind == ExprKind.Int:
                if (c.A.I != 0 == (c.Kind == ExprKind.LogAnd)) Branch(c.B!, t, f); else Go(c.A.I != 0 ? t : f);
                return;
            case ExprKind.LogAnd:
            {
                Block m = NewBlock();
                Branch(c.A!, m, f);
                Start(m);
                _cond++;
                Branch(c.B!, t, f);
                _cond--;
                return;
            }
            case ExprKind.LogOr:
            {
                Block m = NewBlock();
                Branch(c.A!, t, m);
                Start(m);
                _cond++;
                Branch(c.B!, t, f);
                _cond--;
                return;
            }
        }
        CondGo(Value(c), t, f);
    }

    /// <summary>Where an lvalue (or any memory-class value) is.</summary>
    private Inst Addr(Expr e)
    {
        switch (e.Kind)
        {
            case ExprKind.Var or ExprKind.Str: return VarAddr(e.V!);
            case ExprKind.Deref: return Value(e.A!);
            case ExprKind.Member: return Offset(BaseOf(e), e.Fld!.Offset);
            case ExprKind.CompoundLit:
                if (e.V!.Global) return VarAddr(e.V);
                InitInto(SlotOf(e.V), e.Ty, e.Items!);
                return SlotOf(e.V);
            case ExprKind.Cast when e.Ty.IsPtr && e.A!.IsLvalue: return Addr(e.A!);
            case ExprKind.Full: return FullValue(e, true);
            case ExprKind.Comma: Discard(e.A!); return Addr(e.B!);
            default:
                if (e.Ty.IsMemory) return Value(e);
                throw new InvalidOperationException("not an lvalue: " + e.Kind);
        }
    }

    /// <summary>The value into memory at <paramref name="to"/>; for calls and initializers without a copy between.</summary>
    private void ValueInto(Expr e, Inst to, CType? t = null)
    {
        t ??= e.Ty.Unq;
        if (!t.IsMemory) { Store(to, Value(e), t); return; }
        // Straight into the target only when the expression cannot see it: a fresh temporary otherwise.
        Store(to, Value(e), t.Unq);
    }

    private Inst Value(Expr e)
    {
        CType t = e.Ty;
        switch (e.Kind)
        {
            case ExprKind.Int:
                return t.Is128 ? Wide(e, I64(e.I), I64(e.Post ? e.Hi : t.IsUnsigned ? 0 : e.I >> 63)) : Int(TyOf(t), e.I);
            case ExprKind.Float: return Float(TyOf(t), e.F);
            case ExprKind.LdConst:
            {
                Inst s = Temp(t);
                Emit(Op.Store, Ty.None, s, I64((long)e.L.M)).Mem = Mem.I64;
                Emit(Op.Store, Ty.None, s, I64(e.L.Se), imm: 8).Mem = Mem.I64;
                return s;
            }
            case ExprKind.Quad: return Pair(I64(e.I), I64((long)e.L.M));
            case ExprKind.Make:
            {
                Inst s = Temp(t);
                InitInto(s, t.Unq, e.Items!);
                return s;
            }
            case ExprKind.FuncRef: return FuncAddr(e.Fn!, e.Pos);
            case ExprKind.Decay or ExprKind.AddrOf: return Addr(e.A!);
            case ExprKind.LabelAddr:
                return Emit(Op.LabelAddr, Ty.I64, imm: e.Label!.AddrId);
            case ExprKind.Var or ExprKind.Deref or ExprKind.Str or ExprKind.CompoundLit:
            {
                Inst a = Addr(e);
                if (!_ub) return Load(a, t, 0, TagOf(e));
                UbAccess(e, a, Ub.NullLoad, e.Pos);
                Inst v = Load(a, t, 0, TagOf(e));
                if (e.Kind == ExprKind.Deref || e.V is { Global: true } or { AddrTaken: true }) UbBool(e, v);
                return v;
            }
            case ExprKind.Member:
            {
                if (e.Fld!.BitWidth > 0) return LoadBits(BaseOf(e), e.Fld, t);
                Inst v = Load(BaseOf(e), t, e.Fld.Offset, TagOf(e));
                if (_ub) UbBool(e, v);
                return v;
            }
            case ExprKind.Comma: Discard(e.A!); return Value(e.B!);
            case ExprKind.StmtExpr:
                return StatementExpr(e);
            case ExprKind.LogNot: return Emit(Op.Eq, Ty.I32, Value(e.A!), I32(0));
            case ExprKind.LogAnd or ExprKind.LogOr:
            {
                Block one = NewBlock(), zero = NewBlock(), end = NewBlock();
                Inst slot = Alloca(4, 4);
                Branch(e, one, zero);
                Start(one); Emit(Op.Store, Ty.None, slot, I32(1)).Mem = Mem.I32; Go(end);
                Start(zero); Emit(Op.Store, Ty.None, slot, I32(0)).Mem = Mem.I32; Go(end);
                Start(end);
                return Emit(Op.Load, Ty.I32, slot).With(Mem.I32);
            }
            case ExprKind.Cond:
            {
                Block a = NewBlock(), b = NewBlock(), end = NewBlock();
                Branch(e.A!, a, b);
                if (t.Kind == TypeKind.Void)
                {
                    _cond++;
                    Start(a); Discard(e.B!); Go(end);
                    Start(b); Discard(e.C!); Go(end);
                    _cond--;
                    Start(end);
                    return I32(0);
                }
                // Of memory-class values the address: whichever it is, it stays valid.
                Ty ty = TyOf(t);
                Inst slot = Alloca(ty is Ty.I32 or Ty.F32 ? 4 : 8, 8);
                Mem m = ty switch { Ty.I32 => Mem.I32, Ty.I64 => Mem.I64, Ty.F32 => Mem.F32, _ => Mem.F64 };
                _cond++;
                Start(a); Inst va = Value(e.B!); Emit(Op.Store, Ty.None, slot, va).Mem = m; Go(end);
                Start(b); Inst vb = Value(e.C!); Emit(Op.Store, Ty.None, slot, vb).Mem = m; Go(end);
                _cond--;
                Start(end);
                return Emit(Op.Load, ty, slot).With(m);
            }
            case ExprKind.Assign: return Assign(e);
            case ExprKind.AssignOp: return AssignOp(e);
            case ExprKind.IncDec: return IncDec(e, e.Post);
            case ExprKind.Call:
            {
                int pos = _f.Pos;
                if (_f.Debug && e.Pos != 0) _f.Pos = e.Pos;
                Inst v = Call(e);
                _f.Pos = pos;
                return v;
            }
            case ExprKind.Cast:
            {
                Inst v = Value(e.A!);
                if (_ub) UbFloatCast(v, e.A!.Ty, t, e.A.Pos);
                return Convert(v, e.A!.Ty.Unq, t.Unq, e);
            }
            case ExprKind.Builtin: return Builtin(e);
            case ExprKind.VaArg: return VaArg(e);
            case ExprKind.Neg:
                if (t.Is128) return Arith128(ExprKind.Sub, Pair(I64(0), I64(0)), Value(e.A!), t, e.Pos);
                if (t.IsX87) return LdNeg(Value(e.A!));
                if (t.Kind == TypeKind.Float128) return QuadNeg(Value(e.A!));
                if (t.IsVector) return VectorUnary(e);
                Inst n = Value(e.A!);
                if (_ub) UbNegate(n, t, e.Pos);
                return Emit(t.IsFloat ? Op.FNeg : Op.Neg, TyOf(t), n);
            case ExprKind.BitNot:
                if (t.Is128)
                {
                    Inst a = Value(e.A!);
                    return Pair(Emit(Op.Not, Ty.I64, Lo(a)), Emit(Op.Not, Ty.I64, Hi(a)));
                }
                if (t.IsVector) return VectorUnary(e);
                return Emit(Op.Not, TyOf(t), Value(e.A!));
            case >= ExprKind.Obj or ExprKind.Init: return CxxValue(e);
            case ExprKind.Add or ExprKind.Sub when _ub && t.IsPtr: return UbPointerAdd(e);
            case ExprKind.Shl or ExprKind.Shr when _ub && !e.A!.Ty.IsVector && !e.A.Ty.IsMemory:
            {
                Inst a = Value(e.A!);
                var (by, ty) = ShiftCount(e.B!);
                UbShift(e.Kind, a, by, t, ty, e.Pos);
                return Arith(e.Kind, a, by.Ty == Ty.I64 ? Emit(Op.Trunc, Ty.I32, by) : by, t.Unq, e.Pos);
            }
            default:
            {
                Inst a = Value(e.A!);
                Inst b = Value(e.B!);
                if (e.A!.Ty.IsVector) return VectorBinary(e, a, b);
                Inst r = Arith(e.Kind, a, b, e.A!.Ty.Unq, e.Pos, e.Post);
                if (e.Post && r.IsFCmp) r.Signed = true;
                return r;
            }
        }
    }

    private Inst Arith(ExprKind k, Inst a, Inst b, CType t, int pos, bool quiet = false)
    {
        if (t.Is128) return Arith128(k, a, b, t, pos);
        if (t.IsMemory) return ArithLd(k, a, b, t.IsX87 ? "__ftl_ld_" : "__ftl_f128_", quiet);
        Ty ty = TyOf(t);
        bool u = t.IsUnsigned;
        if (t.IsFloat)
        {
            switch (k)
            {
                case ExprKind.Add: return Emit(Op.FAdd, ty, a, b);
                case ExprKind.Sub: return Emit(Op.FSub, ty, a, b);
                case ExprKind.Mul: return Emit(Op.FMul, ty, a, b);
                case ExprKind.Div: return Emit(Op.FDiv, ty, a, b);
                case ExprKind.Eq: return Emit(Op.FEq, Ty.I32, a, b);
                case ExprKind.Ne: return Emit(Op.FNe, Ty.I32, a, b);
                case ExprKind.Lt: return Emit(Op.FLt, Ty.I32, a, b);
                case ExprKind.Le: return Emit(Op.FLe, Ty.I32, a, b);
                case ExprKind.Gt: return Emit(Op.FLt, Ty.I32, b, a);
                case ExprKind.Ge: return Emit(Op.FLe, Ty.I32, b, a);
            }
        }
        Op op = k switch
        {
            ExprKind.Add => Op.Add, ExprKind.Sub => Op.Sub, ExprKind.Mul => Op.Mul, ExprKind.Div => u ? Op.UDiv : Op.SDiv,
            ExprKind.Rem => u ? Op.URem : Op.SRem, ExprKind.BitAnd => Op.And, ExprKind.BitOr => Op.Or, ExprKind.BitXor => Op.Xor,
            ExprKind.Shl => Op.Shl, ExprKind.Shr => u ? Op.Shr : Op.Sar, ExprKind.Eq => Op.Eq, ExprKind.Ne => Op.Ne,
            ExprKind.Lt => u ? Op.Ult : Op.Slt, ExprKind.Le => u ? Op.Ule : Op.Sle, ExprKind.Gt => u ? Op.Ugt : Op.Sgt,
            ExprKind.Ge => u ? Op.Uge : Op.Sge, _ => throw new InvalidOperationException(k.ToString()),
        };
        if (_ub && k is (ExprKind.Div or ExprKind.Rem)) UbDivide(a, b, t, pos);
        Inst r = Emit(op, op is >= Op.Eq and <= Op.Uge ? Ty.I32 : ty, a, b);
        if (!_ub) r.Nsw = op is Op.Add or Op.Sub or Op.Mul && !u && !_wraps;
        else if (k is ExprKind.Add or ExprKind.Sub or ExprKind.Mul && IsPlainSigned(t) && Checked(Support.Checks.SignedOverflow)) UbOverflow(k, a, b, r, t, pos);
        return r;
    }

    // ---- conversions ----

    private Inst Convert(Inst v, CType from, CType to, Expr e)
    {
        if (to.Kind == TypeKind.Void) return v;
        if (to.Bits != 0) return ToBitInt(v, from, to, e);
        if (to.IsHalf) return ToHalf(v, from, to);
        if (from.Kind == to.Kind && !(e.A is { Kind: ExprKind.Member, Fld.BitWidth: > 0 })) return v;
        if (from.IsMemory || to.IsMemory)
        {
            if (from.Is128 && to.Is128) return v;
            if (from.Kind == TypeKind.Struct || to.Kind == TypeKind.Struct) return v;
            return ConvertWide(v, from, to);
        }
        Ty tt = TyOf(to);
        if (to.Kind == TypeKind.Bool)
            return from.IsFloat ? Emit(Op.FNe, Ty.I32, v, Float(v.Ty, 0)) : Emit(Op.Ne, Ty.I32, v, Int(v.Ty, 0));
        if (from.IsFloat && to.IsFloat) return v.Ty == tt ? v : Emit(tt == Ty.F64 ? Op.FExt : Op.FTrunc, tt, v);
        if (from.IsFloat)
        {
            if (to.Size == 8) return Emit(to.IsUnsigned ? Op.FToUI : Op.FToSI, Ty.I64, v);
            // Narrow and unsigned targets go through the next wider signed one, as GCC and Clang do.
            if (to.Kind == TypeKind.UInt) return Emit(Op.Trunc, Ty.I32, Emit(Op.FToSI, Ty.I64, v));
            return Narrow(Emit(Op.FToSI, Ty.I32, v), to);
        }
        if (to.IsFloat)
        {
            if (from.Size == 8) return Emit(from.IsUnsigned ? Op.UIToF : Op.SIToF, tt, v);
            return Emit(Op.SIToF, tt, from.Kind == TypeKind.UInt ? Emit(Op.ZExt, Ty.I64, v) : v);
        }
        if (to.IsPtr) return Address(v.Ty == Ty.I64 ? v : Emit(from.IsUnsigned ? Op.ZExt : Op.SExt, Ty.I64, v));
        if (to.Size == 8) return v.Ty == Ty.I64 ? v : Emit(from.IsUnsigned ? Op.ZExt : Op.SExt, Ty.I64, v);
        if (v.Ty == Ty.I64) v = Emit(Op.Trunc, Ty.I32, v);
        return to.Size < 4 && !(from.Size < to.Size && (from.IsUnsigned || !to.IsUnsigned)) ? Narrow(v, to) : v;
    }

    /// <summary>An integer as an address: what the target's pointers hold of it.</summary>
    private Inst Address(Inst v) => Ftlc.Target.Current.PtrSize == 8 ? v : Emit(Op.ZExt, Ty.I64, Emit(Op.Trunc, Ty.I32, v));

    /// <summary>An I32 to the canonical form of a type of at most 32 bits.</summary>
    private Inst Narrow(Inst v, CType to) => to.Kind switch
    {
        TypeKind.UChar or TypeKind.Char when to.IsUnsigned => Emit(Op.ZExt8, Ty.I32, v),
        TypeKind.Char or TypeKind.SChar => Emit(Op.SExt8, Ty.I32, v),
        TypeKind.Short => Emit(Op.SExt16, Ty.I32, v),
        TypeKind.UShort => Emit(Op.ZExt16, Ty.I32, v),
        _ => v,
    };

    private Inst ConvertWide(Inst v, CType from, CType to)
    {
        if (from.Kind == TypeKind.Float128 || to.Kind == TypeKind.Float128) return ConvertQuad(v, from, to);
        if (to.Is128)
        {
            if (from.IsX87) return CallRuntime("__ftl_ld_to_u128", v)!;
            if (from.IsFloat)
            {
                if (v.Ty == Ty.F32) v = Emit(Op.FExt, Ty.F64, v);
                return CallRuntime("__ftl_u128_from_f64", v, I32(to.IsUnsigned ? 0 : 1))!;
            }
            Inst lo = v.Ty == Ty.I64 ? v : Emit(from.IsUnsigned ? Op.ZExt : Op.SExt, Ty.I64, v);
            return Pair(lo, from.IsUnsigned ? I64(0) : Emit(Op.Sar, Ty.I64, lo, I32(63)));
        }
        if (from.Is128)
        {
            Inst sgn = I32(from.IsUnsigned ? 0 : 1);
            if (to.IsX87) return CallRuntime("__ftl_u128_to_ld", v, sgn)!;
            if (to.Kind is TypeKind.Double or TypeKind.LDouble) return CallRuntime("__ftl_u128_to_f64", v, sgn)!;
            if (to.Kind == TypeKind.Float) return CallRuntime("__ftl_u128_to_f32", v, sgn)!;
            if (to.Kind == TypeKind.Bool) return Emit(Op.Ne, Ty.I32, Emit(Op.Or, Ty.I64, Lo(v), Hi(v)), I64(0));
            Inst lo = Lo(v);
            if (to.IsPtr) return Address(lo);
            return to.Size == 8 ? lo : Narrow(Emit(Op.Trunc, Ty.I32, lo), to);
        }
        if (to.Kind == TypeKind.LDouble)
        {
            if (v.Ty == Ty.F32) v = Emit(Op.FExt, Ty.F64, v);
            if (from.IsFloat) return CallRuntime("__ftl_ld_from_f64", v)!;
            if (v.Ty == Ty.I32) v = Emit(from.IsUnsigned ? Op.ZExt : Op.SExt, Ty.I64, v);
            return CallRuntime(from.IsUnsigned && from.Size == 8 ? "__ftl_ld_from_u64" : "__ftl_ld_from_i64", v)!;
        }
        if (to.Kind == TypeKind.Double) return CallRuntime("__ftl_ld_to_f64", v)!;
        if (to.Kind == TypeKind.Float) return CallRuntime("__ftl_ld_to_f32", v)!;
        if (to.Kind == TypeKind.Bool) return Emit(Op.Ne, Ty.I32, Lo(v), I64(0));
        if (to.IsUnsigned && to.Size == 8) return CallRuntime("__ftl_ld_to_u64", v)!;
        Inst l = CallRuntime("__ftl_ld_to_i64", v)!;
        return to.Size == 8 ? l : Narrow(Emit(Op.Trunc, Ty.I32, l), to);
    }

    // ---- 128 bits, 80 bits ----

    private Inst Lo(Inst a) => Emit(Op.Load, Ty.I64, a).With(Mem.I64);
    private Inst Hi(Inst a) => Emit(Op.Load, Ty.I64, a, imm: 8).With(Mem.I64);

    private Inst Pair(Inst lo, Inst hi)
    {
        Inst s = Alloca(16, 16);
        Emit(Op.Store, Ty.None, s, lo).Mem = Mem.I64;
        Emit(Op.Store, Ty.None, s, hi, imm: 8).Mem = Mem.I64;
        return s;
    }

    private Inst Wide(Expr e, Inst lo, Inst hi) => Pair(lo, hi);

    private Inst Arith128(ExprKind k, Inst a, Inst b, CType t, int pos)
    {
        bool u = t.IsUnsigned;
        switch (k)
        {
            case ExprKind.Div: return CallRuntime(u ? "__ftl_u128_udiv" : "__ftl_u128_sdiv", a, b)!;
            case ExprKind.Rem: return CallRuntime(u ? "__ftl_u128_urem" : "__ftl_u128_srem", a, b)!;
            case ExprKind.Shl: return CallRuntime("__ftl_u128_shl", a, b)!;
            case ExprKind.Shr: return CallRuntime(u ? "__ftl_u128_lshr" : "__ftl_u128_ashr", a, b)!;
        }
        Inst al = Lo(a), ah = Hi(a), bl = Lo(b), bh = Hi(b);
        switch (k)
        {
            case ExprKind.Add:
            {
                Inst lo = Emit(Op.Add, Ty.I64, al, bl);
                Inst c = Emit(Op.ZExt, Ty.I64, Emit(Op.Ult, Ty.I32, lo, al));
                return Pair(lo, Emit(Op.Add, Ty.I64, Emit(Op.Add, Ty.I64, ah, bh), c));
            }
            case ExprKind.Sub:
            {
                Inst c = Emit(Op.ZExt, Ty.I64, Emit(Op.Ult, Ty.I32, al, bl));
                return Pair(Emit(Op.Sub, Ty.I64, al, bl), Emit(Op.Sub, Ty.I64, Emit(Op.Sub, Ty.I64, ah, bh), c));
            }
            case ExprKind.Mul:
            {
                Inst hi = Emit(Op.MulHU, Ty.I64, al, bl);
                hi = Emit(Op.Add, Ty.I64, hi, Emit(Op.Mul, Ty.I64, ah, bl));
                hi = Emit(Op.Add, Ty.I64, hi, Emit(Op.Mul, Ty.I64, al, bh));
                return Pair(Emit(Op.Mul, Ty.I64, al, bl), hi);
            }
            case ExprKind.BitAnd: return Pair(Emit(Op.And, Ty.I64, al, bl), Emit(Op.And, Ty.I64, ah, bh));
            case ExprKind.BitOr: return Pair(Emit(Op.Or, Ty.I64, al, bl), Emit(Op.Or, Ty.I64, ah, bh));
            case ExprKind.BitXor: return Pair(Emit(Op.Xor, Ty.I64, al, bl), Emit(Op.Xor, Ty.I64, ah, bh));
            case ExprKind.Eq or ExprKind.Ne:
            {
                Inst d = Emit(Op.Or, Ty.I64, Emit(Op.Xor, Ty.I64, al, bl), Emit(Op.Xor, Ty.I64, ah, bh));
                return Emit(k == ExprKind.Eq ? Op.Eq : Op.Ne, Ty.I32, d, I64(0));
            }
        }
        // a < b: high halves decide, low halves when those are equal. The others are its mirror or negation.
        if (k is ExprKind.Gt or ExprKind.Le) (al, ah, bl, bh) = (bl, bh, al, ah);
        Inst lt = Emit(Op.Or, Ty.I32, Emit(u ? Op.Ult : Op.Slt, Ty.I32, ah, bh),
            Emit(Op.And, Ty.I32, Emit(Op.Eq, Ty.I32, ah, bh), Emit(Op.Ult, Ty.I32, al, bl)));
        return k is ExprKind.Lt or ExprKind.Gt ? lt : Emit(Op.Xor, Ty.I32, lt, I32(1));
    }

    private Inst LdNeg(Inst a)
    {
        Inst hi = Emit(Op.Load, Ty.I32, a, imm: 8).With(Mem.I16);
        return Pair(Lo(a), Emit(Op.ZExt, Ty.I64, Emit(Op.Xor, Ty.I32, hi, I32(0x8000))));
    }

    private Inst ArithLd(ExprKind k, Inst a, Inst b, string prefix, bool quiet)
    {
        if (k is ExprKind.Add or ExprKind.Sub or ExprKind.Mul or ExprKind.Div)
            return CallRuntime(prefix + (k switch { ExprKind.Add => "add", ExprKind.Sub => "sub", ExprKind.Mul => "mul", _ => "div" }), a, b)!;
        // 1: greater; 2: less; 0: equal; 6: unordered.
        Inst c = CallRuntime(prefix + (quiet || k is ExprKind.Eq or ExprKind.Ne ? "cmp" : "cmps"), a, b)!;
        return k switch
        {
            ExprKind.Eq => Emit(Op.Eq, Ty.I32, c, I32(0)),
            ExprKind.Ne => Emit(Op.Ne, Ty.I32, c, I32(0)),
            ExprKind.Gt => Emit(Op.Eq, Ty.I32, c, I32(1)),
            ExprKind.Lt => Emit(Op.Eq, Ty.I32, c, I32(2)),
            ExprKind.Ge => Emit(Op.Ule, Ty.I32, c, I32(1)),
            _ => Emit(Op.Eq, Ty.I32, Emit(Op.And, Ty.I32, c, I32(~2)), I32(0)),
        };
    }

    // ---- assignment ----

    private Inst LoadBits(Inst s, Field f, CType t)
    {
        if (t.Is128) return LoadBits128(s, f, t);
        bool wide = f.UnitSize > 4 || t.Size == 8;
        Ty ty = wide ? Ty.I64 : Ty.I32;
        Inst u = LoadUnit(s, f.Offset, Math.Min(f.UnitSize, 8), ty, t.Volatile);
        int size = wide ? 64 : 32, at = f.BitOffset;
        if (f.UnitSize > 8)
        {
            // Across nine bytes, in a packed struct.
            Inst high = LoadUnit(s, f.Offset + 8, 1, ty, t.Volatile);
            u = Emit(Op.Or, ty, Emit(Op.Shr, ty, u, I32(at)), Emit(Op.Shl, ty, high, I32(64 - at)));
            at = 0;
        }
        Inst v = Emit(Op.Shl, ty, u, I32(size - at - f.BitWidth));
        v = Emit(t.IsUnsigned ? Op.Shr : Op.Sar, ty, v, I32(size - f.BitWidth));
        return wide && t.Size < 8 ? Emit(Op.Trunc, Ty.I32, v) : v;
    }

    private static Mem UnitMem(int size) => size switch { 1 => Mem.I8, 2 => Mem.I16, 4 => Mem.I32, _ => Mem.I64 };

    /// <summary>1 to 8 bytes, zero-extended; exactly these are read, since what follows may be another object.</summary>
    private Inst LoadUnit(Inst s, long off, int size, Ty ty, bool isVolatile)
    {
        Inst? r = null;
        for (int at = 0; at < size;)
        {
            int n = BitOperations.IsPow2(size - at) ? size - at : (int)BitOperations.RoundUpToPowerOf2((uint)(size - at)) / 2;
            Inst p = Emit(Op.Load, n == 8 ? Ty.I64 : Ty.I32, s, imm: off + at).With(UnitMem(n));
            p.Volatile = isVolatile;
            if (p.Ty != ty) p = Emit(Op.ZExt, Ty.I64, p);
            if (at > 0) p = Emit(Op.Shl, ty, p, I32(8 * at));
            r = r == null ? p : Emit(Op.Or, ty, r, p);
            at += n;
        }
        return r!;
    }

    private void StoreUnit(Inst s, long off, int size, Inst v, bool isVolatile)
    {
        for (int at = 0; at < size;)
        {
            int n = BitOperations.IsPow2(size - at) ? size - at : (int)BitOperations.RoundUpToPowerOf2((uint)(size - at)) / 2;
            Inst p = at > 0 ? Emit(Op.Shr, v.Ty, v, I32(8 * at)) : v;
            if (n < 8 && p.Ty == Ty.I64) p = Emit(Op.Trunc, Ty.I32, p);
            Inst o = Emit(Op.Store, Ty.None, s, p, imm: off + at).With(UnitMem(n));
            o.Volatile = isVolatile;
            at += n;
        }
    }

    private void StoreBits(Inst s, long off, Field f, Inst v)
    {
        // off is the unit's offset.
        if (f.Ty.Is128) { StoreBits128(s, off, f, v); return; }
        bool wide = f.UnitSize > 4;
        Ty ty = wide ? Ty.I64 : Ty.I32;
        if (wide && v.Ty == Ty.I32) v = Emit(Op.ZExt, Ty.I64, v);
        if (!wide && v.Ty == Ty.I64) v = Emit(Op.Trunc, Ty.I32, v);
        ulong mask = f.BitWidth == 64 ? ~0UL : (1UL << f.BitWidth) - 1;
        if (f.BitWidth == f.UnitSize * 8)
        {
            StoreUnit(s, off, f.UnitSize, v, f.Ty.Volatile);
            return;
        }
        v = Emit(Op.And, ty, v, Int(ty, (long)mask));
        int size = Math.Min(f.UnitSize, 8);
        Inst u = LoadUnit(s, off, size, ty, f.Ty.Volatile);
        u = Emit(Op.And, ty, u, Int(ty, (long)~(mask << f.BitOffset)));
        StoreUnit(s, off, size, Emit(Op.Or, ty, u, Emit(Op.Shl, ty, v, I32(f.BitOffset))), f.Ty.Volatile);
        if (f.UnitSize <= 8) return;
        u = LoadUnit(s, off + 8, 1, ty, f.Ty.Volatile);
        u = Emit(Op.And, ty, u, Int(ty, (long)~(mask >> (64 - f.BitOffset))));
        StoreUnit(s, off + 8, 1, Emit(Op.Or, ty, u, Emit(Op.Shr, ty, v, I32(64 - f.BitOffset))), f.Ty.Volatile);
    }

    /// <summary>What a bit-field holds after <paramref name="v"/> is stored in it.</summary>
    private Inst Truncated(Inst v, Field f, CType t)
    {
        if (t.Kind == TypeKind.Bool) return v;
        if (t.Is128) return Extend128(v, f.BitWidth, t.IsUnsigned);
        int size = v.Ty == Ty.I64 ? 64 : 32;
        if (f.BitWidth == size) return v;
        return Emit(t.IsUnsigned ? Op.Shr : Op.Sar, v.Ty, Emit(Op.Shl, v.Ty, v, I32(size - f.BitWidth)), I32(size - f.BitWidth));
    }

    private static bool IsAtomic(CType t) => (t.Q & Quals.Atomic) != 0 && t.IsScalar && !t.IsMemory && !t.IsHalf;

    private Inst Assign(Expr e)
    {
        Expr l = e.A!;
        CType t = l.Ty;
        if (l is { Kind: ExprKind.Member, Fld: { BitWidth: > 0 } f })
        {
            Inst v0 = Value(e.B!);
            Inst s = BaseOf(l);
            StoreBits(s, f.Offset, f, v0);
            return Truncated(v0, f, t);
        }
        if (t.IsMemory)
        {
            // The value may be the address of something that computing the target changes: no such C is defined.
            Inst from = Value(e.B!);
            Inst to = Addr(l);
            UbAccess(l, to, Ub.NullStore, e.Pos);
            if (Atomic(t)) { AtomicStore(to, from, t); return from; }
            Copy(to, from, t.Size);
            return to;
        }
        Inst v = Value(e.B!);
        Inst a = Addr(l);
        if (_ub)
        {
            UbAccess(l, a, Ub.NullStore, e.Pos);
            if (l.V is { Name: "vla.n" } && Checked(Support.Checks.VlaBound)) v = UbLength(v, e.B!, l.V.Pos);
        }
        if (IsAtomic(t)) Xchg(a, v, t);
        else Store(a, v, t, 0, TagOf(l));
        return v;
    }

    private Inst AsLong(Inst v) => v.Ty switch
    {
        Ty.I64 => v,
        Ty.I32 => Emit(Op.SExt, Ty.I64, v),
        Ty.F32 => Emit(Op.SExt, Ty.I64, Emit(Op.FBits, Ty.I32, v)),
        _ => Emit(Op.FBits, Ty.I64, v),
    };

    private Inst Xchg(Inst a, Inst v, CType t) => Emit(Op.AsmOp, Ty.I64, I64(0), a, AsLong(v), AsmKind.Xchg | AccessSize(t) << 8);

    /// <summary>Computes the new value of an lvalue from its old one, in <c>Calc</c>.</summary>
    private Inst Step(Inst old, CType t, CType calc, ExprKind op, Inst r, Expr e)
    {
        Inst x = ConvertScalar(old, t.Unq, calc);
        if (_ub && op is ExprKind.Shl or ExprKind.Shr && !calc.IsMemory) UbShift(op, x, r, calc, CType.Int, e.Pos);
        Inst v = calc.IsPtr ? Emit(op == ExprKind.Add ? Op.Add : Op.Sub, Ty.I64, x, r) : Arith(op, x, r, calc, e.Pos);
        return ConvertScalar(v, calc, t.Unq);
    }

    private static readonly Expr NoExpr = new(ExprKind.Int, CType.Int, 0);

    private Inst ConvertScalar(Inst v, CType from, CType to) => ReferenceEquals(from, to) ? v : Convert(v, from, to, NoExpr);

    private Inst AssignOp(Expr e)
    {
        Expr l = e.A!;
        CType t = l.Ty, calc = e.Calc!;
        Inst r = Value(e.B!);
        if (l is { Kind: ExprKind.Member, Fld: { BitWidth: > 0 } f })
        {
            Inst s = BaseOf(l);
            // The field's value fits a promoted type that Calc covers.
            Inst n = Step(LoadBits(s, f, t), t, calc, e.Op, r, e);
            StoreBits(s, f.Offset, f, n);
            return Truncated(n, f, t);
        }
        Inst a = Addr(l);
        if (IsAtomic(t)) return AtomicStep(a, t, old => Step(old, t, calc, e.Op, r, e)).New;
        if (Atomic(t) && t.IsMemory) return AtomicMemoryStep(a, t, old => Step(old, t, calc, e.Op, r, e)).New;
        UbAccess(l, a, Ub.NullLoad, e.Pos);
        byte tag = TagOf(l);
        Inst v = Step(Load(a, t, 0, tag), t, calc, e.Op, r, e);
        Store(a, v, t, 0, tag);
        return v;
    }

    private (Inst Old, Inst New) AtomicStep(Inst a, CType t, Func<Inst, Inst> step)
    {
        Inst slot = Alloca(8, 8);
        Mem m = MemOf(t);
        CType plain = t.Unq;
        Inst first = Load(a, t);
        Store(slot, first, plain);
        Block loop = NewBlock(), again = NewBlock(), done = NewBlock();
        Go(loop);
        Start(loop);
        Inst old = Load(slot, plain);
        _wraps = true;
        Inst n = step(old);
        _wraps = Wrapv;
        Inst want = AsLong(old);
        Inst got = Emit(Op.AsmOp, Ty.I64, want, a, AsLong(n), AsmKind.Cas | AccessSize(t) << 8);
        // Of the value found only the low bytes count.
        Inst same;
        if (AccessSize(t) == 8) same = Emit(Op.Eq, Ty.I32, got, want);
        else
        {
            Inst x = Emit(Op.Xor, Ty.I32, Emit(Op.Trunc, Ty.I32, got), Emit(Op.Trunc, Ty.I32, want));
            if (t.Size == 1) x = Emit(Op.ZExt8, Ty.I32, x);
            if (t.Size == 2) x = Emit(Op.ZExt16, Ty.I32, x);
            same = Emit(Op.Eq, Ty.I32, x, I32(0));
        }
        CondGo(same, done, again);
        Start(again);
        Inst st = Emit(Op.Store, Ty.None, slot, AccessSize(t) == 8 ? got : Emit(Op.Trunc, Ty.I32, got));
        st.Mem = m is Mem.F32 ? Mem.I32 : m is Mem.F64 ? Mem.I64 : m;
        Go(loop);
        Start(done);
        return (old, n);
    }

    private Inst IncDec(Expr e, bool post)
    {
        Expr l = e.A!;
        CType t = l.Ty, calc = e.Calc!;
        Inst Next(Inst old)
        {
            if (calc.IsPtr) return Emit(Op.Add, Ty.I64, old, I64(e.I));
            Inst one = calc.IsFloat && !calc.IsMemory ? Float(TyOf(calc), 1)
                : calc.IsMemory ? ConvertScalar(I32(1), CType.Int, calc) : Int(TyOf(calc), 1);
            return Step(old, t, calc, e.I < 0 ? ExprKind.Sub : ExprKind.Add, one, e);
        }
        if (l is { Kind: ExprKind.Member, Fld: { BitWidth: > 0 } f })
        {
            Inst s = BaseOf(l);
            Inst old = LoadBits(s, f, t);
            Inst n = Next(old);
            StoreBits(s, f.Offset, f, n);
            return post ? old : Truncated(n, f, t);
        }
        Inst a = Addr(l);
        if (IsAtomic(t))
        {
            var (o, n) = AtomicStep(a, t, Next);
            return post ? o : n;
        }
        if (Atomic(t) && t.IsMemory)
        {
            var (o, n) = AtomicMemoryStep(a, t, Next);
            return post ? o : n;
        }
        UbAccess(l, a, Ub.NullLoad, l.Pos);
        if (t.IsMemory)
        {
            Inst before = Temp(t);
            Copy(before, a, t.Size);
            Inst n = Next(before);
            Copy(a, n, t.Size);
            return post ? before : a;
        }
        byte tag = TagOf(l);
        Inst v = Load(a, t, 0, tag);
        Inst w = Next(v);
        Store(a, w, t, 0, tag);
        return post ? v : w;
    }

    // ---- calls ----

    /// <summary>For --whole-runtime: a call of what this system does not have ends the program.</summary>
    public bool MissingAborts;

    private Func Target(Func f, int pos)
    {
        f = f.Resolved;
        if (!f.HasBody && !f.Weak && !Backend.BackEnd.Current.Provides(f))
        {
            if (MissingAborts) return _runtime("abort");
            if (f.X != null) throw _map.Error(pos, $"undefined function '{Parser.PrettyName(f)}'");
            UndefinedFuncs.TryAdd(f, (_src, pos));
        }
        return f;
    }

    private Inst FuncAddr(Func f, int pos)
    {
        f = Target(f, pos);
        if (f is { Host: not null, Ty.Variadic: true }) throw Unsupported(pos, $"the address of '{f.Name}', a variadic function that asm defines");
        // A weak function that nobody defines: null.
        if (!f.HasBody && !Backend.BackEnd.Current.Provides(f)) return I64(0);
        Inst i = Emit(Op.FuncAddr, Ty.I64);
        i.Fn = f;
        return i;
    }

    private Inst? CallRuntime(string name, params ReadOnlySpan<Inst> args)
    {
        Func f = _runtime(name);
        CType ft = f.Ty;
        bool mem = InMemory(ft.Base!);
        Part? one = mem ? null : ResultPart(ft.Base!);
        var a = new List<Inst>();
        Inst? result = null;
        if (mem) a.Add(result = Temp(ft.Base!));
        for (int k = 0; k < args.Length; k++)
        {
            Inst v = args[k];
            if (PartsOf(ft.Params[k]) is { } parts) { foreach (Part p in parts) a.Add(LoadPart(v, p)); continue; }
            if (ft.Params[k].IsMemory)
            {
                Inst c = Temp(ft.Params[k]);
                Copy(c, v, ft.Params[k].Size);
                v = c;
            }
            else if (TyOf(ft.Params[k]) != v.Ty) v = v.Ty == Ty.I32 ? Emit(Op.SExt, Ty.I64, v) : Emit(Op.Trunc, Ty.I32, v);
            a.Add(v);
        }
        Inst call = Emit(Op.Call, mem ? Ty.None : one is { } r ? TyOf(Held(r.Ty)) : TyOf(ft.Base!));
        call.Fn = f;
        call.Args = [.. a];
        if (one is { } part) StorePart(result = Temp(ft.Base!), part, call);
        return result ?? call;
    }

    /// <summary>A variadic function that asm defines finds its arguments where the system's convention has them: here they are
    /// arguments like others of a function in between.</summary>
    private Inst AsmVariadic(Expr e, Func f)
    {
        CType[] types = [.. e.Args.Select(x => x.Ty.Unq)];
        CType ret = f.Ty.Base!, t = CType.Function(ret, types, false, false);
        var between = new Func
        {
            Name = f.Name, Ty = t, Pos = e.Pos, Static = true, NoInline = true, NoReturn = f.NoReturn,
            Asm = Backend.SysV.Between(f, ret, types, true, PartsOf) ?? throw Unsupported(e.Pos, $"an argument of '{f.Name}', which asm defines"),
        };
        return Call(new Expr(ExprKind.Call, e.Ty, e.Pos) { A = new Expr(ExprKind.FuncRef, t.Ptr, e.Pos) { Fn = between }, Args = e.Args, C = e.C, Post = e.Post, I = e.I });
    }

    private Inst Call(Expr e)
    {
        CType ft = e.A!.Ty.Base!, ret = ft.Base!;
        // Run the constructors and destructors of C++ thread-locals; C has none.
        if (e.A.Fn is { Runtime: true, HasBody: false, Fallback: null, Name: "__ftl_tls_init" or "__ftl_tls_fini" }) return I32(0);
        Func? direct = e.A.Kind == ExprKind.FuncRef ? Target(e.A.Fn!, e.Pos) : null;
        if (direct is { Weak: true, HasBody: false }) direct = null;
        if (direct is { Host: not null, Ty.Variadic: true }) return AsmVariadic(e, direct);
        if (direct != null && Printf(direct, e.Args, e.Post) is { } pieces) return pieces;
        Inst? callee = direct == null ? Value(e.A) : null;
        var a = new List<Inst>();
        Inst? result = null;
        bool mem = InMemory(ret);
        Part? one = mem ? null : ResultPart(ret);
        if (ret.IsMemory) result = e.C != null ? Addr(e.C) : Temp(ret);
        if (mem) a.Add(result!);
        int fixedCount = ft.NoProto || (ft.OldStyle && !ft.Variadic) ? e.Args.Length : ft.Params.Length;
        int vaAt = a.Count;
        var named = new Inst[Math.Min(fixedCount, e.Args.Length)];
        var pass = new List<Inst>();
        Inst[]? early = e.Post ? FromRight(e.Args, (int)e.I) : null;
        for (int k = 0; k < named.Length; k++)
        {
            CType t = e.Args[k].Ty.Unq;
            Inst v = early?[k] ?? Value(e.Args[k]);
            if (PartsOf(t) is { } parts) { named[k] = v; foreach (Part p in parts) pass.Add(LoadPart(v, p)); continue; }
            if (t.IsMemory && e.Args[k].Kind != ExprKind.Obj)
            {
                // The callee's own copy.
                Inst c = Temp(t);
                Copy(c, v, t.Size);
                v = c;
            }
            named[k] = v;
            pass.Add(v);
        }
        if (ft.Variadic)
        {
            // Variable arguments in consecutive 8-byte slots of the caller's frame; va_list points at them.
            long size = 0;
            for (int k = fixedCount; k < e.Args.Length; k++) size += SlotSize(e.Args[k].Ty);
            Inst slots = Alloca(Math.Max(size, 8), 16);
            long at = 0;
            for (int k = fixedCount; k < e.Args.Length; k++)
            {
                CType t = e.Args[k].Ty.Unq;
                Inst v = early?[k] ?? Value(e.Args[k]);
                if (t.IsMemory) Copy(Offset(slots, at), v, t.Size);
                else if (t.IsHalf) StoreHalf(slots, v, t, at);
                else
                {
                    if (v.Ty == Ty.I32) v = Emit(t.IsUnsigned ? Op.ZExt : Op.SExt, Ty.I64, v);
                    Emit(Op.Store, Ty.None, slots, v, imm: at).Mem = v.Ty switch { Ty.F64 => Mem.F64, Ty.F32 => Mem.F32, _ => Mem.I64 };
                }
                at += SlotSize(t);
            }
            a.Add(slots);
        }
        if (_ub) UbArguments(e, named);
        a.AddRange(pass);
        Inst call = Emit(Op.Call, mem ? Ty.None : one is { } r ? TyOf(Held(r.Ty)) : TyOf(ret), callee);
        call.Fn = direct;
        call.Args = [.. a];
        if (e.A is { Kind: ExprKind.Deref, Fn: { } slot }) (_f.Virtual ??= []).Add((call, slot, null));
        if (e.Throws) CheckExc(call, direct is { NoReturn: true });
        if (direct is { NoReturn: true })
        {
            if (!_b.Closed) _b.Add(new Inst(Op.Unreachable, Ty.None));
            Dead();
            // What follows is unreachable, but what it computes must have a value.
            if (ret.IsMemory) return Temp(ret);
            return TyOf(ret) switch { Ty.None or Ty.I32 => I32(0), Ty.I64 => I64(0), var t => Float(t, 0) };
        }
        if (one is { } got) StorePart(result!, got, call);
        return result ?? call;
    }

    /// <summary>The arguments' values, computed from the last one to the first when that can be seen: as GCC does on this
    /// machine, and FTLC where they make no objects. Null: from the left.</summary>
    private Inst[]? FromRight(Expr[] args, int first)
    {
        if (Ftlc.Target.Current.Arch == Arch.A64 || args.Length < first + 2) return null;
        int effects = 0, objects = 0;
        bool loads = false, scalar = true;
        for (int k = first; k < args.Length; k++)
        {
            if (Any(args[k], static x => x.Kind is ExprKind.Call or ExprKind.Assign or ExprKind.AssignOp or ExprKind.IncDec or ExprKind.StmtExpr)) effects++;
            else loads |= Any(args[k], static x => x.Kind == ExprKind.Deref || x is { Kind: ExprKind.Var, V: { Global: true } or { AddrTaken: true } });
            if (Any(args[k], static x => x.Kind is ExprKind.StmtExpr or ExprKind.Init or ExprKind.Obj or ExprKind.Live
                || (x.Kind is ExprKind.Call or ExprKind.Assign or ExprKind.Cond && x.Ty.IsMemory))) { objects++; scalar &= !args[k].Ty.IsMemory; }
        }
        if (objects > 1 || !scalar || effects < 1 || (effects < 2 && !loads)) return null;
        var v = new Inst[args.Length];
        for (int k = 0; k < first; k++) v[k] = Value(args[k]);
        for (int k = args.Length - 1; k >= first; k--) v[k] = Value(args[k]);
        return v;
    }

    private static bool Any(Expr? e, Predicate<Expr> f)
    {
        if (e == null) return false;
        if (f(e) || Any(e.A, f) || Any(e.B, f) || Any(e.C, f)) return true;
        foreach (Expr x in e.Args) if (Any(x, f)) return true;
        return false;
    }

    /// <summary>What a variable argument takes of the caller's slots; a long double that is computed as double is passed as one.</summary>
    private static long SlotSize(CType t) => t.Kind == TypeKind.LDouble && !t.IsX87 ? 8 : (t.Size + 7) / 8 * 8;

    /// <summary>The bytes that an access to a scalar moves.</summary>
    private static long AccessSize(CType t) => t.Kind == TypeKind.LDouble && !t.IsX87 ? 8 : t.Size;

    private Inst VaArg(Expr e)
    {
        CType t = e.Ty;
        Inst ap = Addr(e.A!);
        Inst p = LoadPtr(ap);
        long step = SlotSize(t);
        Store(ap, Emit(Op.Add, Ty.I64, p, I64(step)), CType.Void.Ptr);
        if (t is { Kind: TypeKind.Float, Variant: 0 }) return Emit(Op.FTrunc, Ty.F32, Emit(Op.Load, Ty.F64, p).With(Mem.F64));
        if (t.IsMemory)
        {
            Inst c = Temp(t);
            Copy(c, p, t.Size);
            return c;
        }
        return Load(p, t);
    }

    private Inst Builtin(Expr e)
    {
        Ty ty = TyOf(e.Ty);
        Expr[] x = e.Args;
        switch (e.Name)
        {
            case "as":
                if (e.Ty.IsMemory && x[0].Ty.IsMemory) return Value(x[0]);
                {
                    Inst v = Value(x[0]);
                    Inst s = x[0].Ty.IsMemory ? v : Temp(e.Ty.Size > x[0].Ty.Size ? e.Ty : x[0].Ty);
                    if (s != v) Store(s, v, x[0].Ty.Unq);
                    return Load(s, e.Ty.Unq);
                }
            case "splat" or "shuffle" or "convertvector" or "vselect": return VectorBuiltin(e);
            case "unreachable" or "trap":
                if (e.Name == "trap") Emit(Op.Trap, Ty.None);
                else if (Checked(Support.Checks.Unreachable)) UbReport(Ub.Unreachable, e.Pos, null, null, null);
                if (!_b.Closed) _b.Add(new Inst(Op.Unreachable, Ty.None));
                Start(NewBlock());
                return I32(0);
            case "clz" or "ctz" when e.I != 0 && Checked(Support.Checks.Builtin):
            {
                Inst v = Value(x[0]);
                UbCheck(Emit(Op.Eq, Ty.I32, v, Int(v.Ty, 0)), Ub.Builtin, e.Pos, null, null, null, e.Name == "clz" ? 0x800 : 0);
                return Emit(Op.Trunc, Ty.I32, Wide(Emit(e.Name == "clz" ? Op.Clz : Op.Ctz, v.Ty, v)));
            }
            case "clz": return Emit(Op.Trunc, Ty.I32, Wide(Emit(Op.Clz, TyOf(x[0].Ty), Value(x[0]))));
            case "ctz": return Emit(Op.Trunc, Ty.I32, Wide(Emit(Op.Ctz, TyOf(x[0].Ty), Value(x[0]))));
            case "popcnt": return Emit(Op.Trunc, Ty.I32, Wide(Emit(Op.Popcnt, TyOf(x[0].Ty), Value(x[0]))));
            case "bswap": return Emit(Op.Bswap, ty, Value(x[0]));
            case "mulhu": { Inst a = Value(x[0]); return Emit(Op.MulHU, Ty.I64, a, Value(x[1])); }
            case "mulhs": { Inst a = Value(x[0]); return Emit(Op.MulHS, Ty.I64, a, Value(x[1])); }
            case "fabs": return Emit(Op.FAbs, ty, Value(x[0]));
            case "sqrt": return Emit(Op.FSqrt, ty, Value(x[0]));
            case "copysign": { Inst a = Value(x[0]); return Emit(Op.FCopysign, ty, a, Value(x[1])); }
            case "round": return Emit(Op.FRound, ty, Value(x[0]), imm: e.I);
            case "fma" when !Ftlc.Target.Current.FusedMultiply:
            {
                Inst a = Value(x[0]), b = Value(x[1]);
                return CallRuntime(ty == Ty.F64 ? "__ftl_fma_soft" : "fmaf", a, b, Value(x[2]))!;
            }
            case "fma": { Inst a = Value(x[0]), b = Value(x[1]); return Emit(Op.Fma, ty, a, b, Value(x[2])); }
            case "bits": return Emit(Op.FBits, ty, Value(x[0]));
            case "is_consteval": return Emit(Op.Const, Ty.I32, imm: 0);
            case "frombits": return Emit(Op.BitsF, ty, Value(x[0]));
            case "alloca": return CallRuntime("__ftl_alloca", Value(x[0]), I64(Math.Max(16, e.I)))!;
            case "frame_address": return Alloca(16, 16);
            case "co_size" or "co_suspend": return CoBuiltin(e);
            case "syscall":
            {
                Inst call = new(Op.Syscall, Ty.I64) { Args = [.. x.Select(Value)] };
                return _b.Add(call);
            }
            case "asm_op":
            {
                var a = x.Select(Value).ToList();
                while (a.Count < 3) a.Add(I64(0));
                Inst i = new(Op.AsmOp, Ty.I64) { Imm = e.I };
                if (a.Count == 3) (i.A, i.B, i.C) = (a[0], a[1], a[2]);
                else i.Args = [.. a];
                return _b.Add(i);
            }
            case "vop" or "vop3" or "vopk" or "vtoint" or "vtof" or "vsplat" or "vsplatf" or "vgop" or "vmaskload" or "vmaskstore" or "vmload" or "vmstore" or "vmov" or "ymov" or "zmov" or "vstr" or "vbad" or "asm_unknown": return X86Builtin(e);
            default: throw Unsupported(e.Pos, "the builtin " + e.Name);
        }
        Inst Wide(Inst v) => v.Ty == Ty.I64 ? v : Emit(Op.ZExt, Ty.I64, v);
    }
}

internal static class InstExtensions
{
    public static Inst With(this Inst i, Mem m) { i.Mem = m; return i; }
}
