using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>The names <c>__has_builtin</c> says yes to.</summary>
public static class Builtins
{
    private static readonly HashSet<string> Known =
    [
        "expect", "unreachable", "trap", "constant_p", "types_compatible_p", "choose_expr", "offsetof", "clz", "clzl", "clzll", "ctz",
        "ctzl", "ctzll", "popcount", "popcountl", "popcountll", "parity", "ffs", "ffsl", "ffsll", "clrsb", "bswap16", "bswap32", "bswap64",
        "add_overflow", "sub_overflow", "mul_overflow", "va_start", "va_end", "va_arg", "va_copy", "inf", "inff", "huge_val", "nan", "nanf",
        "fabs", "fabsf", "sqrt", "sqrtf", "copysign", "isnan", "isinf", "isfinite", "signbit", "alloca", "memcpy", "memmove", "memset", "memcmp",
        "strlen", "strcmp", "assume_aligned", "prefetch", "object_size", "rotateleft32", "rotateright32", "rotateleft64", "rotateright64", "abs",
    ];

    public static bool IsKnown(string name) =>
        name.StartsWith("__atomic_", StringComparison.Ordinal) || name.StartsWith("__sync_", StringComparison.Ordinal)
        || (name.StartsWith("__builtin_", StringComparison.Ordinal) && Known.Contains(name[10..]));
}

public sealed partial class Parser
{
    private List<Expr> Args(int n, int pos, bool atLeast = false)
    {
        Advance();
        Expect(Tok.LParen);
        var a = new List<Expr>();
        if (K != Tok.RParen)
            do a.Add(Rvalue(Assignment())); while (Accept(Tok.Comma));
        Expect(Tok.RParen);
        if (atLeast ? a.Count < n : a.Count != n) throw Err(pos, "wrong number of arguments to a builtin");
        return a;
    }

    private static Expr Special(string name, CType t, int pos, params Expr[] args) => new(ExprKind.Builtin, t, pos) { Name = name, Args = args };

    private Expr Asm(int kind, long size, int pos, Expr? rax = null, Expr? rdi = null, Expr? rsi = null)
    {
        Expr Z(Expr? e) => e == null ? IntLit(0, pos, CType.Long) : e.Ty.IsPtr || e.Ty.IsInteger ? Cast(e, CType.Long) : Cast(Special("bits", e.Ty.Size == 4 ? CType.Int : CType.Long, pos, e), CType.Long);
        return new Expr(ExprKind.Builtin, CType.Long, pos) { Name = "asm_op", I = (uint)kind | size << 8, Args = [Z(rax), Z(rdi), Z(rsi)] };
    }

