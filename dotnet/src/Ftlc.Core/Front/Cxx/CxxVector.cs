namespace Ftlc.Front;

// Vectors and complex numbers in C++: the operators are C's (SemaExt.cs); here is what C++ adds or names differently.
public sealed partial class Parser
{
    private static bool IsMany(CType t) => t.Kind is TypeKind.Vector or TypeKind.Complex;

    /// <summary>A binary operator with a vector or complex operand; both are values.</summary>
    private Expr ManyBinary(ExprKind op, Expr a, Expr b, int pos)
    {
        if (op is ExprKind.LogAnd or ExprKind.LogOr)
        {
            // Of vectors: each operand as a mask, by elements.
            CType v = a.Ty.IsVector ? a.Ty.Unq : b.Ty.Unq;
            CType mask = MaskOf(v);
            Expr Mask(Expr e)
            {
                if (e.Ty.IsVector) return Binary(ExprKind.Ne, e, Splat(IntLit(0, pos), e.Ty.Unq, pos), pos);
                e = Truthy(e, pos);
                return Splat(new Expr(ExprKind.Neg, CType.Int, pos) { A = XCast(e, CType.Int, pos) }, mask, pos);
            }
            return Binary(op == ExprKind.LogAnd ? ExprKind.BitAnd : ExprKind.BitOr, Mask(a), Mask(b), pos);
        }
        Expr r = Binary(op, a, b, pos);
        return op is >= ExprKind.Eq and <= ExprKind.Ge && !r.Ty.IsVector ? XCast(r, CType.Bool, pos) : r;
    }

    /// <summary>A vector or complex number from a list: what is missing is zero.</summary>
    private Expr ManyInit(CType t, Expr l, int pos)
    {
        t = t.Unq;
        long n = t.IsComplex ? 2 : t.Count;
        if (l.Args is [{ Kind: not (ExprKind.List or ExprKind.Ovl) } one] && IsMany(one.Ty)) return ParamValue(ImplicitTo(one, t, pos), t);
        if (l.X?.Desig != null) throw Unsupported(pos, "designators in a vector yet (C# port)");
        if (l.Args.Length > n) throw Err(pos, $"too many initializers for '{TypeText(t)}'");
        var parts = new Expr[n];
        for (int k = 0; k < n; k++) parts[k] = k < l.Args.Length ? ListInitOne(t.Base!, l.Args[k]) : XCast(IntLit(0, pos), t.Base!, pos);
        return MakeOf(t, pos, parts);
    }

    private Expr ListInitOne(CType t, Expr e) => e.Kind == ExprKind.List ? ListInit(t, e, e.Pos, false) : ParamValue(ImplicitTo(e, t, e.Pos), t);

    /// <summary>What the attributes of a declaration make of its type.</summary>
    private CType Attributed(CType t, ref Attrs a, int pos)
    {
        if (a.VectorOfPattern) { a.VectorOfPattern = false; return new CType(TypeKind.Dep, 1, 1) { X = new CxxType { Key = "vector(" + pos + ")" } }; }
        if (a.Mode == null && a.VectorSize == 0) return t;
        if (t.Kind is TypeKind.TParam or TypeKind.TInst or TypeKind.Dep) { a.Mode = null; a.VectorSize = 0; return new CType(TypeKind.Dep, 1, 1) { X = new CxxType { Key = "vector(" + pos + ")" } }; }
        return TypeAttributes(t, ref a, pos);
    }

    /// <summary>The function an attribute names: 'cleanup'.</summary>
    private Func? FunctionNamed(int name) => _cxx
        ? Find(name) is { Kind: SK.Func, Fns: [{ } f, ..] } ? f : null
        : Lookup(name) is { Kind: SymKind.Func, F: { } g } ? g : null;
}
