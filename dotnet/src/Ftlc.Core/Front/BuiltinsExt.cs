using System.Numerics;
using Ftlc.Support;

namespace Ftlc.Front;

// Builtins on operands of any width, those of <stdbit.h> and <stdckdint.h>, and those that only describe their operands.
public sealed partial class Parser
{
    private Expr? ExtBuiltin(string n, int pos)
    {
        switch (n)
        {
            case "complex":
            {
                List<Expr> a = Args(2, pos);
                CType x = a[0].Ty.Unq;
                if (!x.IsFloat || !CType.Same(x, a[1].Ty.Unq)) throw Err(pos, "the operands of __builtin_complex must have the same floating type");
                return MakeOf(x.Complex, pos, a[0], a[1]);
            }
            case "cproj": return MakeCall(FuncPtr(RuntimeNamed("cproj")!, pos), Args(1, pos), pos);
            case "powil": return Cast(MakeCall(Named("__builtin_powi", pos), Args(2, pos), pos), CType.LDouble);
            case "clzg" or "ctzg" or "popcountg" or "parityg" or "ffsg" or "clrsbg" or "bswapg": return BitsBuiltin(n, pos);
            case "add_overflow_p" or "sub_overflow_p" or "mul_overflow_p":
            {
                Advance();
                Expect(Tok.LParen);
                Expr a = Rvalue(Assignment());
                Expect(Tok.Comma);
                Expr b = Rvalue(Assignment());
                Expect(Tok.Comma);
                _unevaluated++;
                Expr c = Assignment();
                _unevaluated--;
                Expect(Tok.RParen);
                if (!c.Ty.IsInteger || !a.Ty.IsInteger || !b.Ty.IsInteger) throw Err(pos, $"__builtin_{n} needs integers");
                CType t = c is { Kind: ExprKind.Member, Fld.BitWidth: > 0 and int w } && c.Ty.Kind != TypeKind.Bool ? CType.BitInt(w, c.Ty.IsUnsigned) : c.Ty.Unq;
                ExprKind op = n[0] == 'a' ? ExprKind.Add : n[0] == 's' ? ExprKind.Sub : ExprKind.Mul;
                if (IsNumber(a) && IsNumber(b) && Eval(a, out Const x) && Eval(b, out Const y))
                {
                    BigInteger r = op == ExprKind.Add ? Big(x, a.Ty) + Big(y, b.Ty) : op == ExprKind.Sub ? Big(x, a.Ty) - Big(y, b.Ty) : Big(x, a.Ty) * Big(y, b.Ty);
                    int bits = t.Kind == TypeKind.Bool ? 1 : Width(t);
                    bool fits = t.IsUnsigned ? r >= 0 && r < BigInteger.One << bits : r >= -(BigInteger.One << (bits - 1)) && r < BigInteger.One << (bits - 1);
                    return IntLit(fits ? 0 : 1, pos, CType.Bool);
                }
                return Overflow(op, a, b, t, null, pos);
            }
            case "assume":
            {
                _unevaluated++;
                Args(1, pos);
                _unevaluated--;
                return Cast(IntLit(0, pos), CType.Void);
            }
            case "speculation_safe_value" or "launder" or "assoc_barrier": return Args(1, pos, true)[0];
            case "extract_return_addr" or "frob_return_addr": return Cast(Args(1, pos)[0], CType.Void.Ptr, true);
            case "__clear_cache":
            {
                List<Expr> a = Args(2, pos);
                if (Target.Current.Arch == Arch.A64)
                {
                    // No function of the C runtime: machine code of the back end on Linux, the system's on macOS, which takes a size.
                    bool mac = Target.Current.Os == Os.MacOS;
                    string f = mac ? "__darwin_sys_icache_invalidate" : "__ftl_clear_cache";
                    CType last = mac ? CType.ULong : CType.Void.Ptr;
                    if (!_prog.Runtime.ContainsKey(f)) _prog.Funcs.Add(_prog.Runtime[f] = new Func { Name = f, Runtime = true, Ty = CType.Function(CType.Void, [CType.Void.Ptr, last], false, false) });
                    if (!mac) return RuntimeCall(f, pos, Cast(a[0], CType.Void.Ptr, true), Cast(a[1], CType.Void.Ptr, true));
                    var first = new List<Expr>();
                    Expr from = Reusable(Cast(a[0], CType.ULong, true), first);
                    return Sequence(first, RuntimeCall(f, pos, Cast(from, CType.Void.Ptr, true), Binary(ExprKind.Sub, Cast(a[1], CType.ULong, true), from, pos)));
                }
                return Then(Cast(a[0], CType.Void), Cast(a[1], CType.Void));
            }
            case "classify_type":
            {
                CType t;
                Advance();
                Expect(Tok.LParen);
                _unevaluated++;
                t = StartsType(0) ? TypeName(out _) : Rvalue(Assignment()).Ty;
                _unevaluated--;
                Expect(Tok.RParen);
                return IntLit(t.Kind == TypeKind.Void ? 0 : t.IsPtr || t.Kind == TypeKind.Array ? 5 : t.IsInteger ? t.Bits != 0 ? 18 : 1 : t.IsFloat ? 8 : t.IsComplex ? 9
                    : t.IsVector ? 19 : t.Struct!.IsUnion ? 13 : 12, pos);
            }
            case "object_size" or "dynamic_object_size":
            {
                List<Expr> a = Args(2, pos);
                long type = ConstIntOf(a[1]);
                if (type is < 0 or > 3) throw Err(pos, $"the last argument of __builtin_{n} must be from 0 to 3");
                Expr r = ExtentOf(a[0]) is { Offset: >= 0 } x ? IntLit(Math.Max(0, ((type & 1) != 0 ? x.End : x.Whole) - x.Offset), pos, CType.ULong)
                    : IntLit((type & 2) != 0 ? 0 : -1, pos, CType.ULong);
                return r;
            }
            case "alloca_with_align_and_max": n = "alloca_with_align"; goto case "alloca_with_align";
            case "alloca_with_align":
            {
                List<Expr> a = Args(2, pos, true);
                if (_fn == null) throw Err(pos, "alloca outside a function");
                _fn.UsesAlloca = true;
                return new Expr(ExprKind.Builtin, CType.Void.Ptr, pos) { Name = "alloca", I = Math.Max(16, ConstIntOf(a[1]) / 8), Args = [Cast(a[0], CType.ULong)] };
            }
            case "LINE": Args(0, pos); return IntLit(Locate(pos).Line, pos);
            case "COLUMN": Args(0, pos); return IntLit(Locate(pos).Column, pos);
            case "FILE": Args(0, pos); return Text(Locate(pos).File);
            case "FUNCTION": Args(0, pos); return Text(_fn?.Name ?? "");
            case "strlen" when Peek(1) == Tok.LParen && Peek(2) == Tok.Str && Peek(3) == Tok.RParen:
            {
                Expr s = Args(1, pos)[0];
                byte[] d = s.A!.V!.Data!;
                return s.Ty.Base!.Size == 1 ? IntLit(Array.IndexOf(d, (byte)0), pos, CType.ULong) : throw Err(pos, "strlen of a wide string");
            }
            case "apply" or "apply_args" or "return" or "va_arg_pack" or "va_arg_pack_len": throw Unsupported(pos, $"__builtin_{n}");
        }
        return n.StartsWith("stdc_", StringComparison.Ordinal) ? StdBit(n[5..], pos) : null;

        Expr Text(string s) => Rvalue(MakeString([.. System.Text.Encoding.UTF8.GetBytes(s), 0], CType.Char, pos));
    }