    /// <summary>A call to something the compiler implements itself; null (and nothing read) when the name is not such.</summary>
    private Expr? TryBuiltin(string name, int pos)
    {
        if (name.StartsWith("__atomic_", StringComparison.Ordinal)) return Atomic(name[9..], pos);
        if (name.StartsWith("__sync_", StringComparison.Ordinal)) return Sync(name[7..], pos);
        if (name == "alloca") name = "__builtin_alloca";
        if (!name.StartsWith("__builtin_", StringComparison.Ordinal)) return null;
        string n = name[10..];
        if (n.StartsWith("ftl_", StringComparison.Ordinal)) return FtlBuiltin(n[4..], pos);
        switch (n)
        {
            case "expect" or "expect_with_probability":
            {
                // The hint is a constant in practice, but an argument like any other.
                List<Expr> a = Args(2, pos, true);
                Expr v = Cast(a[0], CType.Long);
                if (a[1].Kind == ExprKind.Int) return v;
                Expr t = VarRef(NewTemp(CType.Long, pos), pos);
                return Then(MakeAssign(t, v, pos), Then(Cast(a[1], CType.Void), VarRef(t.V!, pos)));
            }
            case "unpredictable" or "assume_aligned": return Args(1, pos, true)[0];
            // Unlike setjmp and longjmp: another buffer, and locals keep their values.
            case "setjmp" or "longjmp": throw Unsupported(pos, "__builtin_setjmp and __builtin_longjmp");
            case "unreachable": Args(0, pos); return Special("unreachable", CType.Void, pos);
            case "trap": Args(0, pos); return Special("trap", CType.Void, pos);
            case "prefetch":
            {
                Expr p = Args(1, pos, true)[0];
                return Cast(p, CType.Void);
            }
            case "is_constant_evaluated": Args(0, pos); return IntLit(0, pos);
            case "constant_p":
            {
                _unevaluated++;
                Expr e = Args(1, pos)[0];
                _unevaluated--;
                return IntLit(e.Kind is ExprKind.Int or ExprKind.Float or ExprKind.LdConst || (e.Kind == ExprKind.Decay && e.A!.Kind == ExprKind.Str) ? 1 : 0, pos);
            }
            case "types_compatible_p":
            {
                Advance();
                Expect(Tok.LParen);
                CType a = TypeName(out _);
                Expect(Tok.Comma);
                CType b = TypeName(out _);
                Expect(Tok.RParen);
                return IntLit(CType.Same(a, b) && (a.Unq.Enum == null || b.Unq.Enum == null || a.Unq.Enum == b.Unq.Enum) ? 1 : 0, pos);
            }
            case "choose_expr":
            {
                Advance();
                Expect(Tok.LParen);
                bool first = ConstInt() != 0;
                Expect(Tok.Comma);
                if (!first) _unevaluated++;
                Expr a = Assignment();
                if (!first) _unevaluated--; else _unevaluated++;
                Expect(Tok.Comma);
                Expr b = Assignment();
                if (first) _unevaluated--;
                Expect(Tok.RParen);
                return first ? a : b;
            }
            case "offsetof":
            {
                Advance();
                Expect(Tok.LParen);
                CType t = TypeName(out _);
                Expect(Tok.Comma);
                Expr e = MakeMember(MakeDeref(IntLit(0, pos, t.Ptr), pos), Ident(), pos);
                while (K is Tok.Dot or Tok.LBracket)
                {
                    if (Accept(Tok.Dot)) { e = MakeMember(e, Ident(), pos); continue; }
                    Advance();
                    Expr i = Expression();
                    Expect(Tok.RBracket);
                    e = MakeDeref(Binary(ExprKind.Add, Rvalue(e), Rvalue(i), pos), pos);
                }
                Expect(Tok.RParen);
                return OffsetOf(e, pos);
            }
            case "clz" or "ctz" or "clzl" or "ctzl" or "clzll" or "ctzll":
            {
                Expr a = Cast(Args(1, pos)[0], n.Length == 3 ? CType.UInt : CType.ULong);
                if (a is { Kind: ExprKind.Int, I: not 0 })
                    return IntLit(n[1] == 'l' ? System.Numerics.BitOperations.LeadingZeroCount((ulong)a.I) - (a.Ty.Size == 4 ? 32 : 0) : System.Numerics.BitOperations.TrailingZeroCount(a.I), pos);
                return Special(n[..3], CType.Int, pos, a);
            }
            case "popcount" or "popcountl" or "popcountll" or "parity" or "parityl" or "parityll":
            {
                bool parity = n[1] == 'a';
                Expr a = Cast(Args(1, pos)[0], n.EndsWith('l') ? CType.ULong : CType.UInt);
                Expr c = a.Kind == ExprKind.Int ? IntLit(System.Numerics.BitOperations.PopCount((ulong)a.I), pos) : Special("popcnt", CType.Int, pos, a);
                return parity ? Binary(ExprKind.BitAnd, c, IntLit(1, pos), pos) : c;
            }
            case "ffs" or "ffsl" or "ffsll":
            {
                var (set, v) = Once(Cast(Args(1, pos)[0], n.EndsWith('l') ? CType.ULong : CType.UInt));
                return Then(set, MakeCond(VarRef(v, pos), Binary(ExprKind.Add, Special("ctz", CType.Int, pos, VarRef(v, pos)), IntLit(1, pos), pos), IntLit(0, pos), pos));
            }
            case "clrsb" or "clrsbl" or "clrsbll":
            {
                CType s = n.EndsWith('l') ? CType.Long : CType.Int, u = s == CType.Long ? CType.ULong : CType.UInt;
                var (set, v) = Once(Cast(Args(1, pos)[0], s));
                Expr x = Binary(ExprKind.BitXor, VarRef(v, pos), Binary(ExprKind.Shr, VarRef(v, pos), IntLit(s.Size * 8 - 1, pos), pos), pos);
                x = Binary(ExprKind.BitOr, Binary(ExprKind.Shl, Cast(x, u), IntLit(1, pos), pos), IntLit(1, pos), pos);
                return Then(set, Special("clz", CType.Int, pos, x));
            }
            case "bswap16" or "bswap32" or "bswap64":
            {
                CType t = n == "bswap16" ? CType.UShort : n == "bswap32" ? CType.UInt : CType.ULong;
                Expr a = Cast(Args(1, pos)[0], t);
                if (a.Kind == ExprKind.Int)
                    return IntLit((long)(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness((ulong)a.I) >> (int)(64 - t.Size * 8)), pos, t);
                if (t == CType.UShort)
                    return Cast(Binary(ExprKind.Shr, Special("bswap", CType.UInt, pos, Cast(a, CType.UInt)), IntLit(16, pos), pos), t);
                return Special("bswap", t, pos, a);
            }
            case "add_overflow" or "sub_overflow" or "mul_overflow":
            {
                List<Expr> a = Args(3, pos);
                return Overflow(n[0] == 'a' ? ExprKind.Add : n[0] == 's' ? ExprKind.Sub : ExprKind.Mul, a[0], a[1], a[2], pos);
            }
            case "sadd_overflow" or "saddl_overflow" or "saddll_overflow" or "ssub_overflow" or "ssubl_overflow" or "ssubll_overflow"
                or "smul_overflow" or "smull_overflow" or "smulll_overflow" or "uadd_overflow" or "uaddl_overflow" or "uaddll_overflow"
                or "usub_overflow" or "usubl_overflow" or "usubll_overflow" or "umul_overflow" or "umull_overflow" or "umulll_overflow":
            {
                List<Expr> a = Args(3, pos);
                int l = n.AsSpan(4, n.IndexOf('_') - 4).Length;
                CType t = n[0] == 's' ? l == 0 ? CType.Int : l == 1 ? CType.Long : CType.LLong : l == 0 ? CType.UInt : l == 1 ? CType.ULong : CType.ULLong;
                return Overflow(n[1] == 'a' ? ExprKind.Add : n[1] == 's' ? ExprKind.Sub : ExprKind.Mul, Cast(a[0], t), Cast(a[1], t), a[2], pos);
            }
            case "va_start" or "c23_va_start":
            {
                Advance();
                Expect(Tok.LParen);
                Expr ap = Assignment();
                while (Accept(Tok.Comma)) if (K != Tok.RParen) { _unevaluated++; Assignment(); _unevaluated--; }
                Expect(Tok.RParen);
                if (_fn?.VaPtr == null) throw Err(pos, "va_start in a function without '...'");
                return Cast(new Expr(ExprKind.Assign, ap.Ty.Unq, pos) { A = ap, B = new Expr(ExprKind.Var, CType.Char.Ptr, pos) { V = _fn.VaPtr } }, CType.Void);
            }
            case "va_end": return Cast(Args(1, pos)[0], CType.Void);
            case "va_copy":
            {
                List<Expr> a = Args(2, pos);
                return Cast(MakeAssign(a[0], a[1], pos), CType.Void);
            }
            case "va_arg":
            {
                Advance();
                Expect(Tok.LParen);
                Expr ap = Assignment();
                Expect(Tok.Comma);
                CType t = TypeName(out var sizes);
                Expect(Tok.RParen);
                if (t.Kind == TypeKind.Array) t = t.Base!.Ptr;
                return After(sizes, new Expr(ExprKind.VaArg, t.Unq, pos) { A = ap });
            }
            case "inf" or "huge_val": Args(0, pos); return FloatLit(double.PositiveInfinity, CType.Double, pos);
            case "inff" or "huge_valf": Args(0, pos); return FloatLit(double.PositiveInfinity, CType.Float, pos);
            case "infl" or "huge_vall": Args(0, pos); return FloatLit(double.PositiveInfinity, CType.LDouble, pos);
            case "nan" or "nanf" or "nanl":
            {
                Args(1, pos);
                double q = BitConverter.Int64BitsToDouble(0x7FF8000000000000);
                return FloatLit(q, n == "nan" ? CType.Double : n == "nanf" ? CType.Float : CType.LDouble, pos);
            }
            case "nans" or "nansf": throw Unsupported(pos, "signaling NaN constants yet (C# port)");
            case "fabs" or "fabsf" or "sqrt" or "sqrtf":
            {
                CType t = n.EndsWith('f') ? CType.Float : CType.Double;
                Expr a = Cast(Args(1, pos)[0], t);
                if (a.Kind == ExprKind.Float && (n[0] == 'f' || a.F >= 0)) return FloatLit(n[0] == 'f' ? Math.Abs(a.F) : t == CType.Float ? MathF.Sqrt((float)a.F) : Math.Sqrt(a.F), t, pos);
                return Special(n[0] == 'f' ? "fabs" : "sqrt", t, pos, a);
            }
            case "fabsl": return Fabs(Cast(Args(1, pos)[0], CType.LDouble), pos);
            case "copysign" or "copysignf":
            {
                List<Expr> a = Args(2, pos);
                CType t = n.EndsWith('f') ? CType.Float : CType.Double;
                return Special("copysign", t, pos, Cast(a[0], t), Cast(a[1], t));
            }
            case "floor" or "ceil" or "trunc" or "rint" or "nearbyint" or "roundeven" or "floorf" or "ceilf" or "truncf" or "rintf" or "nearbyintf" or "roundevenf":
            {
                CType t = n.EndsWith('f') ? CType.Float : CType.Double;
                int mode = n[0] switch { 'f' => 9, 'c' => 10, 't' => 11, 'r' => n[1] == 'i' ? 4 : 8, _ => 12 };
                return new Expr(ExprKind.Builtin, t, pos) { Name = "round", I = mode, Args = [Cast(Args(1, pos)[0], t)] };
            }
            case "fma" or "fmaf":
            {
                List<Expr> a = Args(3, pos);
                CType t = n == "fma" ? CType.Double : CType.Float;
                return Special("fma", t, pos, Cast(a[0], t), Cast(a[1], t), Cast(a[2], t));
            }
            case "isnan" or "isinf" or "isfinite" or "isnormal" or "isinf_sign":
            {
                Expr a = Args(1, pos)[0];
                if (!a.Ty.IsFloat) a = Cast(a, CType.Double);
                var (set, v) = Once(a);
                Expr x = VarRef(v, pos), r;
                CType t = v.Ty;
                if (n == "isnan") r = Binary(ExprKind.Ne, x, x, pos);
                else if (n == "isinf") r = Binary(ExprKind.Eq, Fabs(x, pos), FloatLit(double.PositiveInfinity, t, pos), pos);
                else if (n == "isinf_sign")
                    r = MakeCond(Binary(ExprKind.Eq, x, FloatLit(double.PositiveInfinity, t, pos), pos), IntLit(1, pos),
                        MakeCond(Binary(ExprKind.Eq, x, FloatLit(double.NegativeInfinity, t, pos), pos), IntLit(-1, pos), IntLit(0, pos), pos), pos);
                else
                {
                    r = Binary(ExprKind.Le, Fabs(x, pos), Largest(t, pos), pos);
                    if (n == "isnormal")
                    {
                        // Each use of the absolute value has a temporary of its own.
                        r = Binary(ExprKind.LogAnd, Binary(ExprKind.Ge, Fabs(x, pos), Smallest(t, pos), pos), r, pos);
                    }
                }
                return Then(set, r);
            }
            case "signbit" or "signbitf" or "signbitl":
            {
                Expr a = Args(1, pos)[0];
                if (n == "signbitf") a = Cast(a, CType.Float);
                if (n == "signbitl") a = Cast(a, CType.LDouble);
                if (!a.Ty.IsFloat) a = Cast(a, CType.Double);
                return SignBit(a, pos);
            }
            case "isgreater" or "isgreaterequal" or "isless" or "islessequal" or "islessgreater" or "isunordered":
            {
                List<Expr> a = Args(2, pos);
                CType t = Common(a[0], a[1]);
                if (!t.IsFloat) t = CType.Double;
                var (s0, x) = Once(Cast(a[0], t));
                var (s1, y) = Once(Cast(a[1], t));
                Expr X() => VarRef(x, pos);
                Expr Y() => VarRef(y, pos);
                Expr r = n switch
                {
                    "isgreater" => Binary(ExprKind.Gt, X(), Y(), pos),
                    "isgreaterequal" => Binary(ExprKind.Ge, X(), Y(), pos),
                    "isless" => Binary(ExprKind.Lt, X(), Y(), pos),
                    "islessequal" => Binary(ExprKind.Le, X(), Y(), pos),
                    "islessgreater" => Binary(ExprKind.LogOr, Binary(ExprKind.Lt, X(), Y(), pos), Binary(ExprKind.Gt, X(), Y(), pos), pos),
                    _ => Binary(ExprKind.LogOr, Binary(ExprKind.Ne, X(), X(), pos), Binary(ExprKind.Ne, Y(), Y(), pos), pos),
                };
                return Then(s0, Then(s1, r));
            }
            case "fpclassify":
            {
                List<Expr> a = Args(6, pos);
                Expr v0 = a[5].Ty.IsFloat ? a[5] : Cast(a[5], CType.Double);
                var (set, v) = Once(v0);
                Expr X() => VarRef(v, pos);
                CType t = v.Ty;
                Expr r = MakeCond(Binary(ExprKind.Ne, X(), X(), pos), a[0],
                    MakeCond(Binary(ExprKind.Eq, X(), FloatLit(0, t, pos), pos), a[4],
                        MakeCond(Binary(ExprKind.Gt, Fabs(X(), pos), Largest(t, pos), pos), a[1],
                            MakeCond(Binary(ExprKind.Lt, Fabs(X(), pos), Smallest(t, pos), pos), a[3], a[2], pos), pos), pos), pos);
                return Then(set, r);
            }
            case "object_size" or "dynamic_object_size": return Then(Cast(Args(2, pos)[0], CType.Void), IntLit(-1, pos, CType.ULong));
            case "alloca" or "alloca_with_align":
            {
                List<Expr> a = Args(1, pos, true);
                if (_fn == null) throw Err(pos, "alloca outside a function");
                _fn.UsesAlloca = true;
                return Special("alloca", CType.Void.Ptr, pos, Cast(a[0], CType.ULong));
            }
            case "frame_address" or "return_address":
            {
                Expr a = Args(1, pos)[0];
                if (n == "return_address" || a.Kind != ExprKind.Int) throw Unsupported(pos, $"__builtin_{n} yet (C# port)");
                _fn!.UsesAlloca = true;
                return Special("frame_address", CType.Void.Ptr, pos);
            }
            case "thread_pointer" when !_runtime:
                Args(0, pos);
                return Cast(Asm(AsmKind.ThreadPtr, 0, pos), CType.Void.Ptr);
            case "syscall":
            {
                List<Expr> a = Args(1, pos, true);
                if (a.Count > 7) throw Err(pos, "too many arguments to a system call");
                return Special("syscall", CType.Long, pos, [.. a.Select(x => Cast(x, CType.Long))]);
            }
        }
        return null;
    }

