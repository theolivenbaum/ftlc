using System.Buffers.Binary;
using System.Text;
using Ftlc.Front;
using Ftlc.IR;

namespace Ftlc.Backend.Wasm;

/// <summary>The opcodes that are named; the arithmetic ones are computed from the first of their group.</summary>
public static class Wop
{
    public const byte Unreachable = 0x00, Block = 0x02, Loop = 0x03, If = 0x04, Else = 0x05, Throw = 0x08, End = 0x0B, Br = 0x0C, BrIf = 0x0D,
        BrTable = 0x0E, Return = 0x0F, Call = 0x10, CallIndirect = 0x11, ReturnCall = 0x12, ReturnCallIndirect = 0x13, Drop = 0x1A,
        Select = 0x1B, TryTable = 0x1F, LocalGet = 0x20, LocalSet = 0x21, LocalTee = 0x22, GlobalGet = 0x23, GlobalSet = 0x24,
        I32Load = 0x28, I64Load = 0x29, F32Load = 0x2A, F64Load = 0x2B, I32Store = 0x36, I64Store = 0x37, F32Store = 0x38, F64Store = 0x39,
        MemorySize = 0x3F, MemoryGrow = 0x40, I32Const = 0x41, I64Const = 0x42, F32Const = 0x43, F64Const = 0x44,
        I32Eqz = 0x45, I32Eq = 0x46, I32Ne = 0x47, I32LtU = 0x49, I64Eqz = 0x50, I64Eq = 0x51, F32Eq = 0x5B, F64Eq = 0x61, F32Lt = 0x5D, F64Lt = 0x63,
        I32Clz = 0x67, I32Add = 0x6A, I32And = 0x71, I32Or = 0x72, I64Clz = 0x79, I64Add = 0x7C, F32Abs = 0x8B, F64Abs = 0x99,
        I32Wrap = 0xA7, I64ExtendS = 0xAC, I64ExtendU = 0xAD, F32ConvertI32S = 0xB2, F32Demote = 0xB6, F64ConvertI32S = 0xB7, F64Promote = 0xBB,
        I32FromF32 = 0xBC, I64FromF64 = 0xBD, F32FromI32 = 0xBE, F64FromI64 = 0xBF, I32Extend8 = 0xC0, I64Extend8 = 0xC2,
        Prefix = 0xFC, Empty = 0x40;
    public const int MemoryCopy = 10, MemoryFill = 11;

    public static byte TypeOf(char t) => t switch { 'i' => 0x7F, 'l' => 0x7E, 'f' => 0x7D, 'v' => 0x7B, _ => 0x7C };
    public static char Char(Ty t) => t switch { Ty.I32 => 'i', Ty.F32 => 'f', Ty.F64 => 'd', Ty.V128 => 'v', _ => 'l' };
}

/// <summary>A growing array of bytes with the encodings that WebAssembly uses.</summary>
public sealed class WasmBuffer
{
    private byte[] _b = new byte[256];
    public int Length { get; private set; }
    public ReadOnlySpan<byte> Bytes => _b.AsSpan(0, Length);

    public void Clear() => Length = 0;

    private Span<byte> Grow(int n)
    {
        if (Length + n > _b.Length) Array.Resize(ref _b, Math.Max(_b.Length * 2, Length + n));
        Length += n;
        return _b.AsSpan(Length - n, n);
    }

    public void Byte(int v) => Grow(1)[0] = (byte)v;
    public void Append(ReadOnlySpan<byte> s) => s.CopyTo(Grow(s.Length));

    public void Uleb(ulong v)
    {
        for (; v >= 0x80; v >>= 7) Byte((int)(v & 0x7F) | 0x80);
        Byte((int)v);
    }

    public void Uleb(int v) => Uleb((ulong)v);

    public void Sleb(long v)
    {
        for (; v is < -64 or > 63; v >>= 7) Byte((int)(v & 0x7F) | 0x80);
        Byte((int)(v & 0x7F));
    }

    public void F32(int bits) => BinaryPrimitives.WriteInt32LittleEndian(Grow(4), bits);
    public void F64(long bits) => BinaryPrimitives.WriteInt64LittleEndian(Grow(8), bits);

    public void Name(string s)
    {
        Uleb(Encoding.UTF8.GetByteCount(s));
        Encoding.UTF8.GetBytes(s, Grow(Encoding.UTF8.GetByteCount(s)));
    }

    /// <summary>Between what a caller passes and what the function takes, when a cast or a missing prototype made them
    /// differ; only the bits matter.</summary>
    public void Convert(char from, char to)
    {
        if (from == to) return;
        switch (from)
        {
            case 'f': Byte(Wop.I32FromF32); Convert('i', to); return;
            case 'd': Byte(Wop.I64FromF64); Convert('l', to); return;
            case 'i' when to == 'f': Byte(Wop.F32FromI32); return;
            case 'i': Byte(Wop.I64ExtendS); Convert('l', to); return;
            case 'l' when to == 'd': Byte(Wop.F64FromI64); return;
            default: Byte(Wop.I32Wrap); Convert('i', to); return;
        }
    }

    public void Zero(char type) => Append(type switch { 'i' => [Wop.I32Const, 0], 'l' => [Wop.I64Const, 0], 'f' => [Wop.F32Const, 0, 0, 0, 0], _ => [Wop.F64Const, 0, 0, 0, 0, 0, 0, 0, 0] });

    /// <summary>A section or another part whose length goes first.</summary>
    public void Sized(WasmBuffer part) { Uleb(part.Length); Append(part.Bytes); }

    public void Remove(int at, int n)
    {
        _b.AsSpan(at + n, Length - at - n).CopyTo(_b.AsSpan(at));
        Length -= n;
    }
}

/// <summary>Function types, written as "parameters>result" with a letter for each value: i l f d.</summary>
public static class WasmSig
{
    public static char Address => Target.Current.PtrSize == 8 ? 'l' : 'i';

    /// <summary>The type of a function of the program: addresses are 64-bit values, as in the IR.</summary>
    public static string Of(Func f)
    {
        if (f.Passed is { } passed)
        {
            string p = string.Create(passed.Params.Length, passed.Params, (to, from) => { for (int k = 0; k < to.Length; k++) to[k] = Wop.Char(from[k]); });
            return passed.Ret == Ty.None ? p + '>' : p + '>' + Wop.Char(passed.Ret);
        }
        CType t = f.X is { Scope: not null } ? Parser.CallTyOf(f) : f.Ty;
        bool import = Import(f) != null;
        var s = new StringBuilder();
        if (t.Base!.IsMemory) s.Append('l');
        if (t.Variadic) s.Append('l');
        foreach (CType p in t.Params) s.Append(Letter(p));
        s.Append('>');
        if (t.Base.Kind != TypeKind.Void && !t.Base.IsMemory) s.Append(Letter(t.Base));
        return s.ToString();

        char Letter(CType p) => import && p.IsPtr ? Address : Wop.Char(Lower.TyOf(p));
    }

    /// <summary>The module and the name that a host function is imported from.</summary>
    public static (string Module, string Name)? Import(Func f) =>
        HostNames.Import(f) is { } i ? i : !f.HasBody && f.Name.StartsWith("__wasi_", StringComparison.Ordinal) ? ("wasi_snapshot_preview1", f.Name["__wasi_".Length..]) : null;
}

/// <summary>A function's body without the places that the linker fills: <see cref="FuncCode.Relocs"/> says what to insert
/// where, in order.</summary>
public sealed class WasmCode : FuncCode
{
    public required string Sig;
    /// <summary>The types that indirect calls name, by index.</summary>
    public string[] Types = [];
}
