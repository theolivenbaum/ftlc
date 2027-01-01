using System.Numerics;
using Ftlc.Front;
using Ftlc.IR;
using Ftlc.Support;
using static Ftlc.Backend.A64;

namespace Ftlc.Backend;

public sealed partial class A64Codegen
{
    // ---- control flow ----

    private Block[] _final = [];

    /// <summary>Finds the blocks that do nothing but jump: who jumps to one goes on to where it leads.</summary>
    private void Thread()
    {
        _final = [.. _f.Blocks];
        foreach (Block b in _f.Blocks)
        {
            Block to = b;
            int steps = 0;
            while (steps++ < 16 && Empty(to) is { } n && n != b) to = n;
            // Endless empty loops stay as they are.
            if (steps <= 16 && Empty(to) == null) _final[b.Order] = to;
        }
    }

    private Block? Empty(Block b)
    {
        if (b.Term.Op != Op.Br) return null;
        foreach (Inst i in b.Insts)
            if (!i.IsTerm && (i.Op == Op.Phi || (!_fold.IsFolded(i) && (i.Uses > 0 || i.HasEffect)))) return null;
        Block to = b.Term.Targets![0];
        int at = to.Preds.IndexOf(b);
        foreach (Inst p in to.Insts)
        {
            if (p.Op != Op.Phi) break;
            if (p.Uses > 0 && p.Args![at] != p && (_fold.IsFolded(p.Args[at]) || LocOf(p) != LocOf(p.Args[at]))) return null;
        }
        return to;
    }

    private void Jump(Block to, Block? next)
    {
        if (to == next) return;
        _fixes.Add((_a.Pos, to, FixKind.Jump));
        _a.Put(A64.Jump);
    }

    /// <summary>A conditional jump, whose condition can be turned round.</summary>
    private void JumpOn(uint word, Block to)
    {
        if (_far)
        {
            word ^= (word & 0xFF000000) == 0x54000000 ? 1u : 1u << 24;
            Aim(ref word, 8);
            _a.Put(word);
            word = A64.Jump;
        }
        _fixes.Add((_a.Pos, to, FixKind.Jump));
        _a.Put(word);
    }

    private void Terminator(Block b, Inst i, Block? next)
    {
        switch (i.Op)
        {
            case Op.Br:
            {
                Block to = i.Targets![0];
                if (to.Insts[0].Op == Op.Phi)
                {
                    int at = to.Preds.IndexOf(b);
                    var moves = new List<Move>();
                    foreach (Inst p in to.Insts)
                    {
                        if (p.Op != Op.Phi) break;
                        if (p.Uses > 0 && p.Args![at] != p) moves.Add(Bring(LocOf(p), p.Args[at]));
                    }
                    Parallel(moves);
                }
                if (to.Term.Op == Op.IndirectBr && to.Insts.TrueForAll(x => x.Op == Op.Phi || x.IsTerm)) { _a.Put(JumpR(Use(to.Term.A!, S1))); break; }
                Jump(_final[to.Order], next);
                break;
            }
            case Op.CondBr:
            {
                Block t = _final[i.Targets![0].Order], e = _final[i.Targets[1].Order];
                uint word = Branch(i.A!);
                if (t == next)
                {
                    word ^= (word & 0xFF000000) == 0x54000000 ? 1u : 1u << 24;
                    if (e != next) JumpOn(word, e);
                    break;
                }
                JumpOn(word, t);
                Jump(e, next);
                break;
            }
            case Op.JumpTable:
            {
                int x = Use(i.A!, S0);
                uint table = Adr(S1);
                Aim(ref table, 16);
                _a.Put([table, MemX(2, 2, false, S2, S1, x, Lsl, true), AddR(true, S1, S1, S2), JumpR(S1)]);
                int at = _a.Pos;
                foreach (Block to in i.Targets!) { _fixes.Add((_a.Pos, to, FixKind.Table)); _a.Put((uint)at); }
                break;
            }
            case Op.IndirectBr: _a.Put(JumpR(Use(i.A!, S1))); break;
            case Op.Ret:
                if (i.A != null)
                {
                    if (IsF(i.A)) IntoF(0, i.A); else Into(0, i.A);
                }
                Epilogue();
                break;
            case Op.Unreachable: _a.Put(Udf | 1000 << 5); break;
            default: throw new InvalidOperationException($"{_f.Name}: terminator {i}");
        }
    }

