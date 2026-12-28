using Ftlc.Front;
using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>Calls of functions written in assembly, which know only the system's convention. FTLC's own is the same for
/// numbers and pointers; structures (small ones as their scalars), wide numbers and variable arguments go by address, so what stands between moves them to
/// the registers and stack places that the x86-64 psABI gives them, and the result back.</summary>
public static class SysV
{
    private enum Class : byte { None, Int, Sse, SseUp, X87, X87Up, Memory }

    private static readonly int[] Ints = [7, 6, 2, 1, 8, 9];
    private const int Rax = 0, Rdx = 2, Rsp = 4, Rbp = 5, R11 = 11;

    /// <summary>Whether FTLC's convention is another one for these types.</summary>
    public static bool Differs(CType f) => f.Variadic || f.Base!.IsMemory || Array.Exists(f.Params, p => p.IsMemory);

    /// <summary>The code between; null: a type that it does not know.</summary>
    public static AsmCode? Between(Func target, CType ret, ReadOnlySpan<CType> ps, bool variadic, Func<CType, Lower.Part[]?> partsOf)
    {
        var a = new Assembler();
        Class[]? result = ret.Kind == TypeKind.Void ? [] : ClassesOf(ret);
        if (result == null || ret.IsHalf) return null;
        bool inMemory = ret.IsMemory && result[0] == Class.Memory;
        // Where FTLC's convention brings a value: a register's home in the frame, or the caller's stack.
        int ints = 0, floats = 0, stack = 0;
        MemRef Next(bool f) => f ? floats < 8 ? new(Rbp, -64 - 8 * floats++) : new(Rbp, 16 + 8 * stack++) : ints < 6 ? new(Rbp, -8 - 8 * ints++) : new(Rbp, 16 + 8 * stack++);
        // What comes as scalars is put together in the frame: the object, and then its address.
        int room = 128;
        var together = new List<(Lower.Part[] Parts, MemRef[] From, int At)>();
        MemRef Whole(Lower.Part[] parts)
        {
            room += 32;
            together.Add((parts, Array.ConvertAll(parts, p => Next(p.Ty.IsFloat)), -room));
            return new(Rbp, 16 - room);
        }
        Lower.Part? one = partsOf(ret) is [var p1] ? p1 : null;
        MemRef hidden = one != null ? Whole([]) : ret.IsMemory ? Next(false) : default;
        int back = -room;
        // Where the psABI wants it.
        int outInts = inMemory ? 1 : 0, outFloats = 0, outStack = 0;
        var inRegs = new List<(CType T, Class[] C, MemRef From, int Int, int Sse)>();
        var onStack = new List<(CType T, MemRef From, int At)>();
        foreach (CType t in ps)
        {
            MemRef from = partsOf(t) is { } parts ? Whole(parts) : Next(t.IsFloat && !t.IsMemory);
            if (t.IsHalf || ClassesOf(t) is not { } c) return null;
            int i = c.Count(x => x == Class.Int), s = c.Count(x => x == Class.Sse);
            if (c[0] is not (Class.Memory or Class.X87) && outInts + i <= 6 && outFloats + s <= 8)
            {
                inRegs.Add((t, c, from, outInts, outFloats));
                (outInts, outFloats) = (outInts + i, outFloats + s);
                continue;
            }
            if (AlignOf(t) >= 16) outStack = (outStack + AlignOf(t) - 1) & -AlignOf(t);
            onStack.Add((t, from, outStack));
            outStack += (int)(t.Size + 7) / 8 * 8;
        }
        a.Push(Rbp);
        a.MovRR(Rbp, Rsp);
        a.AluRI(5, Rsp, room + outStack, true);
        a.AluRI(4, Rsp, onStack.Exists(x => AlignOf(x.T) > 16) ? -32 : -16, true);
        for (int k = 0; k < ints; k++) a.RM(0x89, Ints[k], new MemRef(Rbp, -8 - 8 * k), true);
        for (int k = 0; k < floats; k++) a.VexRM(1, 3, 0x11, k, 0, new MemRef(Rbp, -64 - 8 * k));
        foreach (var (parts, from, at) in together)
        {
            for (int k = 0; k < parts.Length; k++)
            {
                a.RM(0x8B, Rax, from[k], true);
                Keep(Rax, new MemRef(Rbp, at + (int)parts[k].At), (int)parts[k].Ty.Size);
            }
            a.Lea(Rax, new MemRef(Rbp, at));
            a.RM(0x89, Rax, new MemRef(Rbp, at + 16), true);
        }
        foreach (var (t, from, at) in onStack)
        {
            a.RM(0x8B, t.IsMemory ? R11 : Rax, from, true);
            if (!t.IsMemory) { a.RM(0x89, Rax, new MemRef(Rsp, at), true); continue; }
            int k = 0;
            for (; k + 8 <= t.Size; k += 8) { a.RM(0x8B, Rax, new MemRef(R11, k), true); a.RM(0x89, Rax, new MemRef(Rsp, at + k), true); }
            for (; k < t.Size; k++) { a.RM(0x0FB6, Rax, new MemRef(R11, k), false); a.RM(0x88, Rax, new MemRef(Rsp, at + k), false, byteReg: true); }
        }
        foreach (var (t, c, from, firstInt, firstSse) in inRegs)
        {
            if (!t.IsMemory)
            {
                if (c[0] == Class.Int) a.RM(0x8B, Ints[firstInt], from, true); else a.VexRM(1, 3, 0x10, firstSse, 0, from);
                continue;
            }
            a.RM(0x8B, R11, from, true);
            for (int k = 0, i = firstInt, s = firstSse; k < c.Length; k++)
                if (c[k] == Class.Int) a.RM(0x8B, Ints[i++], new MemRef(R11, 8 * k), true);
                else if (c[k] == Class.Sse && k + 1 < c.Length && c[k + 1] == Class.SseUp) a.VexRM(1, 0, 0x10, s++, 0, new MemRef(R11, 8 * k), l: c.Length == 4);
                else if (c[k] == Class.Sse) a.VexRM(1, 3, 0x10, s++, 0, new MemRef(R11, 8 * k));
        }
        if (inMemory) a.RM(0x8B, Ints[0], hidden, true);
        if (variadic) a.MovRI(Rax, outFloats);
        a.Call(target);
        if (ret.IsMemory && !inMemory)
        {
            a.RM(0x8B, R11, hidden, true);
            for (int k = 0, i = 0, s = 0; k < result.Length; k++)
            {
                long left = ret.Size - 8 * k;
                var to = new MemRef(R11, 8 * k);
                switch (result[k])
                {
                    case Class.Int:
                        int r = i++ == 0 ? Rax : Rdx;
                        Keep(r, to, (int)Math.Min(left, 8));
                        break;
                    case Class.Sse when k + 1 < result.Length && result[k + 1] == Class.SseUp: a.VexRM(1, 0, 0x11, s++, 0, to, l: result.Length == 4); break;
                    case Class.Sse: a.VexRM(1, left >= 8 ? 3 : 2, 0x11, s++, 0, to); break;
                    case Class.X87: a.RM(0xDB, 7, to, false); break;
                }
            }
        }
        if (one is { } o)
        {
            var from = new MemRef(Rbp, back + (int)o.At);
            int n = (int)o.Ty.Size;
            if (o.Ty.IsFloat) a.VexRM(1, n == 8 ? 3 : 2, 0x10, 0, 0, from);
            else a.RM(n switch { 1 => 0x0FB6, 2 => 0x0FB7, _ => 0x8B }, Rax, from, n == 8);
        }
        a.Bytes([0xC9, 0xC3]);
        return new AsmCode { Bytes = a.Code.AsSpan(0, a.Pos).ToArray(), Relocs = [.. a.Relocs], Align = 16 };

        // The low bytes of a register, which is not kept.
        void Keep(int r, MemRef to, int bytes)
        {
            if (bytes is 4 or 8) { a.RM(0x89, r, to, bytes == 8); return; }
            for (int n = 0; n < bytes; n++)
            {
                a.RM(0x88, r, to with { Disp = to.Disp + n }, false, byteReg: true);
                a.ShiftI(5, r, 8, true);
            }
        }
    }

