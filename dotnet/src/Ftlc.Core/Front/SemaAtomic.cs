namespace Ftlc.Front;

// Plain reads, writes and updates of _Atomic complex numbers, vectors and halves: their arithmetic is made of several expressions.
// Those of the others are in IR/LowerAtomic.cs.
public sealed partial class Parser
{
    private bool IsLockedAtomic(Expr e) => (e.Ty.Q & Quals.Atomic) != 0 && (e.Ty.IsHalf || e.Ty.IsComplex || e.Ty.IsVector) && e.IsLvalue && _unevaluated == 0 && _fn != null;

    private Expr AtomicRead(Expr l) => LoadValue(MakeAddr(l, l.Pos), l.Ty.Unq, l.Pos);

    private Expr AtomicWrite(Expr l, Expr r, int pos)
    {
        var (set, v) = Once(ConvertAssign(r, l.Ty.Unq, pos));
        return Then(set, Then(StoreValue(MakeAddr(l, pos), VarRef(v, pos), l.Ty.Unq, pos), VarRef(v, pos)));
    }

    /// <summary>old = *p; do new = step(old); while (!compare_exchange(p, &amp;old, new)).</summary>
    private Expr AtomicUpdate(Expr l, Func<Expr, Expr> step, bool post, int pos)
    {
        CType t = l.Ty.Unq;
        var (address, p) = Once(MakeAddr(l, pos));
        Var old = NewTemp(t, pos), fresh = NewTemp(t, pos);
        Expr read = MakeAssign(VarRef(old, pos), LoadValue(VarRef(p, pos), t, pos), pos);
        Expr next = MakeAssign(VarRef(fresh, pos), Cast(step(VarRef(old, pos)), t), pos);
        Expr done = IsWide(t) ? CompareExchangeWide(VarRef(p, pos), MakeAddr(VarRef(old, pos), pos), fresh, pos)
            : CompareExchange(VarRef(p, pos), MakeAddr(VarRef(old, pos), pos), ToBits(VarRef(fresh, pos), t, pos), pos);
        var loop = new Stmt(StmtKind.DoWhile, pos) { E = Not(done), Body = new Stmt(StmtKind.Expr, pos) { E = next } };
        var body = new Expr(ExprKind.StmtExpr, CType.Void, pos) { Body = new Stmt(StmtKind.Block, pos) { Items = [loop] } };
        return Sequence([address, read, body], VarRef(post ? old : fresh, pos));
    }
}