    private static int Cc(Op o) => o switch
    {
        Op.Eq or Op.FEq => Eq, Op.Ne or Op.FNe => Ne, Op.Slt => Lt, Op.Sge => Ge, Op.Sle => Le, Op.Sgt => Gt,
        Op.Ult => Lo, Op.Uge => Hs, Op.Ule => Ls, Op.Ugt => Hi,
        Op.FLt => Mi, Op.FLe => Ls,         // false for a NaN
        _ => throw new InvalidOperationException(o.ToString()),
    };

    /// <summary>The jump that is taken when a condition holds: on a register, on a bit, or on the flags, which it sets.</summary>
    private uint Branch(Inst c)
    {
        if (!_fold.IsFolded(c)) return Cbz(c.Ty == Ty.I64, Use(c, S0), nz: true);
        if (c.IsCmp && c.B is { IsConst: true, Imm: 0 })
        {
            Inst x = c.A!;
            bool w = x.Ty == Ty.I64;
            if (c.Op is Op.Eq or Op.Ne)
            {
                bool nz = c.Op == Op.Ne;
                if (!_fold.IsFolded(x) || x.Op == Op.Trunc) return Cbz(w, Use(x, S0), nz);
                if (x is { Op: Op.And, B.IsConst: true } && Mask(x, out Inst v) is var m && BitOperations.IsPow2(m))
                    return Tbz(Use(v, S0), BitOperations.TrailingZeroCount(m), nz);
            }
            else if (c.Op is Op.Slt or Op.Sge) return Tbz(Use(x, S0), w ? 63 : 31, c.Op == Op.Slt);
        }
        return JumpIf(Compare(c));
    }

    /// <summary>The bits that a folded <c>x &amp; constant</c> tests of <paramref name="v"/>, through a shift folded into it.</summary>
    private ulong Mask(Inst and, out Inst v)
    {
        ulong m = and.Ty == Ty.I64 ? (ulong)and.B!.Imm : (uint)and.B!.Imm;
        v = and.A!;
        if (_fold.IsFolded(v) && v.Op is Op.Shr or Op.Sar)
        {
            m <<= (int)v.B!.Imm & (and.Ty == Ty.I64 ? 63 : 31);
            v = v.A!;
        }
        return m;
    }

    /// <summary>Sets the flags for a condition; returns its code.</summary>
    private int Compare(Inst c)
    {
        if (!_fold.IsFolded(c) || !(c.IsCmp || c.IsFCmp))
        {
            _a.Put(AddI(c.Ty == Ty.I64, Zr, Use(c, S0), 0, sub: true, flags: true));
            return Ne;
        }
        return CompareNow(c);
    }

    private int CompareNow(Inst c)
    {
        Inst x = c.A!, y = c.B!;
        if (c.IsFCmp)
        {
            bool d = x.Ty == Ty.F64;
            if (y is { Op: Op.FConst, Imm: 0 }) _a.Put(FcmpZero(d, UseF(x, F0)));
            else { int r = UseF(x, F0); _a.Put(Fcmp(d, r, UseF(y, F1))); }
            return Cc(c.Op);
        }
        bool w = x.Ty == Ty.I64;
        if (_fold.IsFolded(x) && x.Op == Op.And)
        {
            if (x.B!.IsConst)
            {
                ulong m = Mask(x, out Inst v);
                int r = Use(v, S0);
                if (Bitmask(m, w) is >= 0 and var bits) _a.Put(LogI(Logic.Ands, w, Zr, r, bits));
                else { _a.Mov(w, S1, (long)m); _a.Put(LogR(Logic.Ands, w, Zr, r, S1)); }
            }
            else
            {
                int r = Use(x.A!, S0);
                var (m, shift, by, not) = Operand(x.B, S1);
                _a.Put(LogR(Logic.Ands, w, Zr, r, m, shift, by, not));
            }
            return Cc(c.Op);
        }
        int a = Use(x, S0);
        if (y.IsConst)
        {
            long k = w ? y.Imm : (int)y.Imm;
            if (FitsAdd(k)) { _a.Put(AddI(w, Zr, a, k, sub: true, flags: true)); return Cc(c.Op); }
            if (k != long.MinValue && FitsAdd(-k)) { _a.Put(AddI(w, Zr, a, -k, flags: true)); return Cc(c.Op); }
        }
        var (b, sh, n, _) = Operand(y, S1);
        _a.Put(AddR(w, Zr, a, b, sub: true, flags: true, shift: sh, by: n));
        return Cc(c.Op);
    }