    private static int AlignOf(CType t) => t.IsMemory ? (int)Math.Max(t.Is128 || t.Kind == TypeKind.Float128 || t.IsX87 ? 16 : t.Align, 8) : 8;

    /// <summary>The class of each eight bytes; null: not known.</summary>
    private static Class[]? ClassesOf(CType t)
    {
        if (t is { Kind: TypeKind.Struct, Size: 32, Struct.Fields: [{ Ty: { Kind: TypeKind.Vector, Size: 32 } }] }) return null;
        if (t.Size is 0 || t.Size > 16 && !(t.IsVector && t.Size == 32 || t is { Kind: TypeKind.Complex, Base.IsX87: true })) return [Class.Memory];
        var c = new Class[(t.Size + 7) / 8];
        if (!Classify(t, 0, c)) return null;
        if (c.Contains(Class.Memory)) return [Class.Memory];
        // An x87 number inside of a structure returns in st(0) too, but beside another one it is memory's.
        for (int k = 0; k < c.Length; k++) if (c[k] == Class.X87Up && (k == 0 || c[k - 1] != Class.X87)) return [Class.Memory];
        for (int k = 0; k < c.Length; k++) if (c[k] == Class.SseUp && (k == 0 || c[k - 1] is not (Class.Sse or Class.SseUp))) c[k] = Class.Sse;
        return c;
    }