    private Expr OffsetOf(Expr e, int pos)
    {
        switch (e.Kind)
        {
            case ExprKind.Member: return Binary(ExprKind.Add, OffsetOf(e.A!, pos), IntLit(e.Fld!.Offset, pos, CType.ULong), pos);
            case ExprKind.Deref: return OffsetOfPtr(e.A!, pos);
            default: throw Err(pos, "bad offsetof");
        }
    }

    private Expr OffsetOfPtr(Expr p, int pos) => p.Kind switch
    {
        ExprKind.Decay => OffsetOf(p.A!, pos),
        ExprKind.Add => Binary(ExprKind.Add, OffsetOfPtr(p.A!, pos), Cast(p.B!, CType.ULong), pos),
        _ => Cast(p, CType.ULong),
    };

    private Expr Fabs(Expr x, int pos)
    {
        if (!x.Ty.IsX87) return Special("fabs", x.Ty.Unq, pos, x);
        var (set, v) = Once(x);
        return Then(set, MakeCond(SignBitOf(v, pos), new Expr(ExprKind.Neg, CType.LDouble, pos) { A = VarRef(v, pos) }, VarRef(v, pos), pos));
    }

    private Expr SignBit(Expr a, int pos)
    {
        if (a.Ty.IsX87)
        {
            var (set, v) = Once(a);
            return Then(set, SignBitOf(v, pos));
        }
        CType it = a.Ty.Kind == TypeKind.Float ? CType.Int : CType.Long;
        return Binary(ExprKind.Lt, Special("bits", it, pos, a), IntLit(0, pos, it), pos);
    }

