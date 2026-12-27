using Ftlc.IR;
using Ftlc.Support;

namespace Ftlc.Backend;

/// <summary>Vector instructions: AVX2 and FMA in VEX forms. No operand in memory needs an alignment.</summary>
public sealed partial class Codegen
{
    // Prefixes and maps as Assembler.VexRR numbers them.
    private const int P66 = 1, PF3 = 2, PF2 = 3, M0F = 1, M38 = 2, M3A = 3;

    private MemRef Pool(VecBits b, Ty t) => new(R.None) { HasReloc = true, Kind = RelocKind.VarAbs, Sym = vectors.Get(b, t) };
    private MemRef PoolSplat(Mem lane, long v) => Pool(VecBits.Splat(lane, v), Ty.V256);

    /// <summary>Constants that an instruction makes without memory.</summary>
    public static bool Easy(Inst v) => v.Op == Op.VConst && (v.Bits!.IsZero(v.Ty) || v.Bits.IsOnes(v.Ty));

    private void Constant(int r, Inst v)
    {
        bool l = v.Ty == Ty.V256;
        if (v.Bits!.IsZero(v.Ty)) _a.VexRR(M0F, 0, 0x57, r, r, r);
        else if (v.Bits.IsOnes(v.Ty)) _a.VexRR(M0F, P66, 0x76, r, r, r, l: l);
        else _a.VexRM(M0F, 0, 0x10, r, 0, Pool(v.Bits, v.Ty), l: l);
    }

    /// <summary>op d, x, y: y from memory when it is there. With a negative scratch register even trivial constants are.</summary>
    private void Rvm(int map, int pp, int op, int d, int x, Inst y, bool l, bool w = false, int scratch = F0)
    {
        if (InMemory(y) && (scratch < 0 || !Easy(y))) _a.VexRM(map, pp, op, d, x, MemF(y), w, l);
        else _a.VexRR(map, pp, op, d, x, UseF(y, scratch), w, l);
    }

    private static int Bits(Mem m) => 8 * Passes.SizeOf(m);
    private static int Size(Mem m) => m switch { Mem.I8 => 0, Mem.I16 => 1, Mem.I32 or Mem.F32 => 2, _ => 3 };