    /// <summary>A second operand with the shift or inversion that is folded into it.</summary>
    private (int Reg, int Shift, int By, bool Not) Operand(Inst v, int scratch)
    {
        if (_fold.IsFolded(v))
            switch (v.Op)
            {
                case Op.Shl or Op.Shr or Op.Sar:
                    return (Use(v.A!, scratch), v.Op == Op.Shl ? 0 : v.Op == Op.Shr ? 1 : 2, (int)v.B!.Imm & (v.Ty == Ty.I64 ? 63 : 31), false);
                case Op.Not: return (Use(v.A!, scratch), 0, 0, true);
            }
        return (UseZ(v, scratch), 0, 0, false);
    }

    // ---- instructions ----

    private void Emit(Inst i)
    {
        bool w = i.Ty == Ty.I64, dbl = i.Ty == Ty.F64;
        switch (i.Op)
        {
            case Op.Const or Op.GlobalAddr or Op.FuncAddr or Op.LabelAddr or Op.TlsAddr or Op.Alloca: { int d = Dst(i); Make(d, i); Done(i, d); break; }
            case Op.FConst: { int d = DstF(i); MakeF(d, i); DoneF(i, d); break; }
            case Op.Load: Load(i); break;
            case Op.Store: Store(i); break;
            case Op.Add: AddSub(i, false); break;
            case Op.Sub: AddSub(i, true); break;
            case Op.And or Op.Or or Op.Xor: Bitwise(i); break;
            case Op.Mul:
            {
                int d = Dst(i), a = Use(i.A!, S0);
                // One more or less than a power of two: a shifted sum.
                if (i.B!.IsConst && i.B.Imm > 2 && BitOperations.IsPow2(i.B.Imm - 1)) _a.Put(AddR(w, d, a, a, shift: 0, by: BitOperations.Log2((ulong)i.B.Imm - 1)));
                else _a.Put(Madd(w, d, a, Use(i.B, S1), Zr));
                Done(i, d);
                break;
            }
            case Op.MulHS or Op.MulHU:
            {
                int d = Dst(i), a = Use(i.A!, S0), b = Use(i.B!, S1);
                bool signed = i.Op == Op.MulHS;
                if (w) _a.Put(MulHigh(d, a, b, signed));
                else { _a.Put(MulWide(d, a, b, signed)); _a.Put(ShiftI(1, true, d, d, 32)); }
                Done(i, d);
                break;
            }
            case Op.SDiv or Op.UDiv: { int d = Dst(i), a = Use(i.A!, S0); _a.Put(Div(w, d, a, Use(i.B!, S1), i.Op == Op.SDiv)); Done(i, d); break; }
            case Op.SRem or Op.URem:
            {
                int d = Dst(i), a = Use(i.A!, S0), b = Use(i.B!, S1);
                _a.Put(Div(w, S2, a, b, i.Op == Op.SRem));
                _a.Put(Madd(w, d, S2, b, a, sub: true));
                Done(i, d);
                break;
            }
            case Op.Shl or Op.Shr or Op.Sar or Op.Rotl: Shift(i); break;
            case Op.Neg: { int d = Dst(i); _a.Put(AddR(w, d, Zr, Use(i.A!, S0), sub: true)); Done(i, d); break; }
            case Op.Not: { int d = Dst(i); _a.Put(LogR(Logic.Orr, w, d, Zr, Use(i.A!, S0), invert: true)); Done(i, d); break; }
            case Op.Bswap: { int d = Dst(i); _a.Put(Bits(w ? 3 : 2, w, d, Use(i.A!, S0))); Done(i, d); break; }
            case Op.Clz: { int d = Dst(i); _a.Put(Bits(4, w, d, Use(i.A!, S0))); Done(i, d); break; }
            case Op.Ctz: { int d = Dst(i); _a.Put(Bits(0, w, d, Use(i.A!, S0))); _a.Put(Bits(4, w, d, d)); Done(i, d); break; }
            case Op.Popcnt:
            {
                // An I32 has zeros above it.
                int d = Dst(i);
                _a.Put(FromBits(true, F0, Use(i.A!, S0)));
                _a.Put([VCnt(F0, F0), VAddv(F0, F0), ToBits(false, d, F0)]);
                Done(i, d);
                break;
            }
            case Op.SExt: { int d = Dst(i); _a.Put(Sbfm(true, d, Use(i.A!, S0), 0, 31)); Done(i, d); break; }
            case Op.ZExt: { int d = Dst(i), s = Use(i.A!, S0); if (d != s) _a.Put(MovR(true, d, s)); Done(i, d); break; }
            case Op.Trunc: { int d = Dst(i); _a.Put(MovR(false, d, Use(i.A!, S0))); Done(i, d); break; }
            case Op.SExt8 or Op.ZExt8 or Op.SExt16 or Op.ZExt16:
            {
                int d = Dst(i), first = 0, bits = i.Op is Op.SExt8 or Op.ZExt8 ? 8 : 16;
                Inst x = i.A!;
                if (_fold.IsFolded(x) && x.Op is Op.Shr or Op.Sar) { first = (int)x.B!.Imm & 31; x = x.A!; }
                int s = Use(x, S0);
                bool signed = i.Op is Op.SExt8 or Op.SExt16;
                _a.Put(signed ? Sbfm(w, d, s, first, first + bits - 1) : Ubfm(w, d, s, first, first + bits - 1));
                Done(i, d);
                break;
            }
            case >= Op.Eq and <= Op.Uge or Op.FLt or Op.FLe or Op.FEq or Op.FNe: { int cc = CompareNow(i), d = Dst(i); _a.Put(Cset(d, cc)); Done(i, d); break; }
            case Op.FAdd or Op.FSub or Op.FMul or Op.FDiv:
            {
                int d = DstF(i), a = UseF(i.A!, F0);
                _a.Put(FOp(i.Op switch { Op.FMul => 0, Op.FDiv => 1, Op.FAdd => 2, _ => 3 }, dbl, d, a, UseF(i.B!, F1)));
                DoneF(i, d);
                break;
            }
            case Op.FMin or Op.FMax:
            {
                // As x86 has it: the second one unless the first is less (greater).
                int d = DstF(i), a = UseF(i.A!, F0), b = UseF(i.B!, F1);
                _a.Put(Fcmp(dbl, a, b));
                _a.Put(Fcsel(dbl, d, a, b, i.Op == Op.FMin ? Mi : Gt));
                DoneF(i, d);
                break;
            }
            case Op.FSqrt: FUnary(i, 3); break;
            case Op.FNeg: FUnary(i, 2); break;
            case Op.FAbs: FUnary(i, 1); break;
            case Op.FRound: FUnary(i, (i.Imm & 4) != 0 ? (i.Imm & 8) != 0 ? 15 : 14 : (i.Imm & 3) switch { 0 => 8, 1 => 10, 2 => 9, _ => 11 }); break;
            case Op.FCopysign:
            {
                // F2: the sign bit alone.
                int a = UseF(i.A!, F0), b = UseF(i.B!, F1), d = DstF(i);
                _a.Put([VZero(F2), F1Op(2, dbl, F2, F2), VBsl(F2, b, a), F1Op(0, dbl, d, F2)]);
                DoneF(i, d);
                break;
            }
            case Op.Fma: { int d = DstF(i), a = UseF(i.A!, F0), b = UseF(i.B!, F1); _a.Put(Fmadd(dbl, d, a, b, UseF(i.C!, F2))); DoneF(i, d); break; }
            case Op.SIToF or Op.UIToF: { int d = DstF(i); _a.Put(ToFloat(i.A!.Ty == Ty.I64, dbl, d, Use(i.A, S0), i.Op == Op.SIToF)); DoneF(i, d); break; }
            case Op.FToSI: ToSigned(i); break;
            case Op.FToUI: { int d = Dst(i); _a.Put(ToInt(w, i.A!.Ty == Ty.F64, d, UseF(i.A, F0), false)); Done(i, d); break; }
            case Op.FExt: { int d = DstF(i); _a.Put(FcvtDS(d, UseF(i.A!, F0))); DoneF(i, d); break; }
            case Op.FTrunc: { int d = DstF(i); _a.Put(FcvtSD(d, UseF(i.A!, F0))); DoneF(i, d); break; }
            case Op.FBits: { int d = Dst(i); _a.Put(ToBits(w, d, UseF(i.A!, F0))); Done(i, d); break; }
            case Op.BitsF: { int d = DstF(i); _a.Put(FromBits(dbl, d, UseZ(i.A!, S0))); DoneF(i, d); break; }
            case Op.Select: Select(i); break;
            case Op.Call: Call(i); break;
            case Op.Syscall: SystemCall(i, i.Args!); break;
            case Op.AsmOp: Asm(i); break;
            case Op.MemCopy: Copy(i.A!, i.B!, i.Imm); break;
            case Op.MemZero: Copy(i.A!, null, i.Imm); break;
            case Op.Trap: _a.Put(Udf | 1000 << 5); break;
            case var _ when i.IsVecOp: Vector(i); break;
            default: throw new CompileError($"error: FTLC does not support {i.Op} on ARM64 yet (C# port; in '{_f.Name}')");
        }
    }

