using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>A test of the exception flag after a call: gone again when the callee turns out never to throw.</summary>
public readonly record struct ExcCheck(Inst Call, Inst Test, bool Escapes);

// What C++ adds: temporaries and their cleanups, and ways out of a function by an exception. An exception is a pointer
// in a thread-local variable; after each call that may throw it is tested, and the cleanups that are due run in blocks
// ("pads") at the end of the function.
public sealed partial class Lower
{
    private sealed class Clean
    {
        public Expr? E;
        public Inst? Flag;                  // of a conditional part of an expression: whether it is due
        public Clean? Up;
        public bool EhOnly, Terminate, Try;
        public Block? Pad;
        public Stmt? In;                    // the block that it belongs to
    }

    private readonly Func<string, Var>? _libVar;
    private readonly Func<string, Func>? _libFunc;
    private Clean? _due, _base;
    private Block? _rootPad, _dead;
    private int _cond;
    private Stmt? _block;
    private readonly List<Clean> _pads = [];
    private readonly Dictionary<LabelDef, Clean?> _labelDue = [];
    private Dictionary<LabelDef, HashSet<Stmt>>? _around;

    private void ResetCxx()
    {
        _due = _base = null;
        _rootPad = _dead = null;
        _cond = 0;
        _block = null;
        _pads.Clear();
        _labelDue.Clear();
        _around = null;
        if (_src.X is not { } x) return;
        if (_src.Ty.X is { NoThrow: true } || (x.Cls == null && _src.Name is "main" or "__ftl_init")) _due = _base = new Clean { Terminate = true };
    }

    private Block? _post;

    /// <summary>A return in a function with postconditions: they come first.</summary>
    private void ToPost(Inst? v)
    {
        if (v != null && _src.X!.Result is { } r) Store(SlotOf(r), v, Held(r));
        Go(_post ??= NewBlock());
        Dead();
    }

    private static CType Held(Var r) => r.Ty.Kind is TypeKind.Ref or TypeKind.RRef ? r.Ty.Base!.Ptr : r.Ty;

    private void Postconditions(Stmt post)
    {
        // The end of main returns 0.
        if (!_b.Closed) ToPost(_f.Ret == Ty.None ? null : _f.Ret is Ty.F32 or Ty.F64 ? Float(_f.Ret, 0) : Int(_f.Ret, 0));
        if (_post == null) return;
        Start(_post);
        _post = null;
        Statement(post);
        if (_b.Closed) return;
        Release();
        Emit(Op.Ret, Ty.None, _f.Ret == Ty.None || _src.X!.Result is not { } r ? null : Load(SlotOf(r), Held(r)));
        Dead();
    }

    private Inst ExcAddr()
    {
        Inst i = Emit(Op.TlsAddr, Ty.I64);
        i.Sym = _libVar!("__ftl_exc");
        return i;
    }

    private Block PadOf(Clean? c)
    {
        if (c == null) return _rootPad ??= NewBlock();
        if (c.Pad == null)
        {
            c.Pad = NewBlock();
            if (!c.Try) _pads.Add(c);
            // What comes after it is known to be reached before a try block around it is done.
            if (!c.Try && !c.Terminate) PadOf(c.Up);
        }
        return c.Pad;
    }

    private static bool Escapes(Clean? c) { for (; c != null; c = c.Up) if (c.Try || c.Terminate) return false; return true; }

    /// <summary>After a call that may throw.</summary>
    private void CheckExc(Inst call, bool always)
    {
        if (_b.Closed) return;
        Clean? to = _due;
        // Only something to do or somebody to tell matters.
        if (always) { (_f.Checks ??= []).Add(new ExcCheck(call, call, Escapes(to))); Go(PadOf(to)); return; }
        Inst p = Emit(Op.Load, Ty.I64, ExcAddr()).With(Mem.I64);
        Inst t = Emit(Op.Ne, Ty.I32, p, I64(0));
        (_f.Checks ??= []).Add(new ExcCheck(call, t, Escapes(to)));
        Block next = NewBlock();
        CondGo(t, PadOf(to), next);
        Start(next);
    }

    private void Unwinding()
    {
        if (!_b.Closed) { if (Escapes(_due)) _f.Throws = true; Go(PadOf(_due)); }
        Dead();
    }

    /// <summary>What follows cannot be reached.</summary>
    private void Dead() => Start(_dead = NewBlock());