    private void Vector(Inst i)
    {
        Inst a = i.A!, b = i.B!;
        Mem m = i.Mem;
        bool l = i.Ty == Ty.V256, fl = Vec.IsFloat(m);
        int n = Size(m), fp = m == Mem.F64 ? P66 : 0;
        switch (i.Op)
        {
            case Op.VConst: { int d = DstF(i); Constant(d, i); DoneF(i, d); break; }
            case Op.VAdd: Two(i, M0F, fl ? fp : P66, fl ? 0x58 : n switch { 0 => 0xFC, 1 => 0xFD, 2 => 0xFE, _ => 0xD4 }); break;
            case Op.VSub: Two(i, M0F, fl ? fp : P66, fl ? 0x5C : 0xF8 + n); break;
            case Op.VMul:
                if (fl) Two(i, M0F, fp, 0x59);
                else if (n == 1) Two(i, M0F, P66, 0xD5);
                else if (n == 2) Two(i, M38, P66, 0x40);
                else Mul64(i);
                break;
            case Op.VDiv: Two(i, M0F, fp, 0x5E); break;
            case Op.VMin: Two(i, fl || n == (i.Signed ? 1 : 0) ? M0F : M38, fl ? fp : P66, fl ? 0x5D : i.Signed ? n == 1 ? 0xEA : 0x38 + n / 2 : n == 0 ? 0xDA : 0x39 + n); break;
            case Op.VMax: Two(i, fl || n == (i.Signed ? 1 : 0) ? M0F : M38, fl ? fp : P66, fl ? 0x5F : i.Signed ? n == 1 ? 0xEE : 0x3C + n / 2 : n == 0 ? 0xDE : 0x3D + n); break;
            case Op.VAbs: One(i, M38, P66, 0x1C + n); break;
            case Op.VSqrt: One(i, M0F, fp, 0x51); break;
            case Op.VRound: One(i, M3A, P66, m == Mem.F64 ? 9 : 8, imm: (int)i.Imm); break;
            case Op.VFma: MulAdd(i, l); break;
            case Op.VMulHi: Two(i, M0F, P66, i.Signed ? 0xE5 : 0xE4); break;
            case Op.VMulWide: Two(i, i.Signed ? M38 : M0F, P66, i.Signed ? 0x28 : 0xF4); break;
            case Op.VMulAdd: Two(i, M0F, P66, 0xF5); break;
            case Op.VSad: Two(i, M0F, P66, 0xF6); break;
            case Op.VAvg: Two(i, M0F, P66, n == 0 ? 0xE0 : 0xE3); break;
            case Op.VAnd: Two(i, M0F, fl ? fp : P66, fl ? 0x54 : 0xDB); break;
            case Op.VOr: Two(i, M0F, fl ? fp : P66, fl ? 0x56 : 0xEB); break;
            case Op.VXor: Two(i, M0F, fl ? fp : P66, fl ? 0x57 : 0xEF); break;
            case Op.VAndNot: Two(i, M0F, fl ? fp : P66, fl ? 0x55 : 0xDF); break;
            case Op.VShl or Op.VShr or Op.VSar: ShiftVector(i, l, n); break;
            case Op.VShlV: Two(i, M38, P66, 0x47, w: n == 3); break;
            case Op.VShrV: Two(i, M38, P66, 0x45, w: n == 3); break;
            case Op.VSarV: Two(i, M38, P66, 0x46); break;
            case Op.VEq or Op.VNe or Op.VLt or Op.VLe: CompareVector(i, l, n); break;
            case Op.VSelect: SelectVector(i, l, n); break;
            case Op.VMask:
            {
                int s = UseF(a, F0), d = Dst(i);
                l = a.Ty == Ty.V256;
                if (n < 2) _a.VexRR(M0F, P66, 0xD7, d, 0, s, l: l);
                else _a.VexRR(M0F, n == 3 ? P66 : 0, 0x50, d, 0, s, l: l);
                Done(i, d);
                break;
            }
            case Op.VSplat or Op.VScalar: FromScalar(i, l, n, fl); break;
            case Op.VInsert: Insert(i, n, fl); break;
            case Op.VExtract: Extract(i, n, fl); break;
            case Op.VWiden:
                One(i, M38, P66, (i.Signed ? 0x20 : 0x30) + (n, Size((Mem)i.Imm)) switch { (0, 1) => 0, (0, 2) => 1, (0, 3) => 2, (1, 2) => 3, (1, 3) => 4, _ => 5 });
                break;
            case Op.VNarrow: Narrow(i, l, n); break;
            case Op.VCvt:
            {
                var (pp, op, wide) = (m, (Mem)i.Imm) switch
                {
                    (Mem.I32, Mem.F32) => (0, 0x5B, l), (Mem.F32, Mem.I32) => (PF3, 0x5B, l), (Mem.I32, Mem.F64) => (PF3, 0xE6, l),
                    (Mem.F64, Mem.I32) => (P66, 0xE6, a.Ty == Ty.V256), (Mem.F32, Mem.F64) => (0, 0x5A, l), (Mem.F64, Mem.F32) => (P66, 0x5A, a.Ty == Ty.V256),
                    _ => throw new InvalidOperationException($"{_f.Name}: no code for {i}"),
                };
                int d = DstF(i);
                if (InMemory(a)) _a.VexRM(M0F, pp, op, d, 0, MemF(a), l: wide); else _a.VexRR(M0F, pp, op, d, 0, UseF(a, F0), l: wide);
                DoneF(i, d);
                break;
            }
            case Op.VLow: { int d = DstF(i); IntoF(d, a, Ty.V128); DoneF(i, d); break; }
            case Op.VHigh:
            {
                int d = DstF(i), s = UseF(a, F0);
                if (a.Ty == Ty.V256) { _a.VexRR(M3A, P66, 0x39, s, 0, d, l: true); _a.Byte(1); }
                else _a.VexRR(M0F, P66, 0x6D, d, s, s);
                DoneF(i, d);
                break;
            }
            case Op.VConcat:
            {
                int d = DstF(i);
                Rvm(M3A, P66, 0x38, d, UseF(a, F1), b, true);
                _a.Byte(1);
                DoneF(i, d);
                break;
            }
            case Op.VReverse: Reverse(i, l, n); break;
            case Op.VSplice: Splice(i, l, (int)i.Imm << n); break;
            case Op.VZip:
            {
                int d = DstF(i), x = UseF(a, F1), y = UseF(b, F0), low = 0x60 + (n == 3 ? 0xC : n);
                if (l)
                {
                    // The quarters that matter to where the instruction reads.
                    Quads(F1, i.Imm == 0 ? 0x10 : 0x32, x);
                    Quads(F0, i.Imm == 0 ? 0x10 : 0x32, y);
                    _a.VexRR(M0F, P66, low, d, F1, F0, l: true);
                }
                else _a.VexRR(M0F, P66, i.Imm == 0 ? low : 0x68 + (n == 3 ? 5 : n), d, x, y);
                DoneF(i, d);
                break;
            }
            case Op.VUnzip:
            {
                int d = DstF(i);
                if (n == 2) { Rvm(M0F, 0, 0xC6, d, UseF(a, F1), b, l); _a.Byte(i.Imm == 0 ? 0x88 : 0xDD); }
                else Rvm(M0F, P66, i.Imm == 0 ? 0x14 : 0x15, d, UseF(a, F1), b, l);
                if (l) Quads(d, 0xD8);
                DoneF(i, d);
                break;
            }
            case Op.VX86: X86(i); break;
            case Op.VGather: Gather(i); break;
            case Op.VStr: StringCompare(i); break;
            case Op.VMaskLoad:
            {
                MemRef p = Address(a, i.Imm);
                int d = DstF(i);
                _a.VexRM(M38, P66, n == 3 ? 0x2D : 0x2C, d, UseF(b, F0), p, l: l);
                DoneF(i, d);
                break;
            }
            case Op.VMaskStore:
            {
                MemRef p = Address(a, i.Imm);
                int mask = UseF(i.C!, F0);
                _a.VexRM(M38, P66, n == 3 ? 0x2F : 0x2E, UseF(b, F1), mask, p, l: b.Ty == Ty.V256);
                break;
            }
            default: throw new InvalidOperationException($"{_f.Name}: no code for {i}");
        }
    }

