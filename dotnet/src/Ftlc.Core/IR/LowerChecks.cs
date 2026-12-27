using Ftlc.Front;
using Ftlc.Support;

namespace Ftlc.IR;

/// <summary>-fsanitize=undefined: tests before what has no defined meaning, with a call of the runtime's __ftl_ubsan.</summary>
public sealed partial class Lower
{
    public CheckOptions Checks { get; init; }

    /// <summary>-frounding-math</summary>
    public bool Rounding { get; init; }

    /// <summary>In a function of the user's, with checks.</summary>
    private bool _ub;

    private enum Ub
    {
        Add, Sub, Mul, Neg, DivZero, DivOverflow, ShiftExponent, ShlNegative, ShlOverflow, NullLoad, NullStore, NullMember, Index, Vla, Return, Unreachable, Bool,
        Builtin, FloatCast, PtrOverflow, NonnullArg, NonnullReturn, Enum, MisalignedLoad, MisalignedStore, MisalignedMember,
    }

    private const int OtherUnsigned = 0x800;

    private static Checks CheckOf(Ub k) => k switch
    {
        <= Ub.Neg or Ub.DivOverflow => Support.Checks.SignedOverflow, Ub.DivZero => Support.Checks.DivZero, Ub.ShiftExponent => Support.Checks.ShiftExponent,
        Ub.ShlNegative or Ub.ShlOverflow => Support.Checks.ShiftBase, Ub.NullLoad or Ub.NullStore or Ub.NullMember => Support.Checks.Null, Ub.Index => Support.Checks.Bounds,
        Ub.Vla => Support.Checks.VlaBound, Ub.Return => Support.Checks.Return, Ub.Unreachable => Support.Checks.Unreachable, Ub.Bool => Support.Checks.Bool,
        Ub.Builtin => Support.Checks.Builtin, Ub.FloatCast => Support.Checks.FloatCast, Ub.PtrOverflow => Support.Checks.PointerOverflow,
        Ub.NonnullArg => Support.Checks.Nonnull, Ub.NonnullReturn => Support.Checks.ReturnsNonnull, Ub.Enum => Support.Checks.Enum, _ => Support.Checks.Alignment,
    };

    private bool Checked(Checks c) => _ub && (Checks.On & c) != 0;

    private static bool IsPlainSigned(CType t) => t.IsInteger && !t.IsUnsigned && t.Bits == 0 && t.Size is 4 or 8 && t.Kind != TypeKind.Bool;

    // ---- the call ----

    private static string UbName(CType t) => t.Kind switch
    {
        TypeKind.Bool => "_Bool", TypeKind.Char => "char", TypeKind.SChar => "signed char", TypeKind.UChar => "unsigned char", TypeKind.Short => "short int",
        TypeKind.UShort => "short unsigned int", TypeKind.Int => "int", TypeKind.UInt => "unsigned int", TypeKind.Long => "long int", TypeKind.LLong => "long long int",
        TypeKind.ULong => "long unsigned int", TypeKind.ULLong => "long long unsigned int", TypeKind.Float => "float", TypeKind.Double => "double",
        TypeKind.Ptr => UbName(t.Base!) + " *", TypeKind.Array => ArrayName(t), TypeKind.Struct => $"{(t.Struct!.IsUnion ? "union" : "struct")} {t.Struct.Name}",
        TypeKind.Void or TypeKind.Func => "void", _ => t.Unq.ToString(),
    };

    private static string ArrayName(CType t)
    {
        string dims = "";
        for (; t.Kind == TypeKind.Array; t = t.Base!) dims += $"[{t.Count}]";
        return $"{UbName(t)} {dims}";
    }

    private Inst UbWide(Inst? v, bool unsigned) => v == null ? I64(0) : v.Ty == Ty.I32 ? Emit(unsigned ? Op.ZExt : Op.SExt, Ty.I64, v) : v;

