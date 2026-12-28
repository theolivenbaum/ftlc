using Ftlc.Front;

namespace Ftlc.IR;

// Halves, quads, _BitInt, wide bit-fields; vectors, element by element.
public sealed partial class Lower
{
    // ---- halves: a float in the IR, 16 bits in memory ----

    private Inst LoadHalf(Inst addr, CType t, long off)
    {
        if (t.Kind == TypeKind.Float16) return CallRuntime("__ftl_f16_to_f32", Offset(addr, off))!;
        Inst b = Emit(Op.Load, Ty.I32, addr, imm: off).With(Mem.I16);
        b.Volatile = t.Volatile;
        return Emit(Op.BitsF, Ty.F32, Emit(Op.Shl, Ty.I32, b, I32(16)));
    }

    private void StoreHalf(Inst addr, Inst v, CType t, long off)
    {
        if (v.Op == Op.FConst)
        {
            double d = BitConverter.Int32BitsToSingle((int)v.Imm);
            Inst c = Emit(Op.Store, Ty.None, addr, I32(double.IsNaN(d) ? NaNBits((int)v.Imm, t) : FloatFormat.Bits64(d, t)), imm: off).With(Mem.I16);
            c.Volatile = t.Volatile;
            return;
        }
        Copy(Offset(addr, off), CallRuntime(t.Kind == TypeKind.Float16 ? "__ftl_f16_from_f32" : "__ftl_bf16_from_f32", v)!, 2);
    }

    private static long NaNBits(int f, CType t) => t.Kind == TypeKind.BFloat16 ? (uint)f >> 16 : (uint)f >> 31 << 15 | 0x7C00 | (uint)(f & 0x7FFFFF) >> 13;

    private Inst ToHalf(Inst v, CType from, CType to)
    {
        string n = to.Kind == TypeKind.Float16 ? "f16" : "bf16";
        Inst r;
        if (from.Is128) r = CallRuntime("__ftl_u128_to_" + n, v, I32(from.IsUnsigned ? 0 : 1))!;
        else if (from.IsX87) r = CallRuntime("__ftl_f128_to_" + n, CallRuntime("__ftl_f128_from_ld", v)!)!;
        else if (from.Kind == TypeKind.Float128) r = CallRuntime("__ftl_f128_to_" + n, v)!;
        else if (from.IsFloat) r = CallRuntime($"__ftl_{n}_from_{(v.Ty == Ty.F32 ? "f32" : "f64")}", v)!;
        else
        {
            if (v.Ty == Ty.I32) v = Emit(from.IsUnsigned ? Op.ZExt : Op.SExt, Ty.I64, v);
            r = CallRuntime($"__ftl_{n}_from_{(from.IsUnsigned && from.Size == 8 ? "u64" : "i64")}", v)!;
        }
        return LoadHalf(r, to, 0);
    }

    // ---- quads ----

    private Inst QuadNeg(Inst a) => Pair(Lo(a), Emit(Op.Xor, Ty.I64, Hi(a), I64(long.MinValue)));

    private Inst ConvertQuad(Inst v, CType from, CType to)
    {
        if (to.Kind == TypeKind.Float128)
        {
            if (from.IsX87) return CallRuntime("__ftl_f128_from_ld", v)!;
            if (from.Is128) return CallRuntime("__ftl_u128_to_f128", v, I32(from.IsUnsigned ? 0 : 1))!;
            if (from.IsFloat) return CallRuntime("__ftl_f128_from_f64", v.Ty == Ty.F32 ? Emit(Op.FExt, Ty.F64, v) : v)!;
            if (v.Ty == Ty.I32) v = Emit(from.IsUnsigned ? Op.ZExt : Op.SExt, Ty.I64, v);
            return CallRuntime(from.IsUnsigned && from.Size == 8 ? "__ftl_f128_from_u64" : "__ftl_f128_from_i64", v)!;
        }
        if (to.IsX87) return CallRuntime("__ftl_f128_to_ld", v)!;
        if (to.Is128) return CallRuntime("__ftl_f128_to_u128", v)!;
        if (to.IsFloat) return CallRuntime(TyOf(to) == Ty.F32 ? "__ftl_f128_to_f32" : "__ftl_f128_to_f64", v)!;
        if (to.Kind == TypeKind.Bool)
            return Emit(Op.Ne, Ty.I32, Emit(Op.Or, Ty.I64, Lo(v), Emit(Op.Shl, Ty.I64, Hi(v), I32(1))), I64(0));
        if (to.IsUnsigned && to.Size == 8) return CallRuntime("__ftl_f128_to_u64", v)!;
        Inst l = CallRuntime("__ftl_f128_to_i64", v)!;
        return to.Size == 8 ? l : Narrow(Emit(Op.Trunc, Ty.I32, l), to);
    }

