using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>What the register allocator knows of a machine: two banks of up to 32 registers, bit k is register k.</summary>
public abstract class RegFile
{
    public abstract uint CallerSaved { get; }
    public abstract uint CallerSavedFloat { get; }
    public abstract uint Allocatable { get; }
    public abstract uint AllocatableFloat { get; }

    /// <summary>Registers an instruction destroys, besides writing its result.</summary>
    public abstract (uint Int, uint Float) Clobbers(Inst i);

    /// <summary>What <paramref name="fl"/> of <see cref="Clobbers"/> means to a value of 16 bytes or more.</summary>
    public virtual uint VectorClobbers(uint fl) => fl;

    /// <summary>The register that argument <paramref name="k"/> travels in; -1: the stack.</summary>
    public abstract int ArgReg(ReadOnlySpan<Ty> tys, int k);

    /// <summary>Registers that division and the high half of a product are bound to, as x86 has them.</summary>
    public virtual bool FixedDivision => false;
}

public sealed class X64Registers : RegFile
{
    public static readonly X64Registers Instance = new();
    public override uint CallerSaved => RegAlloc.CallerSaved;
    public override uint CallerSavedFloat => 0xFFFF;
    public override uint Allocatable => RegAlloc.Allocatable;
    public override uint AllocatableFloat => RegAlloc.AllocatableFloat;
    public override (uint Int, uint Float) Clobbers(Inst i) => RegAlloc.Clobbers(i);
    public override int ArgReg(ReadOnlySpan<Ty> tys, int k) => RegAlloc.ArgReg(tys, k);
    public override bool FixedDivision => true;
}