    private void UbReport(Ub kind, int pos, CType? t, Inst? a, Inst? b, int flags = 0)
    {
        bool u = t is { IsUnsigned: true };
        long how = (int)kind | flags | (u ? 0x200 : 0);
        if (Ends(kind)) how |= 0x100;
        if (Checks.Trap) how |= 0x400;
        if (t is { IsInteger: true }) how |= t.Size * 8 << 16;
        Place p = _map.At(pos);
        string text = $"{p.File}:{p.Line}:{p.Column}\x1f{(t == null ? "" : UbName(t))}\x1f{(int)kind}\0";
        var site = new Var { Name = ".ub", Ty = CType.ArrayOf(CType.Char, text.Length), Global = true, Static = true, Defined = true, IsString = true, Data = System.Text.Encoding.UTF8.GetBytes(text) };
        site.Ty = CType.ArrayOf(CType.Char, site.Data.Length);
        Inst s = Emit(Op.GlobalAddr, Ty.I64);
        s.Sym = site;
        CallRuntime("__ftl_ubsan", I64(how), s, UbWide(a, u), UbWide(b, u || (flags & OtherUnsigned) != 0));
    }

    private bool Ends(Ub kind) => kind is Ub.Return or Ub.Unreachable || (Checks.Abort & CheckOf(kind)) != 0;

    private void UbCheck(Inst bad, Ub kind, int pos, CType? t, Inst? a, Inst? b, int flags = 0)
    {
        if (bad is { Op: Op.Const, Imm: 0 }) return;
        Block fail = NewBlock(), ok = NewBlock();
        CondGo(bad, fail, ok);
        Start(fail);
        UbReport(kind, pos, t, a, b, flags);
        if (Ends(kind) || Checks.Trap) _b.Add(new Inst(Op.Unreachable, Ty.None)); else Go(ok);
        Start(ok);
    }

    // ---- arithmetic ----

    /// <summary>After an addition, subtraction or multiplication of plain signed integers.</summary>
    private void UbOverflow(ExprKind op, Inst a, Inst b, Inst r, CType t, int pos)
    {
        Inst bad;
        if (r.Ty == Ty.I32)
        {
            Inst wide = Emit(op switch { ExprKind.Add => Op.Add, ExprKind.Sub => Op.Sub, _ => Op.Mul }, Ty.I64, UbWide(a, false), UbWide(b, false));
            bad = Emit(Op.Ne, Ty.I32, wide, UbWide(r, false));
        }
        else if (op == ExprKind.Mul)
            bad = Emit(Op.Ne, Ty.I32, Emit(Op.MulHS, Ty.I64, a, b), Emit(Op.Sar, Ty.I64, r, I32(63)));
        else
        {
            // The result's sign is wrong: another than both operands' (of a - b: than a's, when b's differs).
            Inst x = Emit(Op.Xor, Ty.I64, a, r), y = Emit(Op.Xor, Ty.I64, op == ExprKind.Add ? b : a, op == ExprKind.Add ? r : b);
            bad = Emit(Op.Slt, Ty.I32, Emit(Op.And, Ty.I64, x, y), I64(0));
        }
        UbCheck(bad, op == ExprKind.Add ? Ub.Add : op == ExprKind.Sub ? Ub.Sub : Ub.Mul, pos, t, a, b);
    }

    private void UbDivide(Inst a, Inst b, CType t, int pos)
    {
        if (!t.IsInteger || t.Bits != 0 || t.IsMemory) return;
        if (Checked(Support.Checks.DivZero)) UbCheck(Emit(Op.Eq, Ty.I32, b, Int(b.Ty, 0)), Ub.DivZero, pos, t, a, b);
        if (!IsPlainSigned(t) || !Checked(Support.Checks.SignedOverflow)) return;
        Inst least = Emit(Op.Eq, Ty.I32, a, Int(a.Ty, a.Ty == Ty.I32 ? int.MinValue : long.MinValue));
        UbCheck(Emit(Op.And, Ty.I32, least, Emit(Op.Eq, Ty.I32, b, Int(b.Ty, -1))), Ub.DivOverflow, pos, t, a, b);
    }