    private void Two(Inst i, int map, int pp, int op, bool w = false)
    {
        int d = DstF(i);
        Rvm(map, pp, op, d, UseF(i.A!, F1), i.B!, i.Ty == Ty.V256, w);
        DoneF(i, d);
    }

    private void One(Inst i, int map, int pp, int op, int imm = -1)
    {
        int d = DstF(i);
        Rvm(map, pp, op, d, 0, i.A!, i.Ty == Ty.V256);
        if (imm >= 0) _a.Byte(imm);
        DoneF(i, d);
    }

    /// <summary>vpermq d, d, imm.</summary>
    private void Quads(int d, int imm, int from = -1) { _a.VexRR(M3A, P66, 0x00, d, 0, from < 0 ? d : from, w: true, l: true); _a.Byte(imm); }

    /// <summary>The low half of a 64-bit product, from 32-bit ones.</summary>
    private void Mul64(Inst i)
    {
        bool l = i.Ty == Ty.V256;
        int x = UseF(i.A!, F1);
        Rvm(M0F, P66, 0x70, F0, 0, i.B!, l);
        _a.Byte(0xB1);
        _a.VexRR(M38, P66, 0x40, F0, F0, x, l: l);                        // the two cross products
        Rvm(M0F, P66, 0xF4, F1, x, i.B!, l, scratch: -1);                 // the low halves
        int d = DstF(i);
        if (d != F1)
        {
            _a.VexRR(M0F, P66, 0x73, 6, d, F0, l: l);
            _a.Byte(32);
            _a.VexRR(M0F, P66, 0xFE, F1, F1, d, l: l);
            _a.VexRM(M0F, P66, 0xDB, F0, F0, PoolSplat(Mem.I64, -1L << 32), l: l);
            _a.VexRR(M0F, P66, 0xFE, d, F1, F0, l: l);
        }
        else
        {
            // No third register: both sums at once, then to the high halves.
            _a.VexRR(M38, P66, 0x02, F0, F0, F0, l: l);
            _a.VexRR(M0F, P66, 0x70, F0, 0, F0, l: l);
            _a.Byte(0x10);
            _a.VexRR(M0F, P66, 0x73, 6, F0, F0, l: l);
            _a.Byte(32);
            _a.VexRR(M0F, P66, 0xFE, F1, F1, F0, l: l);
        }
        DoneF(i, d);
    }