    private void Push(Expr? e, bool ehOnly)
    {
        if (e == null) return;
        var c = new Clean { E = e, Up = _due, EhOnly = ehOnly, In = _block };
        if (_cond > 0)
        {
            c.Flag = Alloca(4, 4);
            var zero = new Inst(Op.Const, Ty.I32) { Block = _f.Entry };
            var st = new Inst(Op.Store, Ty.None) { A = c.Flag, B = zero, Mem = Mem.I32, Block = _f.Entry };
            _f.Entry.Insts.Insert(_allocas, zero);
            _f.Entry.Insts.Insert(_allocas + 1, st);
            Emit(Op.Store, Ty.None, c.Flag, I32(1)).Mem = Mem.I32;
        }
        _due = c;
    }

    private void RunOne(Clean c)
    {
        int cond = _cond;
        _cond = 0;
        if (c.Flag != null)
        {
            Block yes = NewBlock(), end = NewBlock();
            CondGo(Emit(Op.Load, Ty.I32, c.Flag).With(Mem.I32), yes, end);
            Start(yes);
            Emit(Op.Store, Ty.None, c.Flag, I32(0)).Mem = Mem.I32;
            Discard(c.E!);
            Go(end);
            Start(end);
        }
        else Discard(c.E!);
        _cond = cond;
    }

    /// <summary>Runs what is due down to <paramref name="to"/>, on the way out without an exception.</summary>
    private void RunDown(Clean? to)
    {
        while (_due != to && _due != null)
        {
            Clean c = _due;
            _due = c.Up;
            if (!c.EhOnly && c.E != null && !_b.Closed && _b != _dead) RunOne(c);
        }
        _due = to;
    }

    private void Leave(Clean? to)
    {
        Clean? was = _due;
        RunDown(to);
        _due = was;
    }

    private void EmitPads()
    {
        if (_pads.Count == 0 && _rootPad == null) return;
        var terminate = new Clean { Terminate = true };
        for (int k = 0; k < _pads.Count; k++)
        {
            Clean c = _pads[k];
            Start(c.Pad!);
            if (c.Terminate)
            {
                CallCxx("__ftl_uncaught");
                _b.Add(new Inst(Op.Unreachable, Ty.None));
                continue;
            }
            Inst a = ExcAddr();
            Inst slot = Alloca(8, 8);
            Emit(Op.Store, Ty.None, slot, Emit(Op.Load, Ty.I64, a).With(Mem.I64)).Mem = Mem.I64;
            Emit(Op.Store, Ty.None, ExcAddr(), I64(0)).Mem = Mem.I64;
            _due = terminate;
            RunOne(c);
            if (_b.Closed) continue;
            Emit(Op.Store, Ty.None, ExcAddr(), Emit(Op.Load, Ty.I64, slot).With(Mem.I64)).Mem = Mem.I64;
            Go(PadOf(c.Up));
        }
        _due = null;
        if (_rootPad == null) return;
        Start(_rootPad);
        if (_src.X is { Actor: true }) EndDestroy();
        Release();
        Emit(Op.Ret, Ty.None, _f.Ret == Ty.None ? null : _f.Ret is Ty.F32 or Ty.F64 ? Float(_f.Ret, 0) : Int(_f.Ret, 0));
    }

    private void CallCxx(string name)
    {
        Inst call = Emit(Op.Call, Ty.None);
        call.Fn = _libFunc!(name);
        call.Args = [];
    }

    // ---- statements ----

    private void CxxStatement(Stmt s)
    {
        if (s.Kind == StmtKind.Cleanup) { Push(s.E, s.Lo != 0); return; }
        // Try: Body, and what to do with an exception in Else.
        Clean? was = _due;
        var c = new Clean { Try = true, Up = was, In = _block };
        _due = c;
        Statement(s.Body!);
        _due = was;
        if (c.Pad == null) return;
        Block end = NewBlock();
        Go(end);
        Start(c.Pad);
        if (_src.X is { Actor: true }) PassDestroy(PadOf(was));
        Statement(s.Else!);
        Go(end);
        Start(end);
    }

    private void GotoCxx(LabelDef to)
    {
        if (_labelDue.TryGetValue(to, out Clean? d)) { Leave(d); return; }
        if (_around == null) { _around = []; Around(_src.Body!, []); }
        if (!_around.TryGetValue(to, out HashSet<Stmt>? blocks)) return;
        Clean? c = _due;
        while (c != _base && c != null && (c.Try || c.In == null || !blocks.Contains(c.In))) c = c.Up;
        Leave(c);
    }

