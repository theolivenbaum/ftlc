using Ftlc.Front;
using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>x0-x14 and v0-v7, v16-v28 are for calls to destroy, x19-x28 and v8-v15 to keep; x15-x17 and v29-v31 are the code
/// generator's; x18 belongs to the system. Eight integers and eight floating-point numbers travel in registers.</summary>
public sealed class A64Registers : RegFile
{
    public static readonly A64Registers Instance = new();
    private const uint Args = 0xFF;

    public override uint CallerSaved => 0x7FFF;
    public override uint CallerSavedFloat => 0x1FFF00FF;
    public override uint Allocatable => 0x1FF87FFF;
    public override uint AllocatableFloat => 0x1FFFFFFF;

    public override (uint Int, uint Float) Clobbers(Inst i) => i.Op switch
    {
        Op.Call => (CallerSaved, CallerSavedFloat),
        Op.AsmOp => ((int)(i.Imm & 255) == AsmKind.Barrier ? 0 : Args | 1u << 8, 0),
        Op.Syscall => (Args | 1u << 8, 0),
        _ => (0, 0),
    };

    /// <summary>A call keeps the low halves of v8 to v15 only.</summary>
    public override uint VectorClobbers(uint fl) => fl == 0 ? 0 : AllocatableFloat;

    public override int ArgReg(ReadOnlySpan<Ty> tys, int k)
    {
        int ints = 0, floats = 0;
        for (int n = 0; ; n++)
        {
            int r = tys[n] is Ty.F32 or Ty.F64 ? floats++ : ints++;
            if (n == k) return r < 8 ? r : -1;
        }
    }

    public static int StackBytes(ReadOnlySpan<Ty> t)
    {
        int ints = 0, floats = 0, n = 0;
        foreach (Ty x in t) if ((x is Ty.F32 or Ty.F64 ? floats++ : ints++) >= 8) n += 8;
        return n;
    }
}
