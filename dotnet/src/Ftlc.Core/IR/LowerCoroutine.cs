using Ftlc.Front;

namespace Ftlc.IR;

// Suspensions, for IR/Coroutines.cs to cut at. A coroutine that is destroyed unwinds with an exception that is none, 1,
// which no handler takes.
public sealed partial class Lower
{
    private Inst CoBuiltin(Expr e)
    {
        if (e.Name == "co_size") return Mark(e.Fn!, Ty.I64, Value(e.Args[0]));
        Inst h = Value(e.Args[0]);
        Mark(_src, Ty.None, Value(e.Args[1]));
        Inst cmd = Emit(Op.Load, Ty.I32, h, imm: Coroutines.CmdAt).With(Mem.I8);
        Block told = NewBlock(), on = NewBlock();
        CondGo(cmd, told, on);
        Start(told);
        Inst call = Emit(Op.Call, Ty.None);
        call.Fn = _libFunc!("__ftl_co_resumed");
        call.Args = [h];
        CheckExc(call, true);
        Start(on);
        return I32(0);
    }

    /// <summary>A direct call of an actor is a mark, never a call.</summary>
    private Inst Mark(Func actor, Ty ty, Inst a)
    {
        Inst i = Emit(Op.Call, ty);
        i.Fn = actor;
        i.Args = [a];
        return i;
    }

    private void PassDestroy(Block up)
    {
        Block next = NewBlock();
        CondGo(Emit(Op.Eq, Ty.I32, Emit(Op.Load, Ty.I64, ExcAddr()).With(Mem.I64), I64(1)), up, next);
        Start(next);
    }

    private void EndDestroy()
    {
        Inst a = ExcAddr(), p = Emit(Op.Load, Ty.I64, a).With(Mem.I64);
        Emit(Op.Store, Ty.None, a, Emit(Op.Select, Ty.I64, Emit(Op.Eq, Ty.I32, p, I64(1)), I64(0), p)).With(Mem.I64);
    }
}