    private void FUnary(Inst i, int op)
    {
        int d = DstF(i);
        _a.Put(F1Op(op, i.Ty == Ty.F64, d, UseF(i.A!, F0)));
        DoneF(i, d);
    }

    private void AddSub(Inst i, bool sub)
    {
        bool w = i.Ty == Ty.I64;
        Inst x = i.A!, y = i.B!;
        int d = Dst(i);
        if (y.IsConst)
        {
            long k = w ? y.Imm : (int)y.Imm;
            if (sub) k = w ? unchecked(-k) : (int)-k;
            if (w && _fold.IsFolded(x) && x.Op == Op.Alloca && Math.Abs(k) < 1 << 24) { SumTo(d, Sp, _allocaAt[x] + k); Done(i, d); return; }
            int a = Use(x, S0);
            bool neg = k < 0;
            long m = neg ? unchecked(-k) : k;
            if (m >= 0 && FitsAdd(m)) _a.Put(AddI(w, d, a, m, neg));
            else if (m is >= 0 and < 1 << 24) { _a.Put(AddI(w, d, a, m & 0xFFF000, neg)); _a.Put(AddI(w, d, d, m & 0xFFF, neg)); }
            else if (_fold.IsFolded(y)) { _a.Mov(w, S1, k); _a.Put(AddR(w, d, a, S1)); }
            else _a.Put(AddR(w, d, a, Use(y, S1), sub));
            Done(i, d);
            return;
        }
        if (_fold.IsFolded(y))
            switch (y.Op)
            {
                case Op.Mul:
                {
                    int a = Use(y.A!, S0), b = Use(y.B!, S1);
                    _a.Put(Madd(w, d, a, b, UseZ(x, S2), sub));
                    Done(i, d);
                    return;
                }
                case Op.SExt or Op.ZExt:
                {
                    int a = Use(x, S0);
                    _a.Put(AddX(w, d, a, Use(y.A!, S1), y.Op == Op.SExt ? Sxtw : Uxtw, sub: sub));
                    Done(i, d);
                    return;
                }
            }
        int n = UseZ(x, S0);
        var (r, shift, by, _) = Operand(y, S1);
        _a.Put(AddR(w, d, n, r, sub, shift: shift, by: by));
        Done(i, d);
    }