    private Expr SignBitOf(Var v, int pos)
    {
        Expr p = Cast(MakeAddr(VarRef(v, pos), pos), CType.Short.Ptr);
        return Binary(ExprKind.Lt, MakeDeref(Binary(ExprKind.Add, p, IntLit(4, pos), pos), pos), IntLit(0, pos), pos);
    }

    private static Expr Largest(CType t, int pos) => t.Kind switch
    {
        TypeKind.Float => FloatLit(float.MaxValue, CType.Float, pos),
        TypeKind.Double or TypeKind.LDouble when !t.IsX87 => FloatLit(double.MaxValue, t, pos),
        _ => new Expr(ExprKind.LdConst, CType.LDouble, pos) { L = new Ld80(ulong.MaxValue, 0x7FFE) },
    };

    private static Expr Smallest(CType t, int pos) => t.Kind switch
    {
        TypeKind.Float => FloatLit(1.17549435082228750797e-38, CType.Float, pos),
        TypeKind.Double or TypeKind.LDouble when !t.IsX87 => FloatLit(2.2250738585072014e-308, t, pos),
        _ => new Expr(ExprKind.LdConst, CType.LDouble, pos) { L = new Ld80(1UL << 63, 1) },
    };

    /// <summary>Stores the wrapped result, and is whether the exact one differs from it.</summary>
    private Expr Overflow(ExprKind op, Expr a, Expr b, Expr p, int pos)
    {
        if (!a.Ty.IsInteger || !b.Ty.IsInteger || !p.Ty.IsPtr || !p.Ty.Base!.IsInteger) throw Err(pos, "an overflow builtin needs integers");
        CType r = p.Ty.Base.Unq, x = a.Ty.Unq, y = b.Ty.Unq;
        if (r.Is128 || x.Is128 || y.Is128) throw Unsupported(pos, "overflow builtins on __int128 yet (C# port)");
        var (sa, va) = Once(a);
        var (sb, vb) = Once(b);
        var (sp, vp) = Once(p);
        Expr A() => VarRef(va, pos);
        Expr B() => VarRef(vb, pos);
        Expr Store(Expr v) => new(ExprKind.Assign, r, pos) { A = MakeDeref(VarRef(vp, pos), pos), B = Cast(v, r) };
        Expr All(params Expr[] e)
        {
            Expr t = e[^1];
            for (int k = e.Length - 2; k >= 0; k--) t = Then(e[k], t);
            return Then(sa, Then(sb, Then(sp, t)));
        }
        if (x.Size == 8 && y.Size == 8 && r.Size == 8 && x.IsUnsigned == y.IsUnsigned && x.IsUnsigned == r.IsUnsigned)
        {
            // One width, one signedness: from the wrapped result itself.
            CType u = CType.ULong, s = CType.Long;
            var (st, t) = Once(Binary(op, Cast(A(), u), Cast(B(), u), pos));
            Expr T() => VarRef(t, pos);
            Expr zero = IntLit(0, pos, s);
            Expr ov;
            if (op == ExprKind.Mul)
                ov = x.IsUnsigned ? Binary(ExprKind.Ne, Special("mulhu", u, pos, Cast(A(), u), Cast(B(), u)), Cast(zero, u), pos)
                    : Binary(ExprKind.Ne, Special("mulhs", s, pos, Cast(A(), s), Cast(B(), s)), Binary(ExprKind.Shr, Cast(T(), s), IntLit(63, pos), pos), pos);
            else if (x.IsUnsigned) ov = op == ExprKind.Add ? Binary(ExprKind.Lt, T(), Cast(A(), u), pos) : Binary(ExprKind.Lt, Cast(A(), u), Cast(B(), u), pos);
            else
            {
                Expr ax = Binary(ExprKind.BitXor, Cast(A(), u), T(), pos);
                Expr bx = Binary(ExprKind.BitXor, Cast(B(), u), op == ExprKind.Add ? T() : Cast(A(), u), pos);
                ov = Binary(ExprKind.Lt, Cast(Binary(ExprKind.BitAnd, ax, bx, pos), s), zero, pos);
            }
            return All(st, Store(T()), Cast(ov, CType.Bool));
        }
        bool big = x.Size == 8 || y.Size == 8 || r.Size == 8;
        bool uns = op == ExprKind.Mul && x.IsUnsigned && y.IsUnsigned;
        CType w = big ? (uns ? CType.UInt128 : CType.Int128) : uns ? CType.ULong : CType.Long;
        var (sw, vw) = Once(Binary(op, Cast(A(), w), Cast(B(), w), pos));
        var (sr, vr) = Once(Cast(VarRef(vw, pos), r));
        // Of an unsigned product, a negative r would convert back to itself: such an r is an overflow too.
        Expr bad = Binary(ExprKind.Ne, Cast(VarRef(vr, pos), w), VarRef(vw, pos), pos);
        if (uns && !r.IsUnsigned) bad = Binary(ExprKind.LogOr, bad, Binary(ExprKind.Lt, VarRef(vr, pos), Cast(IntLit(0, pos), r), pos), pos);
        return All(sw, sr, Store(VarRef(vr, pos)), Cast(bad, CType.Bool));
    }