    private (int Line, int Column, string File) Locate(int pos)
    {
        SourceFile f = _map.Find(pos)!;
        var (line, column) = f.LineOf(pos);
        return (line, column, f.Path);
    }

    private Expr Named(string runtime, int pos) => FuncPtr(_prog.Runtime[runtime], pos);

    private static BigInteger Big(in Const c, CType t) => !t.Is128 ? t.IsUnsigned ? (ulong)c.I : c.I
        : t.IsUnsigned ? new UInt128((ulong)c.Hi, (ulong)c.I) : (BigInteger)(Int128)new UInt128((ulong)c.Hi, (ulong)c.I);

    /// <summary>Names of headers that are functions to the program; used when it declares nothing of the name itself.</summary>
    private Expr? HeaderCall(string name, int pos)
    {
        if (name == "unreachable" && Peek(1) == Tok.RParen) { Args(0, pos); return Special("unreachable", CType.Void, pos); }
        if (name.StartsWith("stdc_", StringComparison.Ordinal)) return StdBit(name[5..], pos);
        if (name is not ("ckd_add" or "ckd_sub" or "ckd_mul")) return null;
        List<Expr> a = Args(3, pos);
        return Overflow(name[4] == 'a' ? ExprKind.Add : name[4] == 's' ? ExprKind.Sub : ExprKind.Mul, a[1], a[2], a[0], pos);
    }

    // ---- bits ----