    private void Bitwise(Inst i)
    {
        bool w = i.Ty == Ty.I64;
        Logic op = i.Op switch { Op.And => Logic.And, Op.Or => Logic.Orr, _ => Logic.Eor };
        int d = Dst(i);
        if (i.B!.IsConst)
        {
            if (i.Op == Op.And && _fold.IsFolded(i.A!) && i.A!.Op is Op.Shr or Op.Sar && A64Folding.Field(i, out int first, out int count))
            {
                _a.Put(Ubfm(w, d, Use(i.A.A!, S0), first, first + count - 1));
                Done(i, d);
                return;
            }
            int a = UseZ(i.A!, S0);
            if (Bitmask(w ? (ulong)i.B.Imm : (uint)i.B.Imm, w) is >= 0 and var bits) _a.Put(LogI(op, w, d, a, bits));
            else _a.Put(LogR(op, w, d, a, UseZ(i.B, S1)));
            Done(i, d);
            return;
        }
        int n = UseZ(i.A!, S0);
        var (m, shift, by, not) = Operand(i.B, S1);
        _a.Put(LogR(op, w, d, n, m, shift, by, not));
        Done(i, d);
    }

    private void Shift(Inst i)
    {
        bool w = i.Ty == Ty.I64;
        int d = Dst(i), a = Use(i.A!, S0), top = w ? 63 : 31;
        if (i.B!.IsConst)
        {
            int n = (int)i.B.Imm & top;
            if (n == 0) _a.Put(MovR(w, d, a));
            else _a.Put(i.Op switch { Op.Shl => ShiftI(0, w, d, a, n), Op.Shr => ShiftI(1, w, d, a, n), Op.Sar => ShiftI(2, w, d, a, n), _ => ShiftI(3, w, d, a, (top + 1 - n) & top) });
        }
        else
        {
            int b = Use(i.B, S1);
            if (i.Op == Op.Rotl) { _a.Put(AddR(false, S1, Zr, b, sub: true)); b = S1; }
            _a.Put(ShiftR(i.Op switch { Op.Shl => 0, Op.Shr => 1, Op.Sar => 2, _ => 3 }, w, d, a, b));
        }
        Done(i, d);
    }