    // ---- _BitInt: its container's value, extended from its width ----

    private Inst ToBitInt(Inst v, CType from, CType to, Expr e)
    {
        bool u = to.IsUnsigned;
        bool fits = from.IsInteger && Width(from) is var w && (from.IsUnsigned ? w < to.Bits || (u && w == to.Bits) : !u && w <= to.Bits);
        CType c = to.Is128 ? u ? CType.UInt128 : CType.Int128 : to.Size == 8 ? u ? CType.ULong : CType.Long : u ? CType.UInt : CType.Int;
        if (from.IsFloat && !to.Is128 && c.Size < 8) { v = Convert(v, from, CType.Long, NoExpr); from = CType.Long; }
        v = Convert(v, from, c, NoExpr);
        if (fits) return v;
        if (to.Is128) return Extend128(v, to.Bits, u);
        int k = (v.Ty == Ty.I64 ? 64 : 32) - to.Bits;
        return k == 0 ? v : Emit(u ? Op.Shr : Op.Sar, v.Ty, Emit(Op.Shl, v.Ty, v, I32(k)), I32(k));
    }

    private static int Width(CType t) => t.Bits != 0 ? t.Bits : t.Kind == TypeKind.Bool ? 1 : (int)t.Size * 8;

    /// <summary>The low bits of a 128-bit number, extended.</summary>
    private Inst Extend128(Inst v, int bits, bool unsigned)
    {
        if (bits >= 128) return v;
        Inst lo = Lo(v), hi = Hi(v);
        Op right = unsigned ? Op.Shr : Op.Sar;
        if (bits > 64) return Pair(lo, Emit(right, Ty.I64, Emit(Op.Shl, Ty.I64, hi, I32(128 - bits)), I32(128 - bits)));
        if (bits < 64) lo = Emit(right, Ty.I64, Emit(Op.Shl, Ty.I64, lo, I32(64 - bits)), I32(64 - bits));
        return Pair(lo, unsigned ? I64(0) : Emit(Op.Sar, Ty.I64, lo, I32(63)));
    }

    // ---- bit-fields of 128-bit types ----

    private Inst LoadBits128(Inst s, Field f, CType t)
    {
        int at = f.BitOffset, n = f.UnitSize;
        Inst w0 = LoadUnit(s, f.Offset, Math.Min(n, 8), Ty.I64, t.Volatile);
        Inst w1 = n > 8 ? LoadUnit(s, f.Offset + 8, Math.Min(n - 8, 8), Ty.I64, t.Volatile) : I64(0);
        Inst w2 = n > 16 ? LoadUnit(s, f.Offset + 16, n - 16, Ty.I64, t.Volatile) : I64(0);
        if (at >= 64) { w0 = w1; w1 = w2; w2 = I64(0); at -= 64; }
        if (at > 0)
        {
            w0 = Emit(Op.Or, Ty.I64, Emit(Op.Shr, Ty.I64, w0, I32(at)), Emit(Op.Shl, Ty.I64, w1, I32(64 - at)));
            w1 = Emit(Op.Or, Ty.I64, Emit(Op.Shr, Ty.I64, w1, I32(at)), Emit(Op.Shl, Ty.I64, w2, I32(64 - at)));
        }
        return Extend128(Pair(w0, w1), f.BitWidth, t.IsUnsigned);
    }