    private void MulAdd(Inst i, bool l)
    {
        bool w = i.Mem == Mem.F64;
        Inst a = i.A!, b = i.B!, c = i.C!;
        int d = DstF(i);
        // The accumulator's own register: 231, d += a * b.
        if (RegOf(c) == d && RegOf(a) != d && RegOf(b) != d)
        {
            Rvm(M38, P66, 0xB8, d, UseF(a, F1), b, l, w);
            DoneF(i, d);
            return;
        }
        IntoF(F1, a);
        int rc = UseF(c, F0);
        // 132: F1 = F1 * b + c
        Rvm(M38, P66, 0x98, F1, rc, b, l, w, -1);
        DoneF(i, F1);
    }

    private void ShiftVector(Inst i, bool l, int n)
    {
        int x = UseF(i.A!, F1), d = DstF(i);
        if (i.B!.IsConst)
        {
            int c = (int)Math.Min((uint)i.B.Imm, 255);
            _a.VexRR(M0F, P66, 0x70 + n, i.Op == Op.VShl ? 6 : i.Op == Op.VShr ? 2 : 4, d, x, l: l);
            _a.Byte(c);
        }
        else
        {
            _a.VexRR(M0F, P66, 0x6E, F0, 0, Use(i.B, S0));
            _a.VexRR(M0F, P66, (i.Op == Op.VShl ? 0xF0 : i.Op == Op.VShr ? 0xD0 : 0xE0) + n, d, x, F0, l: l);
        }
        DoneF(i, d);
    }

    private void CompareVector(Inst i, bool l, int n)
    {
        Inst a = i.A!, b = i.B!;
        int d = DstF(i);
        if (Vec.IsFloat(i.Mem))
        {
            Rvm(M0F, i.Mem == Mem.F64 ? P66 : 0, 0xC2, d, UseF(a, F1), b, l);
            _a.Byte(i.Op switch { Op.VEq => 0, Op.VNe => 4, Op.VLt => 17, _ => 18 });
            DoneF(i, d);
            return;
        }
        int eqMap = n == 3 ? M38 : M0F, eq = n == 3 ? 0x29 : 0x74 + n, gtMap = eqMap, gt = n == 3 ? 0x37 : 0x64 + n;
        bool not = i.Op == Op.VNe || (i.Signed || n == 3 ? i.Op == Op.VLe : i.Op == Op.VLt);
        int t = not || d == F1 || !(i.Signed || i.Op == Op.VEq) ? F0 : d;
        if (i.Op is Op.VEq or Op.VNe)
        {
            if (Easy(a)) (a, b) = (b, a);
            Rvm(eqMap, P66, eq, t, UseF(a, F1), b, l);
        }
        else if (i.Signed || n == 3)
        {
            // a < b is b > a; a <= b is not a > b.
            if (i.Op == Op.VLt) (a, b) = (b, a);
            if (i.Signed) Rvm(gtMap, P66, gt, t, UseF(a, F1), b, l);
            else
            {
                MemRef bias = PoolSplat(Mem.I64, long.MinValue);
                _a.VexRM(M0F, P66, 0xEF, F0, UseF(b, F0), bias, l: l);
                _a.VexRM(M0F, P66, 0xEF, F1, UseF(a, F1), bias, l: l);
                _a.VexRR(gtMap, P66, gt, t, F1, F0, l: l);
            }
        }
        else
        {
            // a <= b: min(a, b) == a. a < b: not b <= a.
            if (i.Op == Op.VLt) (a, b) = (b, a);
            int x = UseF(a, F1);
            Rvm(n == 0 ? M0F : M38, P66, n == 0 ? 0xDA : 0x39 + n, t, x, b, l);
            _a.VexRR(M0F, P66, eq, t, t, x, l: l);
        }
        if (not)
        {
            _a.VexRR(M0F, P66, 0x76, F1, F1, F1, l: l);
            _a.VexRR(M0F, P66, 0xEF, t, t, F1, l: l);
        }
        DoneF(i, t);
    }