    /// <param name="n">The count, of its own type.</param>
    private void UbShift(ExprKind op, Inst a, Inst n, CType t, CType count, int pos)
    {
        if (!t.IsInteger || t.Bits != 0 || t.IsMemory || count.IsMemory) return;
        long bits = t.Size * 8;
        int flags = count.IsUnsigned ? OtherUnsigned : 0;
        Inst valid = Emit(Op.Ult, Ty.I32, n, Int(n.Ty, bits));
        if (Checked(Support.Checks.ShiftExponent)) UbCheck(Emit(Op.Eq, Ty.I32, valid, I32(0)), Ub.ShiftExponent, pos, t, a, n, flags);
        if (op != ExprKind.Shl || t.IsUnsigned || !Checked(Support.Checks.ShiftBase)) return;
        UbCheck(Emit(Op.And, Ty.I32, valid, Emit(Op.Slt, Ty.I32, a, Int(a.Ty, 0))), Ub.ShlNegative, pos, t, a, n);
        // What is left of the sign bit's right neighbour must be nothing.
        Inst k = n.Ty == Ty.I64 ? Emit(Op.Trunc, Ty.I32, n) : n;
        Inst lost = Emit(Op.Shr, a.Ty, a, Emit(Op.Sub, Ty.I32, I32(bits - 1), Emit(Op.And, Ty.I32, k, I32(bits - 1))));
        Inst bad = Emit(Op.And, Ty.I32, valid, Emit(Op.Ne, Ty.I32, lost, Int(a.Ty, 0)));
        UbCheck(Emit(Op.And, Ty.I32, bad, Emit(Op.Sge, Ty.I32, a, Int(a.Ty, 0))), Ub.ShlOverflow, pos, t, a, n, flags);
    }

    /// <summary>The count of a shift before it became an int.</summary>
    private (Inst Count, CType Ty) ShiftCount(Expr e)
    {
        Expr n = e is { Kind: ExprKind.Cast, A: { Ty: { IsInteger: true, IsMemory: false } } a } ? a : e;
        return (Value(n), n.Ty);
    }

    private void UbNegate(Inst a, CType t, int pos)
    {
        if (IsPlainSigned(t) && Checked(Support.Checks.SignedOverflow))
            UbCheck(Emit(Op.Eq, Ty.I32, a, Int(a.Ty, a.Ty == Ty.I32 ? int.MinValue : long.MinValue)), Ub.Neg, pos, t, a, null);
    }

    private void UbFloatCast(Inst v, CType from, CType to, int pos)
    {
        if (!Checked(Support.Checks.FloatCast) || !from.IsFloat || from.IsMemory || from.IsHalf || !to.IsInteger || to.IsMemory || to.Bits != 0 || to.Kind == TypeKind.Bool) return;
        if (v.Ty == Ty.F32) v = Emit(Op.FExt, Ty.F64, v);
        double hi = Math.ScaleB(1, (int)to.Size * 8 - (to.IsUnsigned ? 0 : 1)), lo = to.IsUnsigned ? -1 : to.Size == 8 ? -hi : -hi - 1;
        Inst above = to.Size == 8 && !to.IsUnsigned ? Emit(Op.FLe, Ty.I32, Float(Ty.F64, lo), v) : Emit(Op.FLt, Ty.I32, Float(Ty.F64, lo), v);
        Inst inside = Emit(Op.And, Ty.I32, above, Emit(Op.FLt, Ty.I32, v, Float(Ty.F64, hi)));
        UbCheck(Emit(Op.Eq, Ty.I32, inside, I32(0)), Ub.FloatCast, pos, to, Emit(Op.FBits, Ty.I64, v), null);
    }

    // ---- memory ----