    private void StoreBits128(Inst s, long off, Field f, Inst v)
    {
        UInt128 mask = f.BitWidth == 128 ? UInt128.MaxValue : (UInt128.One << f.BitWidth) - 1;
        int at = f.BitOffset;
        Inst lo = Lo(v), hi = Hi(v);
        for (int k = 0; k * 8 < f.UnitSize; k++)
        {
            // Bits k*64 .. k*64+63 of the unit hold bits from k*64 - at on of the value.
            int from = k * 64 - at;
            ulong m = (ulong)(from >= 0 ? from >= 128 ? 0 : mask >> from : mask << -from);
            if (m == 0) continue;
            Inst x = from switch
            {
                < 0 => from > -64 ? Emit(Op.Shl, Ty.I64, lo, I32(-from)) : I64(0),
                0 => lo,
                < 64 => Emit(Op.Or, Ty.I64, Emit(Op.Shr, Ty.I64, lo, I32(from)), Emit(Op.Shl, Ty.I64, hi, I32(64 - from))),
                64 => hi,
                _ => Emit(Op.Shr, Ty.I64, hi, I32(from - 64)),
            };
            int size = Math.Min(f.UnitSize - k * 8, 8);
            ulong all = size == 8 ? ulong.MaxValue : (1UL << size * 8) - 1;
            if ((m & all) != all)
            {
                Inst old = LoadUnit(s, off + k * 8, size, Ty.I64, f.Ty.Volatile);
                x = Emit(Op.Or, Ty.I64, Emit(Op.And, Ty.I64, old, I64((long)~m)), Emit(Op.And, Ty.I64, x, I64((long)m)));
            }
            StoreUnit(s, off + k * 8, size, x, f.Ty.Volatile);
        }
    }

    // ---- vectors ----

    /// <summary>The type to compute an element in.</summary>
    private static CType Wider(CType e) => e.IsInteger && e.Size < 4 ? CType.Int : e.IsHalf ? CType.Float : e;

    private Inst VectorBinary(Expr e, Inst a, Inst b)
    {
        CType x = e.A!.Ty.Unq, el = x.Base!, r = e.Ty.Unq, be = e.B!.Ty.Base!, calc = Wider(el);
        bool cmp = e.Kind is >= ExprKind.Eq and <= ExprKind.Ge, shift = e.Kind is ExprKind.Shl or ExprKind.Shr;
        Inst to = Temp(r);
        if (BinaryInRegisters(e, a, b, to)) return to;
        if (e.Kind is ExprKind.BitAnd or ExprKind.BitOr or ExprKind.BitXor)
        {
            Op op = e.Kind == ExprKind.BitAnd ? Op.And : e.Kind == ExprKind.BitOr ? Op.Or : Op.Xor;
            Pieces(r.Size, (off, m, ty) => Emit(Op.Store, Ty.None, to, Emit(op, ty, Emit(Op.Load, ty, a, imm: off).With(m), Emit(Op.Load, ty, b, imm: off).With(m)), imm: off).With(m));
            return to;
        }
        for (long k = 0; k < x.Count; k++)
        {
            Inst p = ConvertScalar(Load(a, el, k * el.Size), el, calc);
            Inst q = Load(b, be, k * el.Size);
            q = shift ? ConvertScalar(q, be, CType.Int) : ConvertScalar(q, be, calc);
            Inst v = Arith(e.Kind, p, q, calc, e.Pos);
            if (cmp) StoreMask(to, k, r.Base!, v);
            else Store(to, ConvertScalar(v, calc, el), el, k * el.Size);
        }
        return to;
    }

    private void StoreMask(Inst to, long k, CType el, Inst truth)
    {
        Inst v = Emit(Op.Neg, Ty.I32, truth);
        if (el.Is128)
        {
            v = Emit(Op.SExt, Ty.I64, v);
            v = Pair(v, v);
        }
        else if (el.Size == 8) v = Emit(Op.SExt, Ty.I64, v);
        Store(to, v, el, k * el.Size);
    }

    private static void Pieces(long size, Action<long, Mem, Ty> each)
    {
        long off = 0;
        for (; off + 8 <= size; off += 8) each(off, Mem.I64, Ty.I64);
        for (; off + 4 <= size; off += 4) each(off, Mem.I32, Ty.I32);
        for (; off + 2 <= size; off += 2) each(off, Mem.I16, Ty.I32);
        if (off < size) each(off, Mem.I8, Ty.I32);
    }