    // ---- atomics ----

    /// <summary>The value type behind an atomic operation's pointer, and an integer of its size.</summary>
    private (CType T, CType I) AtomicType(Expr p, int pos)
    {
        if (!p.Ty.IsPtr) throw Err(pos, "an atomic operation needs a pointer");
        CType t = p.Ty.Base!.Unq;
        if (t.Size is not (1 or 2 or 4 or 8)) throw Unsupported(pos, $"atomic operations on '{t}' yet (C# port)");
        return (t, t.Size switch { 1 => CType.UChar, 2 => CType.UShort, 4 => CType.UInt, _ => CType.ULong });
    }

    private Expr FromBits(Expr v, CType t, int pos)
    {
        if (t.IsInteger || t.IsPtr) return Cast(v, t);
        if (t.IsFloat) return Special("frombits", t, pos, Cast(v, t.Size == 4 ? CType.Int : CType.Long));
        throw Unsupported(pos, "atomic operations on structs yet (C# port)");
    }

    private Expr ToBits(Expr v, CType t, int pos)
    {
        v = ConvertAssign(v, t, pos);
        if (t.IsInteger || t.IsPtr) return Cast(v, CType.Long);
        if (t.IsFloat) return Cast(Special("bits", t.Size == 4 ? CType.Int : CType.Long, pos, v), CType.Long);
        throw Unsupported(pos, "atomic operations on structs yet (C# port)");
    }