    /// <summary>p + n and p - n, n in bytes; with the test of an array's bounds for a[i].</summary>
    private Inst UbPointerAdd(Expr e)
    {
        Inst p = Value(e.A!), off = e.B!.Kind == ExprKind.Mul ? Emit(Op.Mul, Ty.I64, Value(e.B.A!), Value(e.B.B!)) : Value(e.B);
        bool sub = e.Kind == ExprKind.Sub;
        if (e.Calc is { } array)
        {
            if (Checked(Support.Checks.Bounds) && off.Op != Op.Const && array.Count > 0)
            {
                long size = Math.Max(1, array.Base!.Size);
                Inst bad = Emit(Op.Uge, Ty.I32, off, I64(checked((array.Count + (e.Post ? 1 : 0)) * size)));
                UbCheck(bad, Ub.Index, e.Pos, array, size == 1 ? off : Emit(Op.SDiv, Ty.I64, off, I64(size)), null);
            }
            return Emit(Op.Add, Ty.I64, p, off);
        }
        Inst r = Emit(sub ? Op.Sub : Op.Add, Ty.I64, p, off);
        if (Checked(Support.Checks.PointerOverflow) && off is not { Op: Op.Const, Imm: 0 })
        {
            Inst negative = Emit(sub ? Op.Sgt : Op.Slt, Ty.I32, off, I64(0)), below = Emit(Op.Ult, Ty.I32, r, p);
            UbCheck(Emit(Op.Ne, Ty.I32, negative, below), Ub.PtrOverflow, e.Pos, null, p, r);
        }
        return r;
    }

    /// <summary>Before memory at a dereferenced pointer is used.</summary>
    private void UbAccess(Expr lvalue, Inst p, Ub kind, int pos)
    {
        if (!_ub || lvalue is not { Kind: ExprKind.Deref } || lvalue.A!.Calc != null && lvalue.A.Kind == ExprKind.Add) return;
        CType t = lvalue.Ty;
        if (p.Op == Op.Alloca || t.Kind == TypeKind.Func) return;
        if (Checked(Support.Checks.Null)) UbCheck(Emit(Op.Eq, Ty.I32, p, I64(0)), kind, pos, t, null, null);
        int align = t.Kind == TypeKind.Struct ? t.Align : (int)Math.Min(t.Align, Math.Max(t.Size, 1));
        if (align > 1 && Checked(Support.Checks.Alignment))
            UbCheck(Emit(Op.Ne, Ty.I32, Emit(Op.And, Ty.I64, p, I64(align - 1)), I64(0)), kind - Ub.NullLoad + Ub.MisalignedLoad, pos, t, p, I64(align));
    }

    /// <summary>Where the struct is that a member is of.</summary>
    private Inst BaseOf(Expr member)
    {
        Inst p = Addr(member.A!);
        if (_ub) UbAccess(member.A!, p, Ub.NullMember, member.Pos);
        return p;
    }

    private void UbBool(Expr e, Inst v)
    {
        if (e.Ty.Kind != TypeKind.Bool || !Checked(Support.Checks.Bool)) return;
        for (Expr x = e; x.Kind == ExprKind.Member; x = x.A!) if (x.A!.Ty.Struct is { IsUnion: true }) return;
        UbCheck(Emit(Op.Ugt, Ty.I32, v, I32(1)), Ub.Bool, e.Pos, e.Ty.Unq, v, null);
    }

    // ---- calls ----

    private void UbArguments(Expr e, ReadOnlySpan<Inst> args)
    {
        if (e.A!.Fn is not { Nonnull: not 0 } f || !Checked(Support.Checks.Nonnull)) return;
        for (int k = 0; k < args.Length && k < 63; k++)
            if ((f.Nonnull >> k & 1) != 0 && e.Args[k].Ty.IsPtr) UbCheck(Emit(Op.Eq, Ty.I32, args[k], I64(0)), Ub.NonnullArg, e.A.Pos, null, I64(k + 1), null);
    }

    /// <summary>The length of an array: at least 1; what is less counts as 0.</summary>
    private Inst UbLength(Inst n, Expr from, int pos)
    {
        while (from is { Kind: ExprKind.Cast, A: { Ty.IsInteger: true } a }) from = a;
        bool u = from.Ty.IsUnsigned;
        UbCheck(Emit(u ? Op.Eq : Op.Sle, Ty.I32, n, I64(0)), Ub.Vla, pos, null, n, null, u ? 0x200 : 0);
        return u ? n : Emit(Op.And, Ty.I64, n, Emit(Op.Not, Ty.I64, Emit(Op.Sar, Ty.I64, n, I32(63))));
    }
}
