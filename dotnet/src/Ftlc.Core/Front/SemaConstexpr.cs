namespace Ftlc.Front;

// C23 constexpr objects: objects like others, whose values are known wherever they are named.
public sealed partial class Parser
{
    /// <summary>Keeps the value of a constexpr object, which must be a constant.</summary>
    private void RememberConstant(Var v, List<InitItem> items)
    {
        if (v.Ty.IsAggregate)
        {
            if (v.Data == null) StaticInit(v = v.Shadow = new Var { Name = v.Name, Ty = v.Ty, Pos = v.Pos, Global = true, Static = true }, items);
            if (v.Relocs.Count > 0) throw Err(v.Pos, "a pointer in a constexpr object must be null");
            return;
        }
        Expr e = items[0].Value;
        if (!Eval(e, out Const c)) throw Err(e.Pos, $"the initializer of the constexpr object '{v.Name}' is not a constant");
        if (c.IsAddress || (v.Ty.IsPtr && c.I != 0)) throw Err(e.Pos, "a constexpr pointer must be null");
        if (!v.Ty.IsComplex) v.Value = Literal(c, v.Ty.Unq, e.Pos);
    }

    /// <summary>The value of a constexpr object or of a part of one; null: it is none.</summary>
    private Expr? ConstexprValue(Expr e)
    {
        if (e.Kind == ExprKind.Var) return e.V!.Value is { } known && Eval(known, out Const k) ? Literal(k, known.Ty, e.Pos) : null;
        if (e.Kind is not (ExprKind.Member or ExprKind.Deref) || e.Fld is { BitWidth: > 0 } || !e.Ty.IsScalar || e.Ty.IsMemory) return null;
        long at = 0;
        for (Expr x = e; ;)
        {
            switch (x.Kind)
            {
                case ExprKind.Member: at += x.Fld!.Offset; x = x.A!; continue;
                case ExprKind.Deref: x = x.A!; continue;
                case ExprKind.Decay: x = x.A!; continue;
                case ExprKind.Add when x.B is { Kind: ExprKind.Int }: at += x.B.I; x = x.A!; continue;
                case ExprKind.Var when (x.V!.Shadow ?? (x.V.IsConstexpr ? x.V : null)) is { Data: { } d } && !x.V.Ty.IsPtr && at >= 0 && at + e.Ty.Size <= d.Length:
                    Const c = default;
                    Read(d.AsSpan((int)at), e.Ty.Unq, ref c);
                    return Literal(c, e.Ty.Unq, e.Pos);
                default: return null;
            }
        }
    }
}
