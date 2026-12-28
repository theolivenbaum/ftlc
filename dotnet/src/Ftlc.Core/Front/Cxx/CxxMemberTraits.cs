using Ftlc.Support;

namespace Ftlc.Front;

// __builtin_is_corresponding_member and __builtin_is_pointer_interconvertible_with_class: what they ask depends on the
// classes and on the values of the pointers, so the answer is a comparison with the offsets for which it is 'yes'.
public sealed partial class Parser
{
    private Expr MemberPointerTrait(bool pair)
    {
        int pos = P;
        Advance();
        List<Expr> a = ArgsOf();
        if (a.Count != (pair ? 2 : 1)) throw Err(pos, "wrong number of arguments of a trait of pointers to members");
        for (int k = 0; k < a.Count; k++)
        {
            a[k] = XRvalue(Settled(a[k]));
            if (a[k].Ty.Kind != TypeKind.MemPtr) throw Err(a[k].Pos, "the argument must be a pointer to a data member");
        }
        Expr no = BoolLit(false, pos);
        if (_pat || a.Exists(e => e.Ty.Base!.Kind == TypeKind.Func)) return no;
        CType c = a[0].Ty.X!.Class!;
        Expr first = no;
        var v = new Expr[a.Count];
        for (int k = 0; k < v.Length; k++)
        {
            if (a[k].Kind == ExprKind.Int) { v[k] = a[k]; continue; }
            var (set, var) = Once(a[k]);
            first = first == no ? ToVoid(set, pos) : new Expr(ExprKind.Comma, CType.Void, pos) { A = first, B = ToVoid(set, pos) };
            v[k] = VarRef(var, pos);
        }
        // The answer: some pair of offsets fits.
        Expr r = no;
        Expr At(int k, long offset) => v[k].Kind == ExprKind.Int ? BoolLit(v[k].I == offset + 1, pos)
            : new Expr(ExprKind.Eq, CType.Bool, pos) { A = CopyLvalue(v[k], pos), B = new Expr(ExprKind.Int, v[k].Ty.Unq, pos) { I = offset + 1 } };
        void Or(Expr x) => r = r.Kind == ExprKind.Int ? r.I != 0 ? r : x : x.Kind == ExprKind.Int && x.I == 0 ? r : new Expr(ExprKind.LogOr, CType.Bool, pos) { A = r, B = x };
        void Both(long x, long y)
        {
            Expr p = At(0, x), q = At(1, y);
            Or(p.Kind == ExprKind.Int ? p.I != 0 ? q : p : q.Kind == ExprKind.Int ? q.I != 0 ? p : q : new Expr(ExprKind.LogAnd, CType.Bool, pos) { A = p, B = q });
        }
        if (!pair)
        {
            if (IsFirst(c, a[0].Ty.Base!.Unq)) Or(At(0, 0));
        }
        else
        {
            CType d = a[1].Ty.X!.Class!;
            if (Standard(c) && Standard(d) && !c.Struct!.IsUnion && !d.Struct!.IsUnion) Common(Holder(c), Holder(d), 0, Both);
        }
        return first == no ? r : new Expr(ExprKind.Comma, CType.Bool, pos) { A = first, B = r };
    }

    private bool Standard(CType c)
    {
        Complete(c);
        return Info(c).StdLayout;
    }

    private static List<Field> Members(CType c) => c.Struct!.Fields.FindAll(f => f.X is not ({ IsVptr: true } or { IsBase: true }));

    /// <summary>The class of the hierarchy that has the members.</summary>
    private static CType Holder(CType c)
    {
        if (Members(c).Count > 0) return c;
        foreach (BaseInfo b in Info(c).Bases) if (Holder(b.Ty) is var h && Members(h).Count > 0) return h;
        return c;
    }

    /// <summary>Whether a member of type <paramref name="t"/> has the object's own address, as the language sees it.</summary>
    private bool IsFirst(CType c, CType t)
    {
        Complete(c);
        if (!c.Struct!.IsUnion && !Standard(c)) return false;
        foreach (Field f in Members(Holder(c)))
        {
            if (f.BitWidth == 0 && (f.Name == 0 && IsClass(f.Ty) ? IsFirst(f.Ty, t) : SameType(f.Ty.Unq, t))) return true;
            if (!c.Struct.IsUnion) return false;
        }
        return false;
    }

    /// <summary>The members of the common initial sequence of two classes; false: it ends inside of them.</summary>
    private bool Common(CType c, CType d, long offset, Action<long, long> pair)
    {
        List<Field> m = Members(c), n = Members(d);
        for (int k = 0; k < m.Count || k < n.Count; k++)
        {
            if (k >= m.Count || k >= n.Count) return false;
            Field f = m[k], g = n[k];
            bool fa = f.Name == 0 && IsClass(f.Ty), ga = g.Name == 0 && IsClass(g.Ty);
            if (fa != ga || f.X?.Unnamed != g.X?.Unnamed || f.BitWidth != g.BitWidth || f.X?.NoUnique != g.X?.NoUnique || f.Offset != g.Offset || f.BitOffset != g.BitOffset || f.Ty.Align != g.Ty.Align || f.X?.Align != g.X?.Align) return false;
            if (fa && !f.Ty.Struct!.IsUnion && !g.Ty.Struct!.IsUnion) { if (!Common(f.Ty, g.Ty, offset + f.Offset, pair)) return false; continue; }
            if (!Compatible(f.Ty.Unq, g.Ty.Unq)) return false;
            if (f.BitWidth == 0 && !fa) pair(offset + f.Offset, offset + g.Offset);
        }
        return true;
    }

    /// <summary>Layout-compatible; the members of unions in any order.</summary>
    private bool Compatible(CType a, CType b)
    {
        if (!IsClass(a) || !IsClass(b) || !a.Struct!.IsUnion || !b.Struct!.IsUnion) return a.Align == b.Align && LayoutCompatible(a, b);
        List<Field> m = Members(a), n = Members(b);
        if (m.Count != n.Count || a.Align != b.Align) return false;
        foreach (Field f in m)
        {
            int k = n.FindIndex(g => g.BitWidth == f.BitWidth && Compatible(f.Ty.Unq, g.Ty.Unq));
            if (k < 0) return false;
            n.RemoveAt(k);
        }
        return true;
    }
}