    private void Around(Stmt? s, List<Stmt> blocks)
    {
        if (s == null) return;
        if (s.Kind == StmtKind.Label) _around![s.Label!] = [.. blocks];
        Around(s.Init, blocks);
        Around(s.Body, blocks);
        Around(s.Else, blocks);
        if (s.Items == null) return;
        blocks.Add(s);
        foreach (Stmt x in s.Items) Around(x, blocks);
        blocks.RemoveAt(blocks.Count - 1);
    }

    // ---- expressions ----

    /// <summary>A full-expression: its value, then what its temporaries left to do.</summary>
    private Inst FullValue(Expr e, bool address)
    {
        Clean? was = _due;
        int cond = _cond;
        _cond = 0;
        Expr a = e.A!;
        Inst v = address ? Addr(a) : Value(a);
        if (!address && a.Ty.IsMemory && _due != was) { Inst c = Temp(a.Ty); Copy(c, v, a.Ty.Size); v = c; }
        RunDown(was);
        _cond = cond;
        return v;
    }

    private void FullDiscard(Expr e)
    {
        Clean? was = _due;
        int cond = _cond;
        _cond = 0;
        Discard(e.A!);
        RunDown(was);
        _cond = cond;
    }

    private Inst GuardValue(Expr e)
    {
        Clean? was = _due;
        if (e.B != null) Push(e.B, true);
        Inst v = I32(0);
        if (e.Ty.Kind == TypeKind.Void) Discard(e.A!); else v = Value(e.A!);
        // The temporaries inside stay due; what was only for exceptions is over.
        var keep = new List<Clean>();
        for (Clean? c = _due; c != was && c != null; c = c.Up) if (!c.EhOnly) keep.Add(c);
        _due = was;
        for (int k = keep.Count - 1; k >= 0; k--) _due = new Clean { E = keep[k].E, Flag = keep[k].Flag, Up = _due, In = keep[k].In };
        return v;
    }

    private Inst CxxValue(Expr e)
    {
        switch (e.Kind)
        {
            case ExprKind.Obj: Discard(e.A!); return VarAddr(e.V!);
            case ExprKind.Full: if (e.Ty.Kind == TypeKind.Void) { FullDiscard(e); return I32(0); } return FullValue(e, false);
            case ExprKind.Live:
            {
                Inst v = I32(0);
                if (e.A!.Ty.Kind == TypeKind.Void) Discard(e.A); else v = Value(e.A);
                Push(e.B, e.Post);
                return v;
            }
            case ExprKind.Guard: return GuardValue(e);
            case ExprKind.Unwind: Unwinding(); return I32(0);
            case ExprKind.RetSlot: return _sret!;
            case ExprKind.Init:
                if (e.A != null) InitInto(Addr(e.A), e.A.Ty, e.Items!);
                else { Inst to = Value(e.B!); Copy(to, Value(e.C!), e.I); }
                return I32(0);
        }
        throw new InvalidOperationException("not an expression to compile: " + e.Kind);
    }

    /// <summary>Decides which tests of the exception flag are needed: a function throws when one it calls does and
    /// nothing inside stops that.</summary>
    public static void PruneChecks(List<Function> fs)
    {
        if (!fs.Exists(f => f.Checks != null)) return;
        var of = new Dictionary<Func, Function>();
        foreach (Function f in fs) of[f.Source!] = f;
        bool Throws(Inst call) => call.Fn == null || (of.TryGetValue(call.Fn, out Function? g) ? g.Throws || g.Source!.X == null && Backend.MachineCode.Is(call.Fn) : call.Fn.X != null);
        for (bool more = true; more;)
        {
            more = false;
            foreach (Function f in fs)
            {
                if (f.Throws || f.Checks == null) continue;
                foreach (ExcCheck c in f.Checks) if (c.Escapes && Throws(c.Call)) { f.Throws = more = true; break; }
            }
        }
        foreach (Function f in fs)
        {
            if (f.Checks == null) continue;
            foreach (ExcCheck c in f.Checks)
                if (c.Test != c.Call && !Throws(c.Call)) { c.Test.Op = Op.Const; c.Test.A = c.Test.B = null; c.Test.Imm = 0; }
            f.Checks = null;
        }
    }
}