    /// <summary>Out of range, and for a NaN, the least integer, as x86 has it.</summary>
    private void ToSigned(Inst i)
    {
        bool w = i.Ty == Ty.I64, dbl = i.A!.Ty == Ty.F64;
        int r = UseF(i.A, F0), d = Dst(i);
        _a.Put(ToInt(w, dbl, d, r, true));
        double limit = w ? 9223372036854775808.0 : 2147483648.0;
        _a.Mov(true, S1, dbl ? BitConverter.DoubleToInt64Bits(limit) : BitConverter.SingleToInt32Bits((float)limit));
        _a.Put(FromBits(dbl, F1, S1));
        _a.Put(Fcmp(dbl, r, F1));
        _a.Mov(w, S1, w ? long.MinValue : int.MinValue);
        _a.Put(Csel(w, d, d, S1, Mi));
        Done(i, d);
    }

    private void Select(Inst i)
    {
        Inst yes = i.B!, no = i.C!;
        if (IsF(i))
        {
            int fc = Compare(i.A!), f = DstF(i), a = UseF(yes, F0);
            _a.Put(Fcsel(i.Ty == Ty.F64, f, a, UseF(no, F1), fc));
            DoneF(i, f);
            return;
        }
        bool w = i.Ty == Ty.I64;
        int cc = Compare(i.A!), d = Dst(i);
        if (yes.IsConst && no.IsConst && Next(yes, no) is var step && step != 0)
        {
            // One is the other plus one, or minus one: csinc.
            int r = step > 0 ? UseZ(no, S0) : UseZ(yes, S0);
            _a.Put(Csel(w, d, r, r, step > 0 ? cc ^ 1 : cc, inc: true));
        }
        else
        {
            int y = UseZ(yes, S0);
            _a.Put(Csel(w, d, y, UseZ(no, S1), cc));
        }
        Done(i, d);

        int Next(Inst a, Inst b)
        {
            long x = w ? a.Imm : (int)a.Imm, y = w ? b.Imm : (int)b.Imm;
            return x != long.MinValue && x - 1 == y ? 1 : y != long.MinValue && y - 1 == x ? -1 : 0;
        }
    }