    private Inst VectorUnary(Expr e)
    {
        CType t = e.Ty.Unq, el = t.Base!, calc = Wider(el);
        Inst a = Value(e.A!), to = Temp(t);
        if (UnaryInRegisters(e.Kind, t, a, to)) return to;
        if (e.Kind == ExprKind.BitNot)
        {
            Pieces(t.Size, (off, m, ty) => Emit(Op.Store, Ty.None, to, Emit(Op.Not, ty, Emit(Op.Load, ty, a, imm: off).With(m)), imm: off).With(m));
            return to;
        }
        for (long k = 0; k < t.Count; k++)
        {
            Inst v = ConvertScalar(Load(a, el, k * el.Size), el, calc);
            v = calc.Is128 ? Arith128(ExprKind.Sub, Pair(I64(0), I64(0)), v, calc, e.Pos) : calc.IsX87 ? LdNeg(v) : calc.Kind == TypeKind.Float128 ? QuadNeg(v)
                : Emit(calc.IsFloat ? Op.FNeg : Op.Neg, v.Ty, v);
            Store(to, ConvertScalar(v, calc, el), el, k * el.Size);
        }
        return to;
    }

    private Inst VectorBuiltin(Expr e)
    {
        CType t = e.Ty.Unq, el = t.Base!;
        Expr[] x = e.Args;
        Inst a = Value(x[0]);
        switch (e.Name)
        {
            case "splat":
            {
                Inst to = Temp(t);
                if (SplatInRegisters(t, a, to)) return to;
                for (long k = 0; k < t.Count; k++) Store(to, a, el, k * el.Size);
                return to;
            }
            case "convertvector":
            {
                Inst to = Temp(t);
                CType from = x[0].Ty.Base!;
                if (ConvertInRegisters(x[0].Ty.Unq, t, a, to)) return to;
                for (long k = 0; k < t.Count; k++) Store(to, ConvertScalar(Load(a, from, k * from.Size), from, el), el, k * el.Size);
                return to;
            }
            case "vselect":
            {
                Inst b = Value(x[1]), c = Value(x[2]);
                CType mask = x[0].Ty.Base!, bits = el.Size switch { 1 => CType.UChar, 2 => CType.UShort, 4 => CType.UInt, _ => CType.ULong };
                Inst to = Temp(t);
                if (SelectInRegisters(e, a, b, c, to)) return to;
                for (long k = 0; k < t.Count; k++)
                {
                    Inst m = Load(a, mask, k * mask.Size);
                    Inst on = mask.Is128 ? Emit(Op.Or, Ty.I64, Lo(m), Hi(m)) : mask.IsFloat ? Convert(m, mask, CType.Bool, NoExpr) : m;
                    on = Emit(Op.Ne, Ty.I32, on, Int(on.Ty, 0));
                    for (long w = 0; w < el.Size; w += bits.Size)
                    {
                        Inst p = Load(b, bits, k * el.Size + w), q = Load(c, bits, k * el.Size + w);
                        Store(to, Emit(Op.Select, p.Ty, on, p, q), bits, k * el.Size + w);
                    }
                }
                return to;
            }
            default:    // shuffle
            {
                bool two = x.Length == 3;
                Inst b = two ? Value(x[1]) : a, m = Value(x[^1]);
                Inst both = Alloca(t.Size * (two ? 2 : 1), t.Align);
                Copy(both, a, t.Size);
                if (two) Copy(Offset(both, t.Size), b, t.Size);
                Inst to = Temp(t);
                CType mask = x[^1].Ty.Base!;
                for (long k = 0; k < t.Count; k++)
                {
                    Inst i = mask.Is128 ? Lo(Load(m, mask, k * mask.Size)) : Load(m, mask, k * mask.Size);
                    if (i.Ty == Ty.I32) i = Emit(Op.ZExt, Ty.I64, i);
                    i = Emit(Op.And, Ty.I64, i, I64(t.Count * (two ? 2 : 1) - 1));
                    Inst from = Emit(Op.Add, Ty.I64, both, Emit(Op.Mul, Ty.I64, i, I64(el.Size)));
                    if (el.IsMemory) Copy(Offset(to, k * el.Size), from, el.Size);
                    else
                    {
                        CType bits = el.Size switch { 1 => CType.UChar, 2 => CType.UShort, 4 => CType.UInt, _ => CType.ULong };
                        Store(to, Load(from, bits), bits, k * el.Size);
                    }
                }
                return to;
            }
        }
    }
}
