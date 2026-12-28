using System.Buffers.Binary;

namespace Ftlc.Backend;

public static class R
{
    public const int Rax = 0, Rcx = 1, Rdx = 2, Rbx = 3, Rsp = 4, Rbp = 5, Rsi = 6, Rdi = 7, R8 = 8, R9 = 9, R10 = 10, R11 = 11, R12 = 12,
        R13 = 13, R14 = 14, R15 = 15, None = -1;
}

public enum RelocKind : byte { Call, FuncAbs, VarAbs, TlsOff, PoolAbs, LabelAbs, TableAbs, Relative, Abs64, Import, TypeIndex, TypeTable, HeapBase,
    // ARM64: a call; the page of an address; the rest of it in an addition or a load or store; the two halves of an
    // offset from the thread pointer; the address of macOS's __ftl_tls_slot.
    Branch26, Page, Low, LowScaled, TlsLow, TlsHigh, SlotPage, SlotLow }

/// <summary>A place in the code that the linker fills with 32 bits.</summary>
public struct CodeReloc
{
    public int At;
    public RelocKind Kind;
    public Front.Func? Fn;
    public Front.Var? Sym;
    public long Addend;         // of an address; the index of a pool constant, label or table
}

/// <summary>[base + index * scale + disp], with at most one symbol in the displacement.</summary>
public struct MemRef
{
    public int Base, Index, Scale;
    public long Disp;
    public RelocKind Kind;
    public Front.Var? Sym;
    public bool HasReloc, Tls;

    public MemRef(int b, long disp = 0) { Base = b; Index = R.None; Scale = 1; Disp = disp; }
    public readonly bool Uses(int r) => r != R.None && (Base == r || Index == r);
}

/// <summary>x86-64 instruction encoding. SSE instructions use the VEX forms throughout.</summary>
public sealed class Assembler
{
    public byte[] Code = new byte[1024];
    public int Pos;
    public readonly List<CodeReloc> Relocs = [];

    public void Reset() { Pos = 0; Relocs.Clear(); }

    private void Room(int n) { if (Pos + n > Code.Length) Array.Resize(ref Code, Math.Max(Code.Length * 2, Pos + n)); }
    public void Byte(int b) { Room(1); Code[Pos++] = (byte)b; }
    public void Bytes(ReadOnlySpan<byte> b) { Room(b.Length); b.CopyTo(Code.AsSpan(Pos)); Pos += b.Length; }
    public void Int32(int v) { Room(4); BinaryPrimitives.WriteInt32LittleEndian(Code.AsSpan(Pos), v); Pos += 4; }
    public void Int64(long v) { Room(8); BinaryPrimitives.WriteInt64LittleEndian(Code.AsSpan(Pos), v); Pos += 8; }

    private void ModMem(int reg, in MemRef m, int immBytes = 0)
    {
        reg &= 7;
        if (m.HasReloc || (m.Base == R.None && m.Index == R.None) || m.Base == R.None)
        {
            // No base register: absolute (not relative to rip), with a SIB byte.
            if (m.Base == R.None)
            {
                Byte(reg << 3 | 4);
                Byte((m.Index == R.None ? 4 << 3 : Log(m.Scale) << 6 | (m.Index & 7) << 3) | 5);
                Disp32(m);
                return;
            }
        }
        bool sib = m.Index != R.None || (m.Base & 7) == R.Rsp;
        int mod = m.HasReloc ? 2 : m.Disp == 0 && (m.Base & 7) != R.Rbp ? 0 : m.Disp is >= -128 and <= 127 ? 1 : 2;
        Byte(mod << 6 | reg << 3 | (sib ? 4 : m.Base & 7));
        if (sib) Byte((m.Index == R.None ? 4 << 3 : Log(m.Scale) << 6 | (m.Index & 7) << 3) | m.Base & 7);
        if (mod == 1) Byte((int)m.Disp);
        else if (mod == 2) Disp32(m);
    }

    private void Disp32(in MemRef m)
    {
        if (m.HasReloc) Relocs.Add(new CodeReloc { At = Pos, Kind = m.Kind, Sym = m.Sym, Addend = m.Disp });
        Int32(m.HasReloc ? 0 : checked((int)m.Disp));
    }

    private static int Log(int s) => s switch { 1 => 0, 2 => 1, 4 => 2, _ => 3 };

    private void Rex(bool w, int reg, int index, int b, bool force = false)
    {
        int r = (w ? 8 : 0) | (reg >= 8 ? 4 : 0) | (index >= 8 ? 2 : 0) | (b >= 8 ? 1 : 0);
        if (r != 0 || force) Byte(0x40 | r);
    }

    /// <summary>op reg, r/m with an opcode of one byte, or of two after 0F, or three after 0F 38 (as 0x0F38xx).</summary>
    public void RR(int op, int reg, int rm, bool w, bool byteReg = false, int prefix = 0)
    {
        if (prefix != 0) Byte(prefix);
        Rex(w, reg, 0, rm, byteReg && (rm is >= 4 and < 8 || reg is >= 4 and < 8));
        Opcode(op);
        Byte(0xC0 | (reg & 7) << 3 | rm & 7);
    }