    private void SelectVector(Inst i, bool l, int n)
    {
        Inst mask = i.A!, yes = i.B!, no = i.C!;
        int d = DstF(i), fp = Vec.IsFloat(i.Mem) ? i.Mem == Mem.F64 ? P66 : 0 : P66;
        bool fl = Vec.IsFloat(i.Mem);
        if (no.Op == Op.VConst && no.Bits!.IsZero(no.Ty)) { Rvm(M0F, fp, fl ? 0x54 : 0xDB, d, UseF(mask, F1), yes, l); DoneF(i, d); return; }
        if (yes.Op == Op.VConst && yes.Bits!.IsZero(yes.Ty)) { Rvm(M0F, fp, fl ? 0x55 : 0xDF, d, UseF(mask, F1), no, l); DoneF(i, d); return; }
        if (yes.Op == Op.VConst && yes.Bits!.IsOnes(yes.Ty)) { Rvm(M0F, fp, fl ? 0x56 : 0xEB, d, UseF(mask, F1), no, l); DoneF(i, d); return; }
        int m = UseF(mask, F0), x = UseF(no, F1);
        Rvm(M3A, P66, n < 2 ? 0x4C : n == 2 ? 0x4A : 0x4B, d, x, yes, l, scratch: -1);
        _a.Byte(m << 4);
        DoneF(i, d);
    }

    private void FromScalar(Inst i, bool l, int n, bool fl)
    {
        Inst a = i.A!;
        int d = DstF(i);
        bool memory = InMemory(a) && (n >= 2 || i.Op == Op.VSplat);
        if (i.Op == Op.VScalar)
        {
            if (memory) _a.VexRM(M0F, fl ? n == 3 ? PF2 : PF3 : n == 3 ? PF3 : P66, fl ? 0x10 : n == 3 ? 0x7E : 0x6E, d, 0, MemF(a));
            else if (!fl)
            {
                int s = Use(a, S0);
                if (n < 2) { _a.RR(n == 0 ? 0x0FB6 : 0x0FB7, S1, s, false, n == 0); s = S1; }
                _a.VexRR(M0F, P66, 0x6E, d, 0, s, w: n == 3);
            }
            else if (n == 3) _a.VexRR(M0F, PF3, 0x7E, d, 0, UseF(a, F0));
            else { int s = UseF(a, F0); _a.VexRR(M3A, P66, 0x21, d, s, s); _a.Byte(0x0E); }
            DoneF(i, d);
            return;
        }
        if (n == 3 && fl && !l)
        {
            // vmovddup
            if (memory) _a.VexRM(M0F, PF2, 0x12, d, 0, MemF(a)); else _a.VexRR(M0F, PF2, 0x12, d, 0, UseF(a, F0));
        }
        else
        {
            int op = fl ? n == 3 ? 0x19 : 0x18 : n switch { 0 => 0x78, 1 => 0x79, 2 => 0x58, _ => 0x59 };
            if (memory) _a.VexRM(M38, P66, op, d, 0, MemF(a), l: l);
            else if (fl) _a.VexRR(M38, P66, op, d, 0, UseF(a, F0), l: l);
            else
            {
                _a.VexRR(M0F, P66, 0x6E, F0, 0, Use(a, S0), w: n == 3);
                _a.VexRR(M38, P66, op, d, 0, F0, l: l);
            }
        }
        DoneF(i, d);
    }

    private void Insert(Inst i, int n, bool fl)
    {
        int d = DstF(i), x = UseF(i.A!, F1), k = (int)i.Imm;
        Inst b = i.B!;
        if (fl && n == 3)
        {
            int y = UseF(b, F0);
            if (k == 1) _a.VexRR(M0F, P66, 0x14, d, x, y);              // vunpcklpd
            else { _a.VexRR(M3A, P66, 0x0D, d, x, y); _a.Byte(1); }     // vblendpd
        }
        else if (fl)
        {
            Rvm(M3A, P66, 0x21, d, x, b, false);
            _a.Byte(k << 4);
        }
        else
        {
            int s = Use(b, S0), op = n switch { 0 => 0x20, 1 => 0xC4, _ => 0x22 };
            _a.VexRR(n == 1 ? M0F : M3A, P66, op, d, x, s, w: n == 3);
            _a.Byte(k);
        }
        DoneF(i, d);
    }

