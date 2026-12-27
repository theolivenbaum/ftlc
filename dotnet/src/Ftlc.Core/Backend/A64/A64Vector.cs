using Ftlc.Front;
using Ftlc.IR;
using static Ftlc.Backend.A64;

namespace Ftlc.Backend;

/// <summary>Vector instructions: NEON on 16 bytes. F0 to F2 are free in each of them.</summary>
public sealed partial class A64Codegen
{
    // ---- instruction words; size: the logarithm of a lane's bytes; u: the bit that mostly means unsigned ----

    private static uint R3(int rd, int n, int m) => (uint)m << 16 | (uint)n << 5 | (uint)rd;
    private static uint Same(int op, bool u, int size, int rd, int n, int m) => 0x4E200400 | (u ? 1u << 29 : 0) | (uint)size << 22 | (uint)op << 11 | R3(rd, n, m);
    private static uint Misc(int op, bool u, int size, int rd, int n, bool q = true) => 0x0E200800 | (q ? 1u << 30 : 0) | (u ? 1u << 29 : 0) | (uint)size << 22 | (uint)op << 12 | R3(rd, n, 0);
    /// <summary>Lanes of size times lanes of size are lanes of twice that; high: of the upper halves.</summary>
    private static uint MulLong(bool u, int size, int rd, int n, int m, bool high = false, bool add = false) =>
        0x0E200000 | (high ? 1u << 30 : 0) | (u ? 1u << 29 : 0) | (uint)size << 22 | (add ? 8u : 12u) << 12 | R3(rd, n, m);
    /// <summary>1 uzp1, 3 zip1, 5 uzp2, 7 zip2.</summary>
    private static uint Permute(int op, int size, int rd, int n, int m) => 0x4E000800 | (uint)size << 22 | (uint)op << 12 | R3(rd, n, m);
    private static uint Ext(int rd, int n, int m, int bytes) => 0x6E000000 | (uint)bytes << 11 | R3(rd, n, m);
    private static uint ShiftImm(int op, bool u, int imm, int rd, int n, bool q = true) => 0x0F000400 | (q ? 1u << 30 : 0) | (u ? 1u << 29 : 0) | (uint)imm << 16 | (uint)op << 11 | R3(rd, n, 0);
    private static uint Lane(int size, int k) => (uint)((k << 1 | 1) << size) << 16;

    private const int OpAdd = 16, OpMul = 19, OpGt = 6, OpGe = 7, OpEq = 17, OpShl = 8, OpAddPairs = 23;
    private static uint Widen(bool u, int size, int rd, int n) => ShiftImm(20, u, 8 << size, rd, n, q: false);

    /// <summary>The word of movi, mvni or fmov for a constant of two equal halves; 0: there is none.</summary>
    private static uint Movi(VecBits b)
    {
        if (b.A != b.B) return 0;
        ulong v = (ulong)b.A;
        static uint Imm(uint word, uint cmode, ulong x) => word | (uint)(x >> 5 & 7) << 16 | cmode << 12 | (uint)(x & 31) << 5;
        if (v == (v & 0xFF) * 0x0101010101010101) return Imm(0x4F000400, 14, v & 0xFF);
        uint bits = 0;
        bool whole = true;
        for (int k = 0; k < 8; k++)
        {
            uint x = (uint)(v >> 8 * k) & 0xFF;
            whole &= x is 0 or 0xFF;
            bits |= (uint)(x & 1) << k;
        }
        if (whole) return Imm(0x6F000400, 14, bits);
        uint w = (uint)v;
        if (w == v >> 32)
        {
            for (int not = 0; not < 2; not++)
            {
                uint x = not == 0 ? w : ~w, word = not == 0 ? 0x4F000400u : 0x6F000400u;
                for (int k = 0; k < 4; k++) if ((x & ~(0xFFu << 8 * k)) == 0) return Imm(word, (uint)(2 * k), x >> 8 * k);
                if (x >> 16 == (x & 0xFFFF)) for (int k = 0; k < 2; k++) if ((x & 0xFFFF & ~(0xFFu << 8 * k)) == 0) return Imm(word, (uint)(8 + 2 * k), (x & 0xFFFF) >> 8 * k);
            }
            if (Imm8(w, false) is >= 0 and var f) return Imm(0x4F000400, 15, (ulong)f);
        }
        return Imm8((long)v, true) is >= 0 and var d ? Imm(0x6F000400, 15, (ulong)d) : 0;
    }