    public void RM(int op, int reg, in MemRef m, bool w, bool byteReg = false, int prefix = 0, int immBytes = 0)
    {
        if (m.Tls) Byte(Target.Current.Os == Os.Windows ? 0x65 : 0x64);
        if (prefix != 0) Byte(prefix);
        Rex(w, reg, m.Index, m.Base, byteReg && reg is >= 4 and < 8);
        Opcode(op);
        ModMem(reg, m, immBytes);
    }

    private void Opcode(int op)
    {
        if (op > 0xFFFF) Byte(op >> 16);
        if (op > 0xFF) Byte(op >> 8);
        Byte(op);
    }

    public void MovRR(int d, int s, bool w = true) { if (d != s || !w) RR(0x8B, d, s, w); }

    public void MovRI(int d, long v)
    {
        if (v == 0) { RR(0x33, d, d, false); return; }
        MovRIKeepFlags(d, v);
    }

    public void MovRIKeepFlags(int d, long v)
    {
        if (v is >= 0 and <= uint.MaxValue) { Rex(false, 0, 0, d); Byte(0xB8 | d & 7); Int32((int)(uint)v); }
        else if (v is >= int.MinValue and < 0) { Rex(true, 0, 0, d); Byte(0xC7); Byte(0xC0 | d & 7); Int32((int)v); }
        else { Rex(true, 0, 0, d); Byte(0xB8 | d & 7); Int64(v); }
    }

    /// <summary>mov r32, imm32 with a relocation: every address is below 2 GB.</summary>
    public void MovRAddr(int d, RelocKind kind, Front.Var? v, Front.Func? f, long addend)
    {
        Rex(false, 0, 0, d);
        Byte(0xB8 | d & 7);
        Relocs.Add(new CodeReloc { At = Pos, Kind = kind, Sym = v, Fn = f, Addend = addend });
        Int32(0);
    }

    /// <summary>add, or, adc, sbb, and, sub, xor, cmp: by number.</summary>
    public void AluRR(int n, int d, int s, bool w) => RR(n << 3 | 3, d, s, w);
    public void AluRM(int n, int d, in MemRef m, bool w) => RM(n << 3 | 3, d, m, w);

    public void AluRI(int n, int d, int imm, bool w)
    {
        bool small = imm is >= -128 and <= 127;
        RR(small ? 0x83 : 0x81, n, d, w);
        if (small) Byte(imm); else Int32(imm);
    }

    public void AluMI(int n, in MemRef m, int imm, bool w)
    {
        bool small = imm is >= -128 and <= 127;
        RM(small ? 0x83 : 0x81, n, m, w, immBytes: small ? 1 : 4);
        if (small) Byte(imm); else Int32(imm);
    }

    /// <summary>rol 0, ror 1, shl 4, shr 5, sar 7.</summary>
    public void ShiftI(int n, int d, int count, bool w) { RR(0xC1, n, d, w); Byte(count); }

    public void Lea(int d, in MemRef m) => RM(0x8D, d, m, true);
    public void Lea32(int d, in MemRef m) => RM(0x8D, d, m, false);

    // ---- VEX ----

    /// <summary>pp: 0 none, 1 66, 2 F3, 3 F2. map: 1 0F, 2 0F38, 3 0F3A.</summary>
    private void VexPrefix(int map, int pp, bool w, bool l, int reg, int vvvv, int index, int b)
    {
        int v = (~vvvv & 15) << 3 | (l ? 4 : 0) | pp;
        if (map == 1 && !w && index < 8 && b < 8) { Byte(0xC5); Byte((reg >= 8 ? 0 : 0x80) | v); return; }
        Byte(0xC4);
        Byte((reg >= 8 ? 0 : 0x80) | (index >= 8 ? 0 : 0x40) | (b >= 8 ? 0 : 0x20) | map);
        Byte((w ? 0x80 : 0) | v);
    }

    public void VexRR(int map, int pp, int op, int reg, int vvvv, int rm, bool w = false, bool l = false)
    {
        VexPrefix(map, pp, w, l, reg, vvvv, 0, rm);
        Byte(op);
        Byte(0xC0 | (reg & 7) << 3 | rm & 7);
    }

    public void VexRM(int map, int pp, int op, int reg, int vvvv, in MemRef m, bool w = false, bool l = false)
    {
        if (m.Tls) Byte(0x64);
        VexPrefix(map, pp, w, l, reg, vvvv, m.Index, m.Base);
        Byte(op);
        ModMem(reg, m);
    }

    // ---- control ----

    public void Push(int r) { Rex(false, 0, 0, r); Byte(0x50 | r & 7); }
    public void Pop(int r) { Rex(false, 0, 0, r); Byte(0x58 | r & 7); }

    public void Call(Front.Func f)
    {
        Byte(0xE8);
        Relocs.Add(new CodeReloc { At = Pos, Kind = RelocKind.Call, Fn = f });
        Int32(0);
    }

    /// <summary>To another function, which returns to the caller of this one.</summary>
    public void Jump(Front.Func f)
    {
        Byte(0xE9);
        Relocs.Add(new CodeReloc { At = Pos, Kind = RelocKind.Call, Fn = f });
        Int32(0);
    }

    public void JumpR(int r) { Rex(false, 0, 0, r); Byte(0xFF); Byte(0xE0 | r & 7); }

    public void CallR(int r) { Rex(false, 0, 0, r); Byte(0xFF); Byte(0xD0 | r & 7); }
}