    private static readonly string[] StdBitOps =
    [
        "leading_zeros", "leading_ones", "trailing_zeros", "trailing_ones", "first_leading_zero", "first_leading_one", "first_trailing_zero",
        "first_trailing_one", "count_zeros", "count_ones", "has_single_bit", "bit_width", "bit_floor", "bit_ceil",
    ];

    private Expr? StdBit(string n, int pos)
    {
        CType? t = null;
        foreach (var (s, x) in new[] { ("_uc", CType.UChar), ("_us", CType.UShort), ("_ui", CType.UInt), ("_ull", CType.ULLong), ("_ul", CType.ULong) })
            if (n.EndsWith(s, StringComparison.Ordinal)) { n = n[..^s.Length]; t = x; break; }
        int op = Array.IndexOf(StdBitOps, n);
        if (op < 0) return null;
        Expr a = Args(1, pos)[0];
        if (!a.Ty.IsInteger || (t == null && (!a.Ty.IsUnsigned || a.Ty.Kind == TypeKind.Bool || Width(a.Ty) > 64))) throw Err(pos, $"stdc_{n} expects an unsigned integer");
        t ??= a.Ty.Unq;
        Expr r = RuntimeCall("__ftl_stdc", pos, IntLit(op, pos), Cast(Cast(a, t), CType.ULong), IntLit(Width(t), pos));
        return Cast(r, op == 10 ? CType.Bool : op >= 12 ? t : CType.UInt);
    }

    private Expr BitsBuiltin(string n, int pos)
    {
        List<Expr> a = Args(1, pos, true);
        bool signed = n is "clrsbg", either = n is "ffsg" or "bswapg";
        if (a.Count > (n is "clzg" or "ctzg" ? 2 : 1)) throw Err(pos, "wrong number of arguments to a builtin");
        CType t = a[0].Ty.Unq;
        if (!t.IsInteger || t.Kind == TypeKind.Bool || (!either && t.IsUnsigned == signed)) throw Err(pos, $"argument 1 of '__builtin_{n}' must be {(signed ? "a signed" : either ? "an" : "an unsigned")} integer");
        int bits = Width(t);
        CType u = bits > 64 ? CType.UInt128 : CType.ULong, full = CType.BitInt(bits, true);
        var (set, v) = Once(Cast(signed || either ? Cast(a[0], full) : a[0], u));
        Expr X() => VarRef(v, pos);
        Expr Half(bool hi) => bits <= 64 ? X() : Cast(hi ? Binary(ExprKind.Shr, X(), IntLit(64, pos), pos) : X(), CType.ULong);
        Expr Op1(string op, Expr x) => Special(op, CType.Int, pos, x);
        Expr Plus(Expr x, long k) => Binary(ExprKind.Add, x, IntLit(k, pos), pos);
        Expr Clz(Expr zero) => MakeCond(X(), bits <= 64 ? Plus(Op1("clz", X()), bits - 64)
            : Plus(MakeCond(Half(true), Op1("clz", Half(true)), Plus(Op1("clz", Half(false)), 64), pos), bits - 128), zero, pos);
        Expr Ctz(Expr zero, int add = 0) => MakeCond(X(), Plus(bits <= 64 ? Op1("ctz", X())
            : MakeCond(Half(false), Op1("ctz", Half(false)), Plus(Op1("ctz", Half(true)), 64), pos), add), zero, pos);
        Expr Pop() => bits <= 64 ? Op1("popcnt", X()) : Binary(ExprKind.Add, Op1("popcnt", Half(false)), Op1("popcnt", Half(true)), pos);
        switch (n)
        {
            case "popcountg": return Then(set, Pop());
            case "parityg": return Then(set, Binary(ExprKind.BitAnd, Pop(), IntLit(1, pos), pos));
            case "ffsg": return Then(set, Ctz(IntLit(0, pos), 1));
            case "clrsbg":
            {
                CType s = bits > 64 ? CType.Int128 : CType.Long;
                Expr x = Cast(Cast(X(), full), CType.BitInt(bits, false));
                Expr flip = Cast(Cast(Binary(ExprKind.BitXor, Cast(x, s), Binary(ExprKind.Shr, Cast(x, s), IntLit(bits - 1, pos), pos), pos), full), u);
                return Then(set, Then(MakeAssign(VarRef(v, pos), flip, pos), Plus(Clz(IntLit(bits, pos)), -1)));
            }
            case "bswapg":
            {
                if (bits % 8 != 0 || !BitOperations.IsPow2(bits)) throw Err(pos, "__builtin_bswapg on a number of bytes that is no power of two");
                if (bits == 8) return a[0];
                if (bits == 128)
                    return Then(set, Cast(Binary(ExprKind.BitOr, Binary(ExprKind.Shl, Cast(Special("bswap", CType.ULong, pos, Half(false)), CType.UInt128), IntLit(64, pos), pos),
                        Cast(Special("bswap", CType.ULong, pos, Half(true)), CType.UInt128), pos), t));
                return Then(set, Cast(Binary(ExprKind.Shr, Special("bswap", CType.ULong, pos, X()), IntLit(64 - bits, pos), pos), t));
            }
        }
        Expr none = a.Count == 2 ? Cast(a[1], CType.Int) : IntLit(bits, pos);
        Expr? setNone = null;
        if (none.Kind != ExprKind.Int)
        {
            (setNone, Var nv) = Once(none);
            none = VarRef(nv, pos);
        }
        Expr r = Then(set, n == "clzg" ? Clz(none) : Ctz(none));
        return setNone == null ? r : Then(setNone, r);
    }