    private Expr AtomicRmw(ExprKind op, bool nand, Expr p, Expr v, bool newValue, int pos)
    {
        var (t, _) = AtomicType(p, pos);
        if (!t.IsInteger && !t.IsPtr) throw Err(pos, "an atomic operation on what is no integer");
        // The builtins count bytes on pointers; _Atomic pointers and atomic_fetch_add count elements.
        Expr d = Cast(v, CType.Long);
        if (t.IsPtr && op is ExprKind.Add or ExprKind.Sub && (p.Ty.Base!.Q & Quals.Atomic) != 0) d = Scaled(v, t.Base!, pos);
        var (sd, vd) = Once(d);
        Expr D() => VarRef(vd, pos);
        int kind = nand ? AsmKind.Nand : op switch { ExprKind.Add or ExprKind.Sub => AsmKind.Xadd, ExprKind.BitAnd => AsmKind.And, ExprKind.BitOr => AsmKind.Or, _ => AsmKind.Xor };
        Expr arg = op == ExprKind.Sub ? Binary(ExprKind.Sub, IntLit(0, pos, CType.ULong), Cast(D(), CType.ULong), pos) : D();
        Expr old = Asm(kind, t.Size, pos, null, p, arg);
        if (newValue)
        {
            // Atomic arithmetic wraps.
            old = Binary(op, Cast(old, CType.ULong), Cast(D(), CType.ULong), pos);
            if (nand) old = new Expr(ExprKind.BitNot, CType.ULong, pos) { A = old };
        }
        return Then(sd, Cast(old, t));
    }

    private Expr CompareExchange(Expr p, Expr expected, Expr desired, int pos)
    {
        // expected is a pointer: it receives the value found when that differs.
        var (t, i) = AtomicType(p, pos);
        var (se, ve) = Once(expected);
        Expr E() => MakeDeref(Cast(VarRef(ve, pos), i.Ptr, true), pos);
        var (sw, want) = Once(E());
        var (so, old) = Once(Cast(Asm(AsmKind.Cas, t.Size, pos, VarRef(want, pos), p, desired), i));
        Expr same = Binary(ExprKind.Eq, VarRef(old, pos), VarRef(want, pos), pos);
        Expr r = MakeCond(same, IntLit(1, pos), Then(new Expr(ExprKind.Assign, i, pos) { A = E(), B = VarRef(old, pos) }, IntLit(0, pos)), pos);
        return Then(se, Then(sw, Then(so, Cast(r, CType.Bool))));
    }