    // ---- calls ----

    private void Call(Inst i, bool tail = false)
    {
        Inst[] args = i.Args!;
        Span<Ty> tys = args.Length <= 64 ? stackalloc Ty[args.Length] : new Ty[args.Length];
        for (int k = 0; k < tys.Length; k++) tys[k] = args[k].Ty;
        var moves = new List<Move>();
        int ints = 0, floats = 0, stack = 0;
        foreach (Inst a in args)
        {
            bool fl = IsF(a);
            int r = fl ? floats++ : ints++;
            if (r < 8) { moves.Add(Bring(fl ? V + r : r, a)); continue; }
            int s = fl ? UseF(a, F0) : UseZ(a, S2);
            Access(3, 0, fl, s, Encode(Sp, stack, 3, S0));
            stack += 8;
        }
        if (i.Fn == null) moves.Add(Bring(S2, i.A!));
        Parallel(moves);
        if (tail)
        {
            Epilogue(true);
            if (i.Fn == null) _a.Put(JumpR(S2)); else _a.Reloc(A64.Jump, RelocKind.Branch26, i.Fn, null);
            return;
        }
        if (i.Fn == null) _a.Put(JumpR(S2, call: true));
        else
        {
            _a.Call(i.Fn);
            // The system's functions leave the upper half of an int as it was.
            if (i.Ty == Ty.I32 && A64MachineCode.Import(i.Fn) != null) _a.Put(MovR(false, 0, 0));
        }
        if (i.Uses == 0) return;
        if (IsF(i)) DoneF(i, 0); else Done(i, 0);
    }

    private void SystemCall(Inst i, Inst[] args)
    {
        if (Target.Current.Os != Os.Linux) throw new CompileError($"error: FTLC does not support system calls by number on {Target.Current.Name} (in '{_f.Name}')");
        var moves = new List<Move>();
        for (int k = 0; k < args.Length; k++) moves.Add(Bring(k == 0 ? 8 : k - 1, args[k]));
        Parallel(moves);
        _a.Put(Svc);
        if (i.Uses == 0) return;
        if (i.Ty == Ty.I32) _a.Put(MovR(false, 0, 0));
        Done(i, 0);
    }