    private void Extract(Inst i, int n, bool fl)
    {
        int x = UseF(i.A!, F0), k = (int)i.Imm, half = 16 >> n;
        if (k >= half)
        {
            _a.VexRR(M3A, P66, 0x39, x, 0, F0, l: true);
            _a.Byte(1);
            (x, k) = (F0, k - half);
        }
        if (fl)
        {
            int f = DstF(i);
            if (k == 0) { if (f != x) _a.VexRR(M0F, 0, 0x28, f, 0, x); }
            else if (n == 3) _a.VexRR(M0F, P66, 0x15, f, x, x);
            else { _a.VexRR(M0F, 0, 0xC6, f, x, x); _a.Byte(k); }
            DoneF(i, f);
            return;
        }
        int d = Dst(i);
        if (n == 1) { _a.VexRR(M0F, P66, 0xC5, d, 0, x); _a.Byte(k); }
        else if (k == 0 && n >= 2) _a.VexRR(M0F, P66, 0x7E, x, 0, d, w: n == 3);
        else { _a.VexRR(M3A, P66, n == 0 ? 0x14 : 0x16, x, 0, d, w: n == 3); _a.Byte(k); }
        if (i.Signed && n < 2) _a.RR(n == 0 ? 0x0FBE : 0x0FBF, d, d, false, byteReg: n == 0);
        Done(i, d);
    }

    private void Narrow(Inst i, bool l, int n)
    {
        Inst a = i.A!, b = i.B!;
        int d = DstF(i);
        if (n == 3)
        {
            Rvm(M0F, 0, 0xC6, d, UseF(a, F1), b, l);
            _a.Byte(0x88);
        }
        else
        {
            bool signed = i.Imm == 2;
            int map = n == 2 && !signed ? M38 : M0F, op = n == 1 ? signed ? 0x63 : 0x67 : signed ? 0x6B : 0x2B;
            if (i.Imm != 0) Rvm(map, P66, op, d, UseF(a, F1), b, l);
            else
            {
                MemRef mask = PoolSplat(n == 1 ? Mem.I16 : Mem.I32, n == 1 ? 0xFF : 0xFFFF);
                _a.VexRM(M0F, P66, 0xDB, F1, UseF(a, F1), mask, l: l);
                if (a == b) _a.VexRR(map, P66, op, d, F1, F1, l: l);
                else
                {
                    _a.VexRM(M0F, P66, 0xDB, F0, UseF(b, F0), mask, l: l);
                    _a.VexRR(map, P66, op, d, F1, F0, l: l);
                }
            }
        }
        // The instructions work on each half: put the quarters in order.
        if (l) Quads(d, 0xD8);
        DoneF(i, d);
    }

    private void Reverse(Inst i, bool l, int n)
    {
        int d = DstF(i), x = UseF(i.A!, F0);
        if (n == 3)
        {
            if (l) Quads(d, 0x1B, x); else { _a.VexRR(M0F, P66, 0x70, d, 0, x); _a.Byte(0x4E); }
        }
        else
        {
            if (l) { Quads(d, 0x4E, x); x = d; }
            if (n == 2) { _a.VexRR(M0F, P66, 0x70, d, 0, x, l: l); _a.Byte(0x1B); }
            else
            {
                Span<byte> t = stackalloc byte[32];
                for (int k = 0; k < 32; k++) t[k] = (byte)(n == 0 ? 15 - (k & 15) : 14 - (k & 14) + (k & 1));
                _a.VexRM(M38, P66, 0x00, d, x, Pool(VecBits.Of(t), Ty.V256), l: l);
            }
        }
        DoneF(i, d);
    }

