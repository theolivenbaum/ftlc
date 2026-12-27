using Ftlc.Backend;
using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>Accesses to objects of _Atomic types. Up to 8 bytes the machine does them; 16 bytes, and other sizes under a lock,
/// the runtime, as for the __atomic builtins.</summary>
public sealed partial class Lower
{
    private static bool Atomic(CType t) => (t.Q & Quals.Atomic) != 0;
    private static bool OneAccess(CType t) => t.Size is 1 or 2 or 4 or 8;

    /// <summary>The value read; of a type in memory, the address of a copy.</summary>
    private Inst AtomicLoad(Inst a, CType t)
    {
        CType plain = t.Unq;
        if (t.IsMemory)
        {
            Inst copy = Temp(t);
            if (OneAccess(t)) StoreWord(copy, AtomicWord(a, t.Size), t.Size);
            else if (t.Size == 16) CallRuntime("__ftl_atomic_load16", a, copy);
            else Locked(a, () => Copy(copy, a, t.Size));
            return copy;
        }
        if (Ftlc.Target.Current.Arch != Arch.A64)
        {
            Inst i = Load(a, plain);
            // Under the extension of a 4-byte pointer.
            (i.Op == Op.Load ? i : i.A!).Volatile = true;
            return i;
        }
        Inst w = AtomicWord(a, AccessSize(t));
        if (t.IsFloat) return Emit(Op.BitsF, TyOf(plain), TyOf(plain) == Ty.F32 ? Emit(Op.Trunc, Ty.I32, w) : w);
        if (TyOf(plain) == Ty.I64) return w;
        w = Emit(Op.Trunc, Ty.I32, w);
        return t.Size == 1 ? Emit(t.IsUnsigned ? Op.ZExt8 : Op.SExt8, Ty.I32, w) : t.Size == 2 ? Emit(t.IsUnsigned ? Op.ZExt16 : Op.SExt16, Ty.I32, w) : w;
    }

    private Inst AtomicWord(Inst a, long size) => Emit(Op.AsmOp, Ty.I64, I64(0), a, I64(0), AsmKind.AtomicLoad | size << 8);

    private static Mem Word(long size) => size switch { 1 => Mem.I8, 2 => Mem.I16, 4 => Mem.I32, _ => Mem.I64 };

    private Inst LoadWord(Inst a, long size)
    {
        Inst i = Emit(Op.Load, size == 8 ? Ty.I64 : Ty.I32, a);
        i.Mem = Word(size);
        return size == 8 ? i : Emit(Op.ZExt, Ty.I64, i);
    }

    private void StoreWord(Inst a, Inst v, long size) =>
        Emit(Op.Store, Ty.None, a, size == 8 ? v : Emit(Op.Trunc, Ty.I32, v)).Mem = Word(size);

    private void Locked(Inst a, Action access)
    {
        CallRuntime("__ftl_atomic_lock", a);
        access();
        CallRuntime("__ftl_atomic_unlock", a);
    }

    /// <summary>Stores a value that is in memory.</summary>
    private void AtomicStore(Inst a, Inst from, CType t)
    {
        if (OneAccess(t)) Emit(Op.AsmOp, Ty.I64, I64(0), a, LoadWord(from, t.Size), AsmKind.Xchg | t.Size << 8);
        else if (t.Size == 16) CallRuntime("__ftl_atomic_rmw16", a, from, I64(0), I32(6));
        else Locked(a, () => Copy(a, from, t.Size));
    }

    /// <summary>Replaces a value in memory by one computed from it; returns copies of both.</summary>
    private (Inst Old, Inst New) AtomicMemoryStep(Inst a, CType t, Func<Inst, Inst> step)
    {
        Inst old = Temp(t), next = Temp(t);
        if (!OneAccess(t) && t.Size != 16)
        {
            // The step only computes: what the operand calls is done by now.
            Locked(a, () =>
            {
                Copy(old, a, t.Size);
                Copy(next, step(old), t.Size);
                Copy(a, next, t.Size);
            });
            return (old, next);
        }
        Copy(old, AtomicLoad(a, t), t.Size);
        Block loop = NewBlock(), again = NewBlock(), done = NewBlock();
        Go(loop);
        Start(loop);
        Copy(next, step(old), t.Size);
        if (t.Size == 16)
        {
            // It leaves what it found in old.
            CondGo(Emit(Op.Ne, Ty.I32, CallRuntime("__ftl_atomic_cas16", a, old, next)!, I32(0)), done, again);
            Start(again);
        }
        else
        {
            Inst want = LoadWord(old, t.Size);
            Inst got = Emit(Op.AsmOp, Ty.I64, want, a, LoadWord(next, t.Size), AsmKind.Cas | t.Size << 8);
            Inst same = t.Size == 8 ? Emit(Op.Eq, Ty.I32, got, want)
                : Emit(Op.Eq, Ty.I32, Emit(Op.Shl, Ty.I64, Emit(Op.Xor, Ty.I64, got, want), I32((int)(64 - 8 * t.Size))), I64(0));
            CondGo(same, done, again);
            Start(again);
            StoreWord(old, got, t.Size);
        }
        Go(loop);
        Start(done);
        return (old, next);
    }
}