    /// <summary>Uses S0 for the address of one that is in memory.</summary>
    private void Constant(int r, VecBits b)
    {
        if (Movi(b) is not 0 and var w) { _a.Put(w | (uint)r); return; }
        Var v = vectors.Get(b, Ty.V128);
        _a.Reloc(Adrp(S0), RelocKind.Page, null, v);
        _a.Reloc(Mem(4, 1, true, r, S0, 0), RelocKind.LowScaled, null, v);
    }

    private void Vector(Inst i)
    {
        Inst a = i.A!, b = i.B!;
        IR.Mem m = i.Mem;
        bool fl = Vec.IsFloat(m), u = !i.Signed;
        int n = A64Folding.Size(m), sz = n & 1;
        if (i.Ty == Ty.V256 || a is { Ty: Ty.V256 }) throw No(i);
        switch (i.Op)
        {
            case Op.VConst: { int d = DstF(i); Constant(d, i.Bits!); DoneF(i, d); break; }
            case Op.VAdd: Two(i, fl ? Same(26, false, sz, 0, 0, 0) : Same(OpAdd, false, n, 0, 0, 0)); break;
            case Op.VSub: Two(i, fl ? Same(26, false, 2 | sz, 0, 0, 0) : Same(OpAdd, true, n, 0, 0, 0)); break;
            case Op.VMul when !fl && n == 3:
            {
                int x = UseF(a, F0), y = UseF(b, F1), d = DstF(i);
                _a.Put([Misc(0, false, 2, F2, y), Same(OpMul, false, 2, F2, F2, x), Misc(2, true, 2, F2, F2), ShiftImm(10, false, 64 + 32, F2, F2),
                    Misc(18, false, 2, F0, x, false), Misc(18, false, 2, F1, y, false), MulLong(true, 2, F2, F0, F1, add: true)]);
                DoneF(i, F2);
                break;
            }
            case Op.VMul: Two(i, fl ? Same(27, true, sz, 0, 0, 0) : Same(OpMul, false, n, 0, 0, 0)); break;
            case Op.VDiv: Two(i, Same(31, true, sz, 0, 0, 0)); break;
            case Op.VMin or Op.VMax when fl:
            {
                // The second one unless the first is less (greater).
                int x = UseF(a, F0), y = UseF(b, F1);
                _a.Put(i.Op == Op.VMin ? Same(28, true, 2 | sz, F2, y, x) : Same(28, true, 2 | sz, F2, x, y));
                _a.Put(Same(3, true, 1, F2, x, y));
                DoneF(i, F2);
                break;
            }
            case Op.VMin: Two(i, Same(13, u, n, 0, 0, 0)); break;
            case Op.VMax: Two(i, Same(12, u, n, 0, 0, 0)); break;
            case Op.VAbs: One(i, Misc(11, false, n, 0, 0)); break;
            case Op.VSqrt: One(i, Misc(31, true, 2 | sz, 0, 0)); break;
            case Op.VRound:
                One(i, (i.Imm & 4) != 0 ? Misc(25, true, ((i.Imm & 8) != 0 ? 2 : 0) | sz, 0, 0)
                    : (i.Imm & 3) switch { 0 => Misc(24, false, sz, 0, 0), 1 => Misc(25, false, sz, 0, 0), 2 => Misc(24, false, 2 | sz, 0, 0), _ => Misc(25, false, 2 | sz, 0, 0) });
                break;
            case Op.VFma:
            {
                int x = UseF(a, F0), y = UseF(b, F1), d = DstF(i);
                if (d == x || d == y) d = F2;
                IntoF(d, i.C!);
                _a.Put(Same(25, false, sz, d, x, y));
                DoneF(i, d);
                break;
            }
            case Op.VMulHi or Op.VMulAdd:
            {
                int x = UseF(a, F0), y = UseF(b, F1), d = DstF(i);
                bool hi = i.Op == Op.VMulHi;
                _a.Put(MulLong(hi && u, 1, F2, x, y));
                _a.Put(MulLong(hi && u, 1, F1, x, y, high: true));
                _a.Put(hi ? Permute(5, 1, d, F2, F1) : Same(OpAddPairs, false, 2, d, F2, F1));
                DoneF(i, d);
                break;
            }
            case Op.VMulWide:
            {
                int x = UseF(a, F0), y = UseF(b, F1), d = DstF(i);
                _a.Put([Misc(18, false, 2, F0, x, false), Misc(18, false, 2, F1, y, false), MulLong(u, 2, d, F0, F1)]);
                DoneF(i, d);
                break;
            }
            case Op.VSad:
            {
                int x = UseF(a, F0), y = UseF(b, F1), d = DstF(i);
                _a.Put([Same(14, true, 0, d, x, y), Misc(2, true, 0, d, d), Misc(2, true, 1, d, d), Misc(2, true, 2, d, d)]);
                DoneF(i, d);
                break;
            }
            case Op.VAvg: Two(i, Same(2, true, n, 0, 0, 0)); break;
            case Op.VAnd: Two(i, Same(3, false, 0, 0, 0, 0)); break;
            case Op.VOr: Two(i, Same(3, false, 2, 0, 0, 0)); break;
            case Op.VXor: Two(i, Same(3, true, 0, 0, 0, 0)); break;
            case Op.VAndNot: Two(i, Same(3, false, 1, 0, 0, 0), swap: true); break;
            case Op.VShl or Op.VShr or Op.VSar: ShiftVector(i, n); break;
            case Op.VShlV or Op.VShrV or Op.VSarV:
            {
                // A count is a byte with a sign: more than 127 becomes 127.
                int x = UseF(a, F0), y = UseF(b, F1), d = DstF(i), top = (8 << n) - 7;
                _a.Put(ShiftImm(14, true, (8 << n) + top, F1, y));
                _a.Put(ShiftImm(0, true, (16 << n) - top, F1, F1));
                if (i.Op != Op.VShlV) _a.Put(Misc(11, true, n, F1, F1));
                _a.Put(Same(OpShl, i.Op != Op.VSarV, n, d, x, F1));
                DoneF(i, d);
                break;
            }
            case Op.VEq or Op.VNe or Op.VLt or Op.VLe:
            {
                int x = UseF(a, F0), y = UseF(b, F1), d = DstF(i);
                _a.Put(i.Op is Op.VEq or Op.VNe ? fl ? Same(28, false, sz, d, x, y) : Same(OpEq, true, n, d, x, y)
                    : fl ? Same(28, true, (i.Op == Op.VLt ? 2 : 0) | sz, d, y, x) : Same(i.Op == Op.VLt ? OpGt : OpGe, u, n, d, y, x));
                if (i.Op == Op.VNe) _a.Put(Misc(5, true, 0, d, d));
                DoneF(i, d);
                break;
            }
            case Op.VSelect:
            {
                int mask = UseF(a, F0), yes = UseF(b, F1), no = UseF(i.C!, F2), d = DstF(i);
                if (d == no && d != mask) _a.Put(Same(3, true, 2, d, yes, mask));
                else if (d == yes && d != mask) _a.Put(Same(3, true, 3, d, no, mask));
                else
                {
                    if (d != mask) _a.Put(VMov(d, mask));
                    _a.Put(Same(3, true, 1, d, yes, no));
                }
                DoneF(i, d);
                break;
            }
            case Op.VMask:
            {
                // Each lane keeps the bit that is its own, and these are added up.
                int x = UseF(a, F0), d = Dst(i);
                if (n != 1) { _a.Put(Misc(10, false, n, F0, x)); x = F0; }
                Constant(F1, n < 2 ? VecBits.Splat(IR.Mem.I64, unchecked((long)0x8040201008040201)) : n == 2 ? new(1 | 2L << 32, 4 | 8L << 32, 0, 0) : new(1, 2, 0, 0));
                _a.Put(Same(3, false, 0, F0, x, F1));
                int add = n < 2 ? 0 : n;
                for (int k = n < 2 ? 3 : n == 2 ? 2 : 1; k > 0; k--) _a.Put(Same(OpAddPairs, false, add, F0, F0, F0));
                _a.Put(n < 2 ? 0x0E003C00 | Lane(1, 0) | R3(d, F0, 0) : ToBits(false, d, F0));
                Done(i, d);
                break;
            }
            case Op.VSplat:
            {
                int d = DstF(i);
                _a.Put(fl ? 0x4E000400 | Lane(n, 0) | R3(d, UseF(a, F0), 0) : VDup(n, d, Use(a, S0)));
                DoneF(i, d);
                break;
            }
            case Op.VScalar:
            {
                int d = DstF(i);
                if (fl) _a.Put(F1Op(0, n == 3, d, UseF(a, F0)));
                else
                {
                    int s = Use(a, S0);
                    if (n < 2) { _a.Put(Ubfm(false, S0, s, 0, (8 << n) - 1)); s = S0; }
                    _a.Put(FromBits(n == 3, d, s));
                }
                DoneF(i, d);
                break;
            }
            case Op.VInsert:
            {
                int d = DstF(i);
                if (fl && RegOf(b) == d) d = F2;
                IntoF(d, a);
                _a.Put(fl ? 0x6E000400 | Lane(n, (int)i.Imm) | R3(d, UseF(b, F1), 0) : 0x4E001C00 | Lane(n, (int)i.Imm) | R3(d, UseZ(b, S0), 0));
                DoneF(i, d);
                break;
            }
            case Op.VExtract:
            {
                int x = UseF(a, F0);
                uint at = Lane(n, (int)i.Imm);
                if (fl) { int f = DstF(i); _a.Put(0x5E000400 | at | R3(f, x, 0)); DoneF(i, f); break; }
                int d = Dst(i);
                _a.Put((n < 2 && i.Signed ? 0x0E002C00u : n == 3 ? 0x4E003C00u : 0x0E003C00u) | at | R3(d, x, 0));
                Done(i, d);
                break;
            }
            case Op.VWiden:
            {
                int d = DstF(i), x = UseF(a, F0);
                for (int s = n; s < A64Folding.Size((IR.Mem)i.Imm); s++) { _a.Put(Widen(u, s, d, x)); x = d; }
                DoneF(i, d);
                break;
            }
            // What fits keeps its low bits.
            case Op.VNarrow: Two(i, Permute(1, n - 1, 0, 0, 0)); break;
            case Op.VCvt:
            {
                int d = DstF(i), x = UseF(a, F0);
                switch (m, (IR.Mem)i.Imm)
                {
                    case (IR.Mem.I32, IR.Mem.F32): _a.Put(Misc(29, u, 0, d, x)); break;
                    case (IR.Mem.F32, IR.Mem.I32): _a.Put(Misc(27, u, 2, d, x)); break;
                    case (IR.Mem.I32, IR.Mem.F64): _a.Put(Widen(u, 2, d, x)); _a.Put(Misc(29, u, 1, d, d)); break;
                    case (IR.Mem.F64, IR.Mem.I32): _a.Put(Misc(27, u, 3, d, x)); _a.Put(Misc(18, false, 2, d, d, false)); break;
                    case (IR.Mem.F32, IR.Mem.F64): _a.Put(Misc(23, false, 1, d, x, false)); break;
                    case (IR.Mem.F64, IR.Mem.F32): _a.Put(Misc(22, false, 1, d, x, false)); break;
                    default: throw No(i);
                }
                DoneF(i, d);
                break;
            }
            case Op.VHigh: One(i, 0x4E000400 | Lane(3, 1)); break;
            case Op.VReverse:
            {
                int d = DstF(i), x = UseF(a, F0);
                if (n < 3) { _a.Put(Misc(0, false, n, d, x)); x = d; }
                _a.Put(Ext(d, x, x, 8));
                DoneF(i, d);
                break;
            }
            case Op.VSplice:
            {
                int bytes = (int)i.Imm << n;
                if (bytes >= 16) throw No(i);
                Two(i, Ext(0, 0, 0, bytes));
                break;
            }
            case Op.VZip: Two(i, Permute(i.Imm == 0 ? 3 : 7, n, 0, 0, 0)); break;
            case Op.VUnzip: Two(i, Permute(i.Imm == 0 ? 1 : 5, n, 0, 0, 0)); break;
            default: throw No(i);
        }
    }

