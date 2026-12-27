using System.Buffers.Binary;
using Ftlc.Front;
using Ftlc.IR;
using Ftlc.Support;
using static Ftlc.Backend.A64;

namespace Ftlc.Backend;

public sealed class A64BackEnd(Os os) : BackEnd
{
    public override ICodeGen NewGenerator(in CodeOptions o) => new A64Codegen(o.Vectors);
    public override bool Provides(Func f) => A64MachineCode.Is(f, os);
    public override string[] Callees(Func f) => A64MachineCode.Callees(f, os);
    public override FuncCode? Make(Func f, Func<string, Func> runtime) => A64MachineCode.Make(f, os, runtime);

    public override string[] Roots => os == Os.MacOS ? ["__ftl_host_init"] : [];
    public override string[] RootVars => os == Os.MacOS ? [.. base.RootVars, "__ftl_tls_slot"] : base.RootVars;

    public override byte[] Link(LinkInput p) => os == Os.MacOS ? new MachO().Link(p) : new A64Linker { Packed = p.Packed }.Link(p.Code, p.Main, p.Exit, p.Extra, p.Symbols);

    /// <summary>Fills an instruction's address bits.</summary>
    public static void Relocate(Span<byte> code, in CodeReloc r, long target, long place, long tcb)
    {
        uint w = BinaryPrimitives.ReadUInt32LittleEndian(code[r.At..]);
        long v = target + r.Addend;
        switch (r.Kind)
        {
            case RelocKind.Branch26:
                if (!Aim(ref w, v - place)) throw new CompileError("error: the program's code does not fit in 128 MB");
                break;
            case RelocKind.Page:
            {
                long d = (v >> 12) - (place >> 12);
                if (d is < -(1L << 20) or >= 1L << 20) throw new CompileError("error: an address is more than 4 GB away");
                w |= ((uint)d & 3) << 29 | ((uint)(d >> 2) & 0x7FFFF) << 5;
                break;
            }
            case RelocKind.Low: w |= ((uint)v & 0xFFF) << 10; break;
            case RelocKind.LowScaled:
            {
                int size = (w & 0x04800000) == 0x04800000 ? 4 : (int)(w >> 30);
                if ((v & (1L << size) - 1) != 0) throw new InvalidOperationException($"misaligned address {v:x}");
                w |= (((uint)v & 0xFFF) >> size) << 10;
                break;
            }
            case RelocKind.TlsLow or RelocKind.TlsHigh:
                long back = tcb - v;
                if (back is < 0 or >= 1 << 24) throw new CompileError("error: the thread-local variables take more than 16 MB");
                w |= (uint)(r.Kind == RelocKind.TlsLow ? back & 0xFFF : back >> 12) << 10;
                break;
            default: throw new InvalidOperationException(r.Kind.ToString());
        }
        BinaryPrimitives.WriteUInt32LittleEndian(code[r.At..], w);
    }
}

/// <summary>ELF for ARM64 Linux: segments on 64 KB, the largest page of the system.</summary>
public sealed class A64Linker : Linker
{
    protected override long Page => 0x10000;
    protected override int Machine => 183;

    protected override long Relocate(Span<byte> code, in CodeReloc r, long target, long place, long tcb)
    {
        A64BackEnd.Relocate(code, r, target, place, tcb);
        return 0;
    }

    protected override FuncCode Start(Func main, Func exit, List<Var> globals)
    {
        var a = new A64Assembler();
        a.Address(9, null, null, 0);
        a.Put([SetTpidr | 9, Movz(true, Fp, 0), Movz(true, Lr, 0), Mem(3, 1, false, 0, Sp, 0), AddI(true, 1, Sp, 8), AddR(true, 2, 1, 0, by: 3), AddI(true, 2, 2, 8)]);
        foreach (Var v in globals)
            if (v.Name is "environ" or "__ftl_envp" && v.Ty.Size == 8 && !v.Static)
            {
                a.Address(9, null, v, 0);
                a.Put(Mem(3, 0, false, 2, 9, 0));
            }
        a.Call(main);
        a.Call(exit);
        a.Put(Udf);
        return new FuncCode { Name = "_start", Code = a.Bytes(), Relocs = [.. a.Relocs] };
    }
}