    private static bool Classify(CType t, long at, Class[] c)
    {
        void Is(long byteAt, Class x)
        {
            ref Class o = ref c[byteAt / 8];
            o = o == x || o == Class.None ? x : o == Class.Memory || x == Class.Memory ? Class.Memory : o == Class.Int || x == Class.Int ? Class.Int
                : o is Class.X87 or Class.X87Up || x is Class.X87 or Class.X87Up ? Class.Memory : Class.Sse;
        }
        switch (t.Kind)
        {
            case TypeKind.Struct:
                foreach (Field f in t.Struct!.Fields)
                {
                    if (f.BitWidth > 0)
                    {
                        long from = 8 * f.Offset + f.BitOffset;
                        for (long b = from / 64; b <= (from + f.BitWidth - 1) / 64; b++) Is(at + 8 * b, Class.Int);
                    }
                    else if (f.Ty.Size == 0) continue;
                    else if (f.Ty.Kind is not (TypeKind.Struct or TypeKind.Array) && f.Ty.Align > 0 && (at + f.Offset) % Math.Min(f.Ty.Align, 16) != 0) Is(at, Class.Memory);
                    else if (!Classify(f.Ty, at + f.Offset, c)) return false;
                }
                return true;
            case TypeKind.Array:
                for (int k = 0; k < t.Count; k++) if (!Classify(t.Base!, at + k * t.Base!.Size, c)) return false;
                return true;
            case TypeKind.Complex: return Classify(t.Base!, at, c) && Classify(t.Base!, at + t.Base!.Size, c);
            case TypeKind.LDouble when t.IsX87: Is(at, Class.X87); Is(at + 8, Class.X87Up); return true;
            case TypeKind.Float128: Is(at, Class.Sse); Is(at + 8, Class.SseUp); return true;
            case TypeKind.Vector:
                Is(at, Class.Sse);
                for (int k = 8; k < t.Size; k += 8) Is(at + k, Class.SseUp);
                return true;
            default:
                Is(at, t.IsFloat ? Class.Sse : Class.Int);
                if (t.Size > 8) Is(at + 8, Class.Int);
                return true;
        }
    }
}