    /// <summary>What the runtime asks for by number, with its operands in x0, x1, x2 and x3, and the result in x0.</summary>
    private void Asm(Inst i)
    {
        int kind = (int)(i.Imm & 255), arg = (int)(i.Imm >> 8);
        Inst[] args = i.Args ?? [i.A!, i.B!, i.C!];
        if (kind == AsmKind.Barrier)
        {
            if (i.Uses > 0) { int d = Dst(i); _a.Mov(true, d, 0); Done(i, d); }
            return;
        }
        if (kind == AsmKind.Syscall) { SystemCall(i, args); return; }
        var moves = new List<Move>();
        for (int k = 0; k < args.Length; k++) moves.Add(Bring(k, args[k]));
        Parallel(moves);
        int size = arg switch { 1 => 0, 2 => 1, 4 => 2, _ => 3 };
        switch (kind)
        {
            case AsmKind.Pause: _a.Put(Yield); break;
            case AsmKind.Trap: _a.Put(Udf | 1000 << 5); break;
            case AsmKind.Mfence or AsmKind.Lfence or AsmKind.Sfence: _a.Put(DmbIsh); break;
            case AsmKind.FrameAddr: _a.Put(MovSp(0, i.Imm >> 8 != 0 ? 31 : Fp)); break;     // of the stack pointer itself, or the frame
            case AsmKind.ReturnAddr: _a.Put(Mem(3, 1, false, 0, Fp, 8)); break;
            case AsmKind.ThreadPtr: ThreadPointer(0); break;
            case AsmKind.AtomicLoad: _a.Put(Ldar(size, 0, 1)); break;
            case AsmKind.AtomicStore: _a.Put(Stlr(size, 2, 1)); break;
            case AsmKind.Xchg: _a.Put(LdOp(8, size, 2, 0, 1)); break;
            case AsmKind.Xadd: _a.Put(LdOp(0, size, 2, 0, 1)); break;
            case AsmKind.Cas: _a.Put(Casal(size, 0, 2, 1)); break;
            case AsmKind.And: _a.Put(LogR(Logic.Orr, true, S0, Zr, 2, invert: true)); _a.Put(LdOp(1, size, S0, 0, 1)); break;
            case AsmKind.Or: _a.Put(LdOp(3, size, 2, 0, 1)); break;
            case AsmKind.Xor: _a.Put(LdOp(2, size, 2, 0, 1)); break;
            case AsmKind.Nand:
            {
                uint back = Cbz(false, S1, nz: true);
                Aim(ref back, -16);
                _a.Put([Ldaxr(size, 0, 1), LogR(Logic.And, true, S0, 0, 2), LogR(Logic.Orr, true, S0, Zr, S0, invert: true), Stlxr(size, S1, S0, 1), back, DmbIsh]);
                break;
            }
            case AsmKind.Cas16:
                _a.Put([Pair(true, false, 3, 4, 5, 2, 0), Pair(true, false, 3, 6, 7, 3, 0), MovR(true, S0, 4), MovR(true, S1, 5), Caspal(4, 6, 1),
                    LogR(Logic.Eor, true, S0, S0, 4), LogR(Logic.Eor, true, S1, S1, 5), LogR(Logic.Orr, true, S0, S0, S1),
                    Pair(false, false, 3, 4, 5, 2, 0), AddI(true, Zr, S0, 0, sub: true, flags: true), Cset(0, Eq)]);
                break;
            case AsmKind.Fenv when arg is >= 0 and <= 3:
            {
                // 1: write; 2: the control register, else the status register.
                bool control = (arg & 2) != 0;
                if ((arg & 1) != 0) _a.Put([Mem(2, 1, false, S0, 1, 0), (control ? SetFpcr : SetFpsr) | S0]);
                else _a.Put([(control ? Fpcr : Fpsr) | S0, Mem(2, 0, false, S0, 1, 0)]);
                _a.Put(Movz(true, 0, 0));
                break;
            }
            default: throw new CompileError($"error: FTLC does not support machine operation {kind} on ARM64 (in '{_f.Name}')");
        }
        if (i.Uses > 0) Done(i, 0);
    }

    // ---- threads ----

    /// <summary>The thread pointer: a register of its own on Linux; on macOS a slot of the system's per-thread table, whose key
    /// the runtime keeps in __ftl_tls_slot. Uses only r and lr.</summary>
    private void ThreadPointer(int r)
    {
        if (Target.Current.Os == Os.Linux) { _a.Put(Tpidr | (uint)r); return; }
        // A pthread key holds it. Its offset is in the slot; the keys' values start at the system's thread pointer.
        _a.Put([TpidrRo | (uint)r, LogI(Logic.And, true, r, r, Bitmask(~7UL, true))]);
        _a.Reloc(Adrp(Lr), RelocKind.SlotPage, null, null);
        _a.Reloc(Mem(3, 1, false, Lr, Lr, 0), RelocKind.SlotLow, null, null);
        _a.Put(MemX(3, 1, false, r, r, Lr));
    }

    private void ThreadAddress(int r, Var v, long off)
    {
        ThreadPointer(r);
        _a.Reloc(AddI(true, r, r, 0, sub: true) | 1u << 22, RelocKind.TlsHigh, null, v, off);
        _a.Reloc(AddI(true, r, r, 0, sub: true), RelocKind.TlsLow, null, v, off);
    }
}