    /// <summary>Through 128 bits: for operands or results that wide.</summary>
    private Expr WideOverflow(ExprKind op, Expr a, Expr b, CType r, Expr? to, int pos)
    {
        CType w = r.IsUnsigned ? CType.UInt128 : CType.Int128;
        var first = new List<Expr>();
        Expr Operand(Expr e)
        {
            var (s, v) = Once(Cast(e, e.Ty.IsUnsigned ? CType.UInt128 : CType.Int128));
            first.Add(s);
            return Cast(MakeAddr(VarRef(v, pos), pos), CType.Void.Ptr);
        }
        Expr Signed(CType t) => IntLit(t.IsUnsigned ? 0 : 1, pos);
        Expr pa = Operand(a), pb = Operand(b);
        Var? vp = null;
        if (to != null)
        {
            (Expr sp, vp) = Once(to);
            first.Add(sp);
        }
        Var res = NewTemp(w, pos);
        Expr call = RuntimeCall("__ftl_ovf128", pos, IntLit(op == ExprKind.Add ? 0 : op == ExprKind.Sub ? 1 : 2, pos), pa, Signed(a.Ty), pb, Signed(b.Ty),
            Cast(MakeAddr(VarRef(res, pos), pos), CType.Void.Ptr), IntLit(16, pos), Signed(r));
        var (so, ov) = Once(call);
        first.Add(so);
        Expr bad = VarRef(ov, pos);
        if (Width(r) < 128) bad = Binary(ExprKind.BitOr, bad, Binary(ExprKind.Ne, Cast(Cast(VarRef(res, pos), r), w), VarRef(res, pos), pos), pos);
        if (vp != null) first.Add(new Expr(ExprKind.Assign, r, pos) { A = MakeDeref(VarRef(vp, pos), pos), B = Cast(VarRef(res, pos), r) });
        return Sequence(first, Cast(bad, CType.Bool));
    }

    // ---- object sizes ----

    /// <summary>What a pointer is known to point into: the object's size, the offset, and the end of the member.</summary>
    private static (long Whole, long Offset, long End)? ExtentOf(Expr p)
    {
        while (p.Kind == ExprKind.Cast && p.A!.Ty.IsPtr) p = p.A;
        if (p.Kind == ExprKind.Decay) return ExtentOfObject(p.A!);
        if (p.Kind == ExprKind.AddrOf) return ExtentOfObject(p.A!);
        if (p is { Kind: ExprKind.Add, B.Kind: ExprKind.Int } && ExtentOf(p.A!) is { } x) return (x.Whole, x.Offset + p.B.I, x.End);
        return null;
    }

    private static (long, long, long)? ExtentOfObject(Expr e)
    {
        if (e.Kind is ExprKind.Var or ExprKind.Str or ExprKind.CompoundLit)
        {
            CType t = e.Ty;
            // A flexible array member may go on past the size.
            while (t.Kind == TypeKind.Struct && t.Struct is { IsUnion: false, Fields: [.., var last] }) t = last.Ty;
            return !e.Ty.IsComplete || e.Ty.IsVla || (t.Kind == TypeKind.Array && t.Count <= 0) ? null : (e.Ty.Size, 0, e.Ty.Size);
        }
        if (e is { Kind: ExprKind.Member, Fld.BitWidth: <= 0 } && ExtentOfObject(e.A!) is var (whole, off, _))
            return (whole, off + e.Fld!.Offset, off + e.Fld.Offset + e.Ty.Size);
        return e.Kind == ExprKind.Deref ? ExtentOf(e.A!) : null;
    }