    private void Splice(Inst i, bool l, int bytes)
    {
        int d = DstF(i), x = UseF(i.A!, F1), y = UseF(i.B!, F0);
        if (bytes == 0) { if (d != x) _a.VexRR(M0F, 0, 0x28, d, 0, x, l: l); }
        else if (!l) { _a.VexRR(M3A, P66, 0x0F, d, y, x); _a.Byte(bytes); }
        else
        {
            // The middle: a's high half, b's low half. F0 may hold b, which only the last step below 16 bytes still needs.
            int mid = bytes > 16 && y == F0 ? F1 : F0;
            _a.VexRR(M3A, P66, 0x46, mid, x, y, l: true);
            _a.Byte(0x21);
            if (bytes == 16) _a.VexRR(M0F, 0, 0x28, d, 0, mid, l: true);
            else if (bytes < 16) { _a.VexRR(M3A, P66, 0x0F, d, mid, x, l: true); _a.Byte(bytes); }
            else { _a.VexRR(M3A, P66, 0x0F, d, y, mid, l: true); _a.Byte(bytes - 16); }
        }
        DoneF(i, d);
    }

    private void X86(Inst i)
    {
        long e = i.Imm;
        Inst a = i.A!, b = i.B!, c = i.C!;
        int map = X86Vector.Map(e), pp = X86Vector.Prefix(e), op = (int)(e & 255), imm = X86Vector.ImmOf(e);
        bool l = (e & X86Vector.L256) != 0, w = (e & X86Vector.W) != 0;
        if (!i.IsVec)
        {
            int r = Dst(i);
            _a.VexRR(map, pp, op, r, 0, UseF(a, F1), i.Ty == Ty.I64);
            Done(i, r);
            return;
        }
        if ((e & X86Vector.SseOnly) != 0) { Legacy(i, map, op, (e & X86Vector.HasImm) != 0 ? imm : -1); return; }
        int d = DstF(i);
        if ((e & X86Vector.DestSource) != 0)
        {
            if (RegOf(b) == d || RegOf(c) == d) d = F1;
            IntoF(d, a);
            Rvm(map, pp, op, d, UseF(b, F0), c, l, w, -1);
        }
        else if ((e & X86Vector.Is4) != 0)
        {
            int s = UseF(c, F0);
            Rvm(map, pp, op, d, UseF(a, F1), b, l, w, -1);
            imm = s << 4;
            e |= X86Vector.HasImm;
        }
        else if ((e & X86Vector.Group) != 0) _a.VexRR(map, pp, op, X86Vector.GroupOf(e), d, UseF(a, F1), w, l);
        else if ((e & X86Vector.Reversed) != 0) _a.VexRR(map, pp, op, UseF(a, F1), 0, d, w, l);
        else if (b == null) Rvm(map, pp, op, d, 0, a, l, w);
        else if (X86Vector.PicksFromRegister(e)) _a.VexRR(map, pp, op, d, UseF(a, F1), UseF(b, F0), w, l);
        else Rvm(map, pp, op, d, UseF(a, F1), b, l, w);
        if ((e & X86Vector.HasImm) != 0) _a.Byte(imm);
        DoneF(i, d);
    }

    /// <summary>Instructions without a VEX form (SHA): the destination is the first operand, and the third may have to be in xmm0.</summary>
    private void Legacy(Inst i, int map, int op, int imm)
    {
        Inst a = i.A!, b = i.B!, c = i.C!;
        IntoF(F1, a);
        op |= map == M38 ? 0x0F3800 : map == M3A ? 0x0F3A00 : 0x0F00;
        if (c == null) _a.RR(op, F1, UseF(b, F0), false);
        else if (RegOf(c) == 0) _a.RR(op, F1, UseF(b, F0), false);
        else
        {
            // xmm0 waits in the frame.
            var park = new MemRef(R.Rsp, _parkAt);
            _a.VexRM(M0F, 0, 0x11, 0, 0, park);
            int y = UseF(b, F0);
            if (y == 0) { _a.VexRR(M0F, 0, 0x28, F0, 0, 0); y = F0; }
            IntoF(0, c);
            _a.RR(op, F1, y, false);
            _a.VexRM(M0F, 0, 0x10, 0, 0, park);
        }
        if (imm >= 0) _a.Byte(imm);
        DoneF(i, F1);
    }