    private static readonly Dictionary<string, ExprKind> RmwOps = new()
    {
        ["add"] = ExprKind.Add, ["sub"] = ExprKind.Sub, ["and"] = ExprKind.BitAnd, ["or"] = ExprKind.BitOr, ["xor"] = ExprKind.BitXor, ["nand"] = ExprKind.BitAnd,
    };

    private Expr Deref(Expr p, int pos) => MakeDeref(p, pos);

    private Expr? Atomic(string n, int pos)
    {
        switch (n)
        {
            case "load_n":
            {
                Expr p = Args(2, pos)[0];
                var (t, _) = AtomicType(p, pos);
                return FromBits(Asm(AsmKind.AtomicLoad, t.Size, pos, null, p), t, pos);
            }
            case "load":
            {
                List<Expr> a = Args(3, pos);
                var (t, _) = AtomicType(a[0], pos);
                return Cast(MakeAssign(Deref(a[1], pos), FromBits(Asm(AsmKind.AtomicLoad, t.Size, pos, null, a[0]), t, pos), pos), CType.Void);
            }
            case "store_n" or "store":
            {
                List<Expr> a = Args(3, pos);
                var (t, _) = AtomicType(a[0], pos);
                return Cast(Asm(AsmKind.Xchg, t.Size, pos, null, a[0], ToBits(n == "store" ? Deref(a[1], pos) : a[1], t, pos)), CType.Void);
            }
            case "exchange_n":
            {
                List<Expr> a = Args(3, pos);
                var (t, _) = AtomicType(a[0], pos);
                return FromBits(Asm(AsmKind.Xchg, t.Size, pos, null, a[0], ToBits(a[1], t, pos)), t, pos);
            }
            case "exchange":
            {
                List<Expr> a = Args(4, pos);
                var (t, _) = AtomicType(a[0], pos);
                return Cast(MakeAssign(Deref(a[2], pos), FromBits(Asm(AsmKind.Xchg, t.Size, pos, null, a[0], ToBits(Deref(a[1], pos), t, pos)), t, pos), pos), CType.Void);
            }
            case "compare_exchange_n" or "compare_exchange":
            {
                List<Expr> a = Args(6, pos);
                var (t, _) = AtomicType(a[0], pos);
                return CompareExchange(a[0], a[1], ToBits(n == "compare_exchange" ? Deref(a[2], pos) : a[2], t, pos), pos);
            }
            case "test_and_set":
                return Cast(Asm(AsmKind.Xchg, 1, pos, null, Args(2, pos)[0], IntLit(1, pos, CType.Long)), CType.Bool);
            case "clear":
                return Cast(Asm(AsmKind.Xchg, 1, pos, null, Args(2, pos)[0], IntLit(0, pos, CType.Long)), CType.Void);
            case "thread_fence": Args(1, pos); return Cast(Asm(AsmKind.Mfence, 0, pos), CType.Void);
            case "signal_fence": Args(1, pos); return Cast(Asm(AsmKind.Barrier, 0, pos), CType.Void);
            case "always_lock_free" or "is_lock_free":
            {
                Expr s = Args(2, pos)[0];
                return IntLit(s is { Kind: ExprKind.Int, I: 1 or 2 or 4 or 8 } ? 1 : 0, pos, CType.Bool);
            }
        }
        bool fetchFirst = n.StartsWith("fetch_", StringComparison.Ordinal);
        string op = fetchFirst ? n[6..] : n.EndsWith("_fetch", StringComparison.Ordinal) ? n[..^6] : "";
        if (!RmwOps.TryGetValue(op, out ExprKind k)) return null;
        List<Expr> r = Args(3, pos);
        return AtomicRmw(k, op == "nand", r[0], r[1], !fetchFirst, pos);
    }