    // ---- atomic operations on what is no register: structs, 16 bytes, any size ----

    private Expr VoidPtr(Expr p) => Cast(p, CType.Void.Ptr, true);

    private Expr AddressOf(Var v, int pos) => VoidPtr(MakeAddr(VarRef(v, pos), pos));

    private Expr CopyBytes(Expr to, Expr from, long size, int pos) => RuntimeCall("memcpy", pos, VoidPtr(to), VoidPtr(from), IntLit(size, pos, CType.ULong));

    /// <summary>Copies *p into the temporary.</summary>
    private Expr LoadWide(Expr p, Var into, int pos)
    {
        long size = into.Ty.Size;
        if (size == 16) return RuntimeCall("__ftl_atomic_load16", pos, VoidPtr(p), AddressOf(into, pos));
        var (sp, vp) = Once(VoidPtr(p));
        return Then(sp, Then(RuntimeCall("__ftl_atomic_lock", pos, VarRef(vp, pos)), Then(CopyBytes(AddressOf(into, pos), VarRef(vp, pos), size, pos),
            RuntimeCall("__ftl_atomic_unlock", pos, VarRef(vp, pos)))));
    }

    /// <summary>Stores the temporary into *p, and what was there into <paramref name="old"/>.</summary>
    private Expr ExchangeWide(Expr p, Var from, Var? old, int pos)
    {
        long size = from.Ty.Size;
        if (size == 16) return RuntimeCall("__ftl_atomic_rmw16", pos, VoidPtr(p), AddressOf(from, pos), old == null ? IntLit(0, pos, CType.Void.Ptr) : AddressOf(old, pos), IntLit(6, pos));
        var (sp, vp) = Once(VoidPtr(p));
        Expr body = CopyBytes(VarRef(vp, pos), AddressOf(from, pos), size, pos);
        if (old != null) body = Then(CopyBytes(AddressOf(old, pos), VarRef(vp, pos), size, pos), body);
        return Then(sp, Then(RuntimeCall("__ftl_atomic_lock", pos, VarRef(vp, pos)), Then(body, RuntimeCall("__ftl_atomic_unlock", pos, VarRef(vp, pos)))));
    }

    /// <summary>Compares *p with the bytes at expected; stores the temporary there, or what was there into expected.</summary>
    private Expr CompareExchangeWide(Expr p, Expr expected, Var desired, int pos)
    {
        long size = desired.Ty.Size;
        if (size == 16) return RuntimeCall("__ftl_atomic_cas16", pos, VoidPtr(p), VoidPtr(expected), AddressOf(desired, pos));
        var (sp, vp) = Once(VoidPtr(p));
        var (se, ve) = Once(VoidPtr(expected));
        var (sr, r) = Once(Cast(Binary(ExprKind.Eq, RuntimeCall("memcmp", pos, VarRef(vp, pos), VarRef(ve, pos), IntLit(size, pos, CType.ULong)), IntLit(0, pos), pos), CType.Bool));
        Expr move = MakeCond(VarRef(r, pos), CopyBytes(VarRef(vp, pos), AddressOf(desired, pos), size, pos), CopyBytes(VarRef(ve, pos), VarRef(vp, pos), size, pos), pos);
        return Sequence([sp, se, RuntimeCall("__ftl_atomic_lock", pos, VarRef(vp, pos)), sr, move, RuntimeCall("__ftl_atomic_unlock", pos, VarRef(vp, pos))], VarRef(r, pos));
    }

    private static bool IsWide(CType t) => t.Size is not (1 or 2 or 4 or 8);

    /// <summary>Fetch-and-op on 128 bits.</summary>
    private Expr RmwWide(ExprKind op, bool nand, Expr p, Expr v, CType t, bool newValue, int pos)
    {
        var (sd, d) = Once(Cast(v, t));
        Var old = NewTemp(t, pos);
        int k = nand ? 5 : op switch { ExprKind.Add => 0, ExprKind.Sub => 1, ExprKind.BitAnd => 2, ExprKind.BitOr => 3, _ => 4 };
        Expr r = VarRef(old, pos);
        if (newValue)
        {
            r = Binary(op, r, VarRef(d, pos), pos);
            if (nand) r = new Expr(ExprKind.BitNot, t, pos) { A = r };
        }
        return Then(sd, Then(RuntimeCall("__ftl_atomic_rmw16", pos, VoidPtr(p), AddressOf(d, pos), AddressOf(old, pos), IntLit(k, pos)), Cast(r, t)));
    }
}
