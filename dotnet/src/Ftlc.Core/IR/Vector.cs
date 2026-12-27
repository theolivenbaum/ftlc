using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Ftlc.Front;

namespace Ftlc.IR;

/* Vector instructions. Ty is V128 or V256 (V256 only where Target says so), Mem the type M of a lane; lane 0 is at the lowest
   address. All but VMaskLoad and VMaskStore depend on their operands alone. A mask has lanes of 0 or -1.

   VConst                 Bits (the low half of them for V128)
   VSplat   scalar        all lanes; an I32 scalar gives its low bits to narrower lanes
   VScalar  scalar        lane 0; the others are 0
   VInsert  v, scalar     lane Imm replaced (V128 only)
   VExtract v             lane Imm as a scalar; Signed or not: how lanes of I8 and I16 extend to I32
   VAdd VSub VMul         modulo 2^n, or floating point; VMul not for I8
   VDiv VSqrt VFma        floating point; VFma is a * b + c, rounded once
   VMin VMax              integers of up to 32 bits by Signed; floating point: a < b ? a : b and a > b ? a : b, so b for a NaN
   VAbs                   integers of up to 32 bits, modulo 2^n
   VRound                 as FRound, by Imm
   VMulHi                 I16: the high half of the product, by Signed
   VMulWide               I64: the product of the low 32 bits of each lane, by Signed
   VMulAdd                I16, signed: products of lanes, neighbours added up to a lane of I32
   VSad                   I8, unsigned: absolute differences, eight added up to a lane of I64
   VAvg                   I8 and I16, unsigned: (a + b + 1) >> 1 without loss
   VAnd VOr VXor          bits; VAndNot is ~a & b
   VShl VShr VSar         by the scalar b (I32), not below 0; a count of the lane's size or more shifts everything out; not for I8,
                          VSar not for I64
   VShlV VShrV VSarV      the same with a count for each lane; I32 and I64, VSarV I32 only
   VEq VNe VLt VLe        a mask; integers by Signed; floating point: false for a NaN, VNe true
   VSelect  mask, a, b    a where the mask is set
   VMask    v             the top bit of each lane, lane 0 lowest, as an I32; for I16 v has to be a mask, and each lane gives two bits
   VWiden   v             the low lanes of M extended by Signed to lanes of the type Imm (a Mem)
   VNarrow  a, b          lanes of M to lanes of half the size: a's, then b's. Imm 0: drops the high bits; 1: all are known to fit when read
                          as unsigned; 2: as signed
   VCvt     v             lanes of M to lanes of the type Imm (a Mem): I32 - F32, I32 - F64, F32 - F64, by the size of the result: from a V128
                          to a V256 or back, or in the low half of a V128. To I32 it truncates. Signed
   VLow VHigh             half of a V256 as a V128; VHigh of a V128 moves its high half down
   VConcat  a, b          two V128 as a V256
   VReverse               the lanes in the opposite order
   VSplice  a, b          the lanes from Imm on of a, then of b
   VZip     a, b          a0 b0 a1 b1 ...; Imm 0 the first half of that, 1 the second
   VUnzip   a, b          of a's lanes, then b's, the even ones (Imm 0) or the odd ones (1); lanes of 32 and 64 bits
   VX86     a, b, c       what the x86 intrinsics ask for: Imm is the encoding (see X86Vector)

   VMaskLoad  p, mask     loads the lanes at p + Imm where the mask is set, 0 elsewhere; touches no other memory
   VMaskStore p, v, mask  stores these lanes only. Both for lanes of 32 and 64 bits, where Target.MaskedMemory
   VGather p, mask, index, (src)   x86's vpgather: Imm is the encoding, with the scale as its immediate
   VStr a, b, la, (lb)             x86's pcmpistri family; without la and lb the strings end at a zero. Imm: the
                                   immediate | what is wanted << 8 (0 the index, 1 the mask, or 0x90 | condition) */

/// <summary>The value of a vector constant.</summary>
public sealed record VecBits(long A, long B, long C, long D)
{
    public static VecBits Splat(Mem lane, long v)
    {
        ulong x = lane switch
        {
            Mem.I8 => (v & 0xFF) switch { var b => (ulong)b * 0x0101010101010101 },
            Mem.I16 => (ulong)(v & 0xFFFF) * 0x0001000100010001,
            Mem.I32 or Mem.F32 => (ulong)(v & 0xFFFFFFFF) * 0x0000000100000001,
            _ => (ulong)v,
        };
        return new((long)x, (long)x, (long)x, (long)x);
    }

    public static VecBits Of(ReadOnlySpan<byte> b)
    {
        Span<byte> t = stackalloc byte[32];
        t.Clear();
        b.CopyTo(t);
        ReadOnlySpan<long> l = MemoryMarshal.Cast<byte, long>(t);
        return new(l[0], l[1], l[2], l[3]);
    }

    public bool IsZero(Ty t) => (A | B) == 0 && (t == Ty.V128 || (C | D) == 0);
    public bool IsOnes(Ty t) => (A & B) == -1 && (t == Ty.V128 || (C & D) == -1);

    public byte[] ToBytes(Ty t)
    {
        var b = new byte[t == Ty.V256 ? 32 : 16];
        BinaryPrimitives.WriteInt64LittleEndian(b, A);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(8), B);
        if (t != Ty.V256) return b;
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(16), C);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(24), D);
        return b;
    }
}

public static class Vec
{
    public static int Bytes(Ty t) => t switch { Ty.V256 => 32, Ty.V128 => 16, Ty.I64 or Ty.F64 => 8, _ => 4 };
    public static Mem MemOf(Ty t) => t switch { Ty.I32 => Mem.I32, Ty.I64 => Mem.I64, Ty.F32 => Mem.F32, Ty.F64 => Mem.F64, Ty.V128 => Mem.V128, _ => Mem.V256 };
    public static Ty ScalarOf(Mem m) => m switch { Mem.I64 => Ty.I64, Mem.F32 => Ty.F32, Mem.F64 => Ty.F64, _ => Ty.I32 };
    public static bool IsFloat(Mem m) => m is Mem.F32 or Mem.F64;
    public static Inst Const(Ty t, VecBits b) => new(Op.VConst, t) { Bits = t == Ty.V128 ? b with { C = 0, D = 0 } : b };
}

/// <summary>The vector constants of a program as read-only variables, one for each value.</summary>
public sealed class VectorPool
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<VecBits, Lazy<Var>> _vars = [];

    public Var Get(VecBits bits, Ty t)
    {
        if (t == Ty.V128) bits = bits with { C = 0, D = 0 };
        return _vars.GetOrAdd(bits, static b => new Lazy<Var>(() => new Var
        {
            Name = "", Ty = CType.ArrayOf(CType.UChar, 32), Global = true, Static = true, Runtime = true, Defined = true, IsString = true,
            Align = 32, Data = b.ToBytes(Ty.V256),
        })).Value;
    }
}