    private InvalidOperationException No(Inst i) => new($"{_f.Name}: no ARM64 code for {i}");

    private void Two(Inst i, uint word, bool swap = false)
    {
        int x = UseF(i.A!, F0), y = UseF(i.B!, F1), d = DstF(i);
        _a.Put(word | (swap ? R3(d, y, x) : R3(d, x, y)));
        DoneF(i, d);
    }

    private void One(Inst i, uint word)
    {
        int d = DstF(i);
        _a.Put(word | R3(d, UseF(i.A!, F0), 0));
        DoneF(i, d);
    }

    private void ShiftVector(Inst i, int n)
    {
        int x = UseF(i.A!, F0), d = DstF(i), bits = 8 << n;
        if (i.B!.IsConst)
        {
            uint c = (uint)i.B.Imm;
            if (c >= bits && i.Op != Op.VSar) _a.Put(VZero(d));
            else if (c == 0) { if (d != x) _a.Put(VMov(d, x)); }
            else _a.Put(i.Op == Op.VShl ? ShiftImm(10, false, bits + (int)c, d, x) : ShiftImm(0, i.Op == Op.VShr, 2 * bits - (int)Math.Min(c, (uint)bits), d, x));
        }
        else
        {
            // At most 64, for a count is a byte with a sign.
            int s = Use(i.B, S0);
            _a.Mov(false, S1, 64);
            _a.Put(AddR(false, Zr, s, S1, sub: true, flags: true));
            _a.Put(Csel(false, S1, s, S1, Lo));
            if (i.Op != Op.VShl) _a.Put(AddR(false, S1, Zr, S1, sub: true));
            _a.Put(VDup(n, F1, S1));
            _a.Put(Same(OpShl, i.Op != Op.VSar, n, d, x, F1));
        }
        DoneF(i, d);
    }
}