    private void Gather(Inst i)
    {
        long e = i.Imm;
        Inst index = i.C!;
        MemRef p = new(Use(i.A!, S0), 0) { Scale = X86Vector.ImmOf(e) };
        // Mask, result and index have to be three registers, and the mask is lost.
        int x = RegOf(index) is >= 0 and var r ? r : 0;
        var park = new MemRef(R.Rsp, _parkAt);
        if (RegOf(index) < 0) _a.VexRM(M0F, 0, 0x11, 0, 0, park, l: true);
        IntoF(F0, i.B!);
        IntoF(F1, i.Args![0]);
        if (RegOf(index) < 0) IntoF(0, index);
        p.Index = x;
        _a.VexRM(M38, P66, (int)(e & 255), F1, F0, p, (e & X86Vector.W) != 0, (e & X86Vector.L256) != 0);
        if (RegOf(index) < 0) _a.VexRM(M0F, 0, 0x10, 0, 0, park, l: true);
        DoneF(i, F1);
    }

    /// <summary>These have their lengths in eax and edx, and their result in ecx, xmm0 or the flags: what those hold waits in
    /// the frame.</summary>
    private void StringCompare(Inst i)
    {
        int want = (int)(i.Imm >> 8 & 255);
        bool mask = want == 1, lengths = i.C != null;
        MemRef x0 = new(R.Rsp, _parkAt), ax = new(R.Rsp, _parkAt + 16), dx = new(R.Rsp, _parkAt + 24), cx = new(R.Rsp, _parkAt + 32);
        IntoF(F1, i.A!);
        int y = UseF(i.B!, F0);
        if (lengths)
        {
            int la = Use(i.C!, S0), lb = Use(i.Args![0], S1);
            if (la != S0) _a.MovRR(S0, la);
            if (lb != S1) _a.MovRR(S1, lb);
            _a.RM(0x89, R.Rax, ax, true);
            _a.RM(0x89, R.Rdx, dx, true);
            _a.MovRR(R.Rax, S0);
            _a.MovRR(R.Rdx, S1);
        }
        if (mask) _a.VexRM(M0F, 0, 0x11, 0, 0, x0);
        else _a.RM(0x89, R.Rcx, cx, true);
        _a.VexRR(M3A, P66, (lengths ? 0x60 : 0x62) | (mask ? 0 : 1), F1, 0, y);
        _a.Byte((int)(i.Imm & 255));
        if (mask)
        {
            _a.VexRR(M0F, 0, 0x28, F1, 0, 0);
            _a.VexRM(M0F, 0, 0x10, 0, 0, x0);
        }
        else
        {
            if (want == 0) _a.MovRR(S0, R.Rcx);
            else _a.RR(0x0F00 | want, 0, S0, false, true);
            _a.RM(0x8B, R.Rcx, cx, true);
        }
        if (lengths)
        {
            _a.RM(0x8B, R.Rax, ax, true);
            _a.RM(0x8B, R.Rdx, dx, true);
        }
        if (mask) { DoneF(i, F1); return; }
        if (want != 0) _a.RR(0x0FB6, S0, S0, false, true);
        Done(i, S0);
    }

    private void X86Integer(Inst i, bool w)
    {
        int kind = (int)(i.Imm & 15), bytes = (int)(i.Imm >> 4), d;
        int x = Use(i.A!, S0), y = kind == 5 ? 0 : Use(i.B!, S1);
        switch (kind)
        {
            case 0:
                if (x != S0) _a.MovRR(S0, x);
                if (bytes == 2) _a.Byte(0x66);
                _a.RR(bytes == 1 ? 0x0F38F0 : 0x0F38F1, S0, y, w, bytes == 1, 0xF2);
                Done(i, S0);
                return;
            case 5: d = Dst(i); _a.RR(0x0FBD, d, x, w, prefix: 0xF3); break;
            case 3 or 4: d = Dst(i); _a.VexRR(M38, 0, kind == 3 ? 0xF5 : 0xF7, d, y, x, w); break;
            default: d = Dst(i); _a.VexRR(M38, kind == 1 ? PF2 : PF3, 0xF5, d, x, y, w); break;
        }
        Done(i, d);
    }
}