    private Expr? Sync(string n, int pos)
    {
        switch (n)
        {
            case "synchronize": Args(0, pos, true); return Cast(Asm(AsmKind.Mfence, 0, pos), CType.Void);
            case "bool_compare_and_swap" or "val_compare_and_swap":
            {
                List<Expr> a = Args(3, pos, true);
                var (t, i) = AtomicType(a[0], pos);
                var (sp, vp) = Once(a[0]);
                var (sw, want) = Once(Cast(ToBits(a[1], t, pos), i));
                Expr old = Cast(Asm(AsmKind.Cas, t.Size, pos, VarRef(want, pos), VarRef(vp, pos), ToBits(a[2], t, pos)), i);
                return Then(sp, Then(sw, n[0] == 'v' ? FromBits(old, t, pos) : Cast(Binary(ExprKind.Eq, old, VarRef(want, pos), pos), CType.Bool)));
            }
            case "lock_test_and_set":
            {
                List<Expr> a = Args(2, pos, true);
                var (t, _) = AtomicType(a[0], pos);
                return FromBits(Asm(AsmKind.Xchg, t.Size, pos, null, a[0], ToBits(a[1], t, pos)), t, pos);
            }
            case "lock_release":
            {
                Expr p = Args(1, pos, true)[0];
                var (t, _) = AtomicType(p, pos);
                return Cast(Asm(AsmKind.Xchg, t.Size, pos, null, p, IntLit(0, pos, CType.Long)), CType.Void);
            }
        }
        bool first = n.StartsWith("fetch_and_", StringComparison.Ordinal);
        string op = first ? n[10..] : n.EndsWith("_and_fetch", StringComparison.Ordinal) ? n[..^10] : "";
        if (!RmwOps.TryGetValue(op, out ExprKind k)) return null;
        List<Expr> r = Args(2, pos, true);
        return AtomicRmw(k, op == "nand", r[0], r[1], !first, pos);
    }

    // ---- what the runtime uses ----

    private Expr? FtlBuiltin(string n, int pos)
    {
        // A declaration of one of these is an ordinary declaration.
        switch (n)
        {
            case "asm":
            {
                List<Expr> a = Args(1, pos, true);
                long k = ConstIntOf(a[0]);
                if ((k & 255) == AsmKind.X87 || a.Count == 5)
                    return new Expr(ExprKind.Builtin, CType.Long, pos) { Name = "asm_op", I = k, Args = [.. a.Skip(1).Select(x => Cast(x, CType.Long))] };
                return Asm((int)k & 255, k >> 8, pos, a.Count > 1 ? a[1] : null, a.Count > 2 ? a[2] : null, a.Count > 3 ? a[3] : null);
            }
            // The x86 intrinsics (src/rt/prelude/intrinsics.hpp) and the runtime. The first argument is an encoding or a kind.
            case "vop" or "vop3" or "vopk" or "vsplat" or "vsplatf" or "vtof" or "vtoint" or "vgop" or "vmaskload" or "vmaskstore" or "vmload" or "vmstore":
            {
                var (least, ty) = n switch
                {
                    "vop" => (3, CType.Void), "vop3" => (5, CType.Void), "vopk" => (7, CType.ULong), "vsplat" or "vsplatf" => (3, CType.Void), "vtof" => (2, CType.Double),
                    "vtoint" => (2, CType.Long), "vgop" => (3, CType.Long), _ => (4, CType.Void),
                };
                List<Expr> a = Args(least, pos, n == "vop");
                if (n is "vsplat" or "vsplatf") a[2] = Cast(a[2], n == "vsplat" ? CType.Long : CType.Double);
                if (n == "vgop") (a[1], a[2]) = (Cast(a[1], CType.Long), Cast(a[2], CType.Long));
                if (n == "vopk") a[5] = Cast(a[5], CType.ULong);
                // Not a constant: an arm of an if that is never taken, or an error when it is.
                long? k = TryConstInt(a[0], out long enc) ? enc : null;
                return new Expr(ExprKind.Builtin, ty, pos) { Name = k == null ? "vbad" : n, I = k ?? 0, Args = [.. a.Skip(1)] };
            }
            case "vmov" or "ymov" or "zmov": return Special(n, CType.Void, pos, [.. Args(2, pos)]);
            case "mulhi_u64" or "mulhi_s64":
            {
                List<Expr> a = Args(2, pos);
                CType t = n == "mulhi_u64" ? CType.ULong : CType.Long;
                return Special(n == "mulhi_u64" ? "mulhu" : "mulhs", t, pos, Cast(a[0], t), Cast(a[1], t));
            }
            case "fma":
            {
                List<Expr> a = Args(3, pos);
                return Special("fma", CType.Double, pos, Cast(a[0], CType.Double), Cast(a[1], CType.Double), Cast(a[2], CType.Double));
            }
            case "round":
            {
                List<Expr> a = Args(2, pos);
                return new Expr(ExprKind.Builtin, CType.Double, pos) { Name = "round", I = ConstIntOf(a[1]), Args = [Cast(a[0], CType.Double)] };
            }
            case "isa": Args(0, pos, true); return IntLit(Target.Current.Arch switch { Arch.X64 => Isa.Bits, Arch.A64 => 0x200, _ => 0 }, pos, CType.Long);
            case "written" or "threads_used": Args(0, pos, true); return IntLit(1, pos);
            case "x87_ld_used" or "avx2": Args(0, pos, true); return IntLit(Target.Current.X87 ? 1 : 0, pos);
            case "gfni": Args(0, pos, true); return IntLit(Target.Current.Arch == Arch.X64 && Isa.Has(33) ? 1 : 0, pos);
            case "hardened" or "stack_protector": Args(0, pos, true); return IntLit(0, pos);
            case "vprefetch": Args(0, pos, true); return Cast(IntLit(0, pos), CType.Void);
        }
        throw Unsupported(pos, $"__builtin_ftl_{n} (C# port)");
    }
}
