using System.Buffers.Binary;
using System.Numerics;
using Ftlc.Front;

namespace Ftlc.Backend;

/// <summary>ARM64 instruction words (ARMv8.1: LSE atomics). <c>w</c>: 64-bit registers. Register 31 is sp or zero, as the
/// instruction has it.</summary>
public static class A64
{
    public const int Sp = 31, Zr = 31, Fp = 29, Lr = 30;
    public const int Eq = 0, Ne = 1, Hs = 2, Lo = 3, Mi = 4, Pl = 5, Hi = 8, Ls = 9, Ge = 10, Lt = 11, Gt = 12, Le = 13;
    /// <summary>Of an index register: extended from 32 bits, or whole.</summary>
    public const int Uxtw = 2, Lsl = 3, Sxtw = 6;

    private static uint W(bool w) => w ? 1u << 31 : 0;
    private static uint D(int r) => (uint)r;
    private static uint N(int r) => (uint)r << 5;
    private static uint M(int r) => (uint)r << 16;
    private static uint A(int r) => (uint)r << 10;

    public static bool FitsAdd(long v) => v is >= 0 and <= 4095 || (v & 0xFFF) == 0 && v is >= 0 and <= 0xFFF000;

    /// <summary>add or sub (sub), setting the flags or not, of an immediate that <see cref="FitsAdd"/>.</summary>
    public static uint AddI(bool w, int d, int n, long v, bool sub = false, bool flags = false) =>
        0x11000000 | W(w) | (sub ? 1u << 30 : 0) | (flags ? 1u << 29 : 0) | (v > 4095 ? 1u << 22 | (uint)(v >> 12) << 10 : (uint)v << 10) | N(n) | D(d);

    /// <summary>shift: 0 lsl, 1 lsr, 2 asr.</summary>
    public static uint AddR(bool w, int d, int n, int m, bool sub = false, bool flags = false, int shift = 0, int by = 0) =>
        0x0B000000 | W(w) | (sub ? 1u << 30 : 0) | (flags ? 1u << 29 : 0) | (uint)shift << 22 | M(m) | (uint)by << 10 | N(n) | D(d);

    public static uint AddX(bool w, int d, int n, int m, int option, int by = 0, bool sub = false, bool flags = false) =>
        0x0B200000 | W(w) | (sub ? 1u << 30 : 0) | (flags ? 1u << 29 : 0) | M(m) | (uint)option << 13 | (uint)by << 10 | N(n) | D(d);

    public enum Logic : byte { And, Orr, Eor, Ands }

    public static uint LogR(Logic op, bool w, int d, int n, int m, int shift = 0, int by = 0, bool invert = false) =>
        0x0A000000 | W(w) | (uint)op << 29 | (uint)shift << 22 | (invert ? 1u << 21 : 0) | M(m) | (uint)by << 10 | N(n) | D(d);

    public static uint LogI(Logic op, bool w, int d, int n, int bits) => 0x12000000 | W(w) | (uint)op << 29 | (uint)bits << 10 | N(n) | D(d);

    /// <summary>N:immr:imms of a logical immediate; -1: it is none.</summary>
    public static int Bitmask(ulong v, bool w)
    {
        if (!w) v = (uint)v | v << 32;
        if (v == 0 || v == ulong.MaxValue) return -1;
        int size = 64;
        while (size > 2 && ((v ^ v >> size / 2) & (1UL << size / 2) - 1) == 0) size /= 2;
        ulong mask = size == 64 ? ulong.MaxValue : (1UL << size) - 1;
        v &= mask;
        // Turn it so that the ones are at the bottom.
        int turn = (v & 1) == 0 ? BitOperations.TrailingZeroCount(v) : size - (BitOperations.LeadingZeroCount(~(v << 64 - size)));
        turn %= size;
        ulong low = ((v >> turn) | (turn == 0 ? 0 : v << size - turn)) & mask;
        if ((low & low + 1) != 0) return -1;
        int ones = BitOperations.PopCount(low), immr = (size - turn) % size;
        return (size == 64 ? 1 << 12 : 0) | immr << 6 | (-(size * 2) & 0x3F) | ones - 1;
    }

    public static uint MovR(bool w, int d, int m) => LogR(Logic.Orr, w, d, Zr, m);
    public static uint MovSp(int d, int n) => AddI(true, d, n, 0);
    public static uint Movz(bool w, int d, int v, int at = 0) => 0x52800000 | W(w) | (uint)at << 21 | (uint)(v & 0xFFFF) << 5 | D(d);
    public static uint Movn(bool w, int d, int v, int at = 0) => 0x12800000 | W(w) | (uint)at << 21 | (uint)(v & 0xFFFF) << 5 | D(d);
    public static uint Movk(bool w, int d, int v, int at) => 0x72800000 | W(w) | (uint)at << 21 | (uint)(v & 0xFFFF) << 5 | D(d);

    public static uint Madd(bool w, int d, int n, int m, int a, bool sub = false) => 0x1B000000 | W(w) | M(m) | (sub ? 1u << 15 : 0) | A(a) | N(n) | D(d);
    public static uint MulHigh(int d, int n, int m, bool signed) => 0x9B407C00 | (signed ? 0 : 1u << 23) | M(m) | N(n) | D(d);
    /// <summary>A 64-bit product of 32-bit registers.</summary>
    public static uint MulWide(int d, int n, int m, bool signed) => 0x9B207C00 | (signed ? 0 : 1u << 23) | M(m) | N(n) | D(d);
    public static uint Div(bool w, int d, int n, int m, bool signed) => 0x1AC00800 | W(w) | (signed ? 1u << 10 : 0) | M(m) | N(n) | D(d);
    /// <summary>0 lsl, 1 lsr, 2 asr, 3 ror.</summary>
    public static uint ShiftR(int kind, bool w, int d, int n, int m) => 0x1AC02000 | W(w) | M(m) | (uint)kind << 10 | N(n) | D(d);

    private static uint Bfm(uint op, bool w, int d, int n, int r, int s) => op | W(w) | (w ? 1u << 22 : 0) | (uint)r << 16 | (uint)s << 10 | N(n) | D(d);
    public static uint Sbfm(bool w, int d, int n, int r, int s) => Bfm(0x13000000, w, d, n, r, s);
    public static uint Ubfm(bool w, int d, int n, int r, int s) => Bfm(0x53000000, w, d, n, r, s);
    public static uint Bfi(bool w, int d, int n, int r, int s) => Bfm(0x33000000, w, d, n, r, s);
    public static uint ShiftI(int kind, bool w, int d, int n, int by)
    {
        int top = w ? 63 : 31;
        return kind switch
        {
            0 => Ubfm(w, d, n, (top + 1 - by) & top, top - by), 1 => Ubfm(w, d, n, by, top), 2 => Sbfm(w, d, n, by, top),
            _ => Extr(w, d, n, n, by),
        };
    }
    public static uint Extr(bool w, int d, int n, int m, int lsb) => 0x13800000 | W(w) | (w ? 1u << 22 : 0) | M(m) | (uint)lsb << 10 | N(n) | D(d);

    /// <summary>csel; inc: csinc; inv: csinv; both: csneg.</summary>
    public static uint Csel(bool w, int d, int n, int m, int cc, bool inc = false, bool inv = false) =>
        0x1A800000 | W(w) | (inv ? 1u << 30 : 0) | M(m) | (uint)cc << 12 | (inc ? 1u << 10 : 0) | N(n) | D(d);
    public static uint Cset(int d, int cc) => Csel(false, d, Zr, Zr, cc ^ 1, inc: true);
    /// <summary>Compares if cc holds, else sets the flags to nzcv; imm: m is 0 to 31.</summary>
    public static uint Ccmp(bool w, int n, int m, int nzcv, int cc, bool imm) => 0x7A400000 | W(w) | M(m) | (uint)cc << 12 | (imm ? 1u << 11 : 0) | N(n) | (uint)nzcv;

    /// <summary>0 rbit, 2 rev (32 bits), 3 rev (64 bits), 4 clz.</summary>
    public static uint Bits(int op, bool w, int d, int n) => 0x5AC00000 | W(w) | (uint)op << 10 | N(n) | D(d);

    // Jumps, with no distance yet.
    public const uint Jump = 0x14000000, CallWord = 0x94000000, Ret = 0xD65F03C0, Svc = 0xD4000001, Nop = 0xD503201F, DmbIsh = 0xD5033BBF,
        Yield = 0xD503203F, Udf = 0xD4200000;       // Udf is brk #0
    public static uint JumpIf(int cc) => 0x54000000 | (uint)cc;
    public static uint Cbz(bool w, int r, bool nz) => 0x34000000 | W(w) | (nz ? 1u << 24 : 0) | D(r);
    public static uint Tbz(int r, int bit, bool nz) => 0x36000000 | (uint)(bit >> 5) << 31 | (uint)(bit & 31) << 19 | (nz ? 1u << 24 : 0) | D(r);
    public static uint JumpR(int r, bool call = false) => 0xD61F0000 | (call ? 1u << 21 : 0) | N(r);

    /// <summary>The word with its distance in, in bytes; false: out of reach. Handles jumps, adr and literal loads.</summary>
    public static bool Aim(ref uint word, long off)
    {
        if ((word & 0x7C000000) == 0x14000000)
        {
            if (off is < -(1L << 27) or >= 1L << 27) return false;
            word = word & ~0x3FFFFFFu | (uint)(off >> 2) & 0x3FFFFFF;
        }
        else if ((word & 0x7E000000) == 0x36000000)
        {
            if (off is < -(1L << 15) or >= 1L << 15) return false;
            word = word & ~(0x3FFFu << 5) | ((uint)(off >> 2) & 0x3FFF) << 5;
        }
        else if (off is < -(1L << 20) or >= 1L << 20) return false;
        else if ((word & 0x9F000000) == 0x10000000) word = word & ~(3u << 29 | 0x7FFFFu << 5) | ((uint)off & 3) << 29 | ((uint)(off >> 2) & 0x7FFFF) << 5;
        else word = word & ~(0x7FFFFu << 5) | ((uint)(off >> 2) & 0x7FFFF) << 5;
        return true;
    }

    public static uint Adr(int d) => 0x10000000 | D(d);
    public static uint Adrp(int d) => 0x90000000 | D(d);

    // ---- memory: size is the logarithm of the bytes; opc 0 stores, 1 loads, 2 and 3 load with sign to 64 and 32 bits ----

    /// <summary>An offset in units of 1 &lt;&lt; scale. One that does not fit would be another address: a bug of the caller.</summary>
    private static long Field(long off, int scale, long min, long max)
    {
        long v = off >> scale;
        if (v < min || v > max || v << scale != off) throw new InvalidOperationException($"ARM64: offset {off} has no encoding (scale {scale})");
        return v;
    }

    private static uint Ls1(int size, int opc, bool v) => size == 4 ? 0x04000000 | (uint)(opc | 2) << 22 : (uint)size << 30 | (v ? 0x04000000u : 0) | (uint)opc << 22;
    public static uint Mem(int size, int opc, bool v, int t, int n, long off) => 0x39000000 | Ls1(size, opc, v) | (uint)Field(off, size, 0, 4095) << 10 | N(n) | D(t);
    public static uint MemS(int size, int opc, bool v, int t, int n, int off) => 0x38000000 | Ls1(size, opc, v) | ((uint)Field(off, 0, -256, 255) & 0x1FF) << 12 | N(n) | D(t);
    public static uint MemX(int size, int opc, bool v, int t, int n, int m, int option = Lsl, bool scaled = false) =>
        0x38200800 | Ls1(size, opc, v) | M(m) | (uint)option << 13 | (scaled ? 1u << 12 : 0) | N(n) | D(t);

    /// <summary>ldp and stp; size 2, 3, or 4 (of vector registers). mode: 1 after, 2 plain, 3 before.</summary>
    public static uint Pair(bool load, bool v, int size, int t1, int t2, int n, int off, int mode = 2) =>
        (v ? (uint)(size - 2) << 30 | 0x04000000 : size == 3 ? 1u << 31 : 0) | 0x28000000 | (uint)mode << 23 | (load ? 1u << 22 : 0)
        | ((uint)Field(off, size, -64, 63) & 0x7F) << 15 | A(t2) | N(n) | D(t1);

    public static uint Literal(int size, bool v, int t) => 0x18000000 | (uint)(size - 2) << 30 | (v ? 0x04000000u : 0) | D(t);

    public static uint Ldar(int size, int t, int n) => 0x08DFFC00 | (uint)size << 30 | N(n) | D(t);
    public static uint Stlr(int size, int t, int n) => 0x089FFC00 | (uint)size << 30 | N(n) | D(t);
    public static uint Ldaxr(int size, int t, int n) => 0x085FFC00 | (uint)size << 30 | N(n) | D(t);
    public static uint Stlxr(int size, int s, int t, int n) => 0x0800FC00 | (uint)size << 30 | M(s) | N(n) | D(t);
    public static uint Casal(int size, int s, int t, int n) => 0x08E0FC00 | (uint)size << 30 | M(s) | N(n) | D(t);
    public static uint Caspal(int s, int t, int n) => 0x4860FC00 | M(s) | N(n) | D(t);
    /// <summary>0 add, 1 clear, 2 exclusive or, 3 set, 8 swap; with acquire and release.</summary>
    public static uint LdOp(int op, int size, int s, int t, int n) => 0x38E00000 | (uint)size << 30 | M(s) | (uint)op << 12 | N(n) | D(t);

    // ---- system registers ----

    public const uint Tpidr = 0xD53BD040, TpidrRo = 0xD53BD060, SetTpidr = 0xD51BD040, Fpcr = 0xD53B4400, SetFpcr = 0xD51B4400, Fpsr = 0xD53B4420, SetFpsr = 0xD51B4420;

    // ---- floating point; d: double ----

    private static uint T(bool d) => d ? 1u << 22 : 0;
    /// <summary>0 mul, 1 div, 2 add, 3 sub.</summary>
    public static uint FOp(int op, bool d, int rd, int n, int m) => 0x1E200800 | T(d) | M(m) | (uint)op << 12 | N(n) | D(rd);
    /// <summary>0 mov, 1 abs, 2 neg, 3 sqrt, 8 to nearest, 9 up, 10 down, 11 to zero, 14 current mode exact, 15 current mode.</summary>
    public static uint F1(int op, bool d, int rd, int n) => 0x1E204000 | T(d) | (uint)op << 15 | N(n) | D(rd);
    public static uint FcvtDS(int rd, int n) => 0x1E22C000 | N(n) | D(rd);
    public static uint FcvtSD(int rd, int n) => 0x1E624000 | N(n) | D(rd);
    public static uint Fcmp(bool d, int n, int m) => 0x1E202000 | T(d) | M(m) | N(n);
    public static uint FcmpZero(bool d, int n) => 0x1E202008 | T(d) | N(n);
    public static uint Fcsel(bool d, int rd, int n, int m, int cc) => 0x1E200C00 | T(d) | M(m) | (uint)cc << 12 | N(n) | D(rd);
    /// <summary>n * m + a; sub: a - n * m; neg: the result negated.</summary>
    public static uint Fmadd(bool d, int rd, int n, int m, int a, bool sub = false, bool neg = false) =>
        0x1F000000 | T(d) | (neg ? 1u << 21 : 0) | M(m) | (sub ? 1u << 15 : 0) | A(a) | N(n) | D(rd);
    public static uint ToFloat(bool w, bool d, int rd, int n, bool signed) => 0x1E220000 | W(w) | T(d) | (signed ? 0 : 1u << 16) | N(n) | D(rd);
    public static uint ToInt(bool w, bool d, int rd, int n, bool signed) => 0x1E380000 | W(w) | T(d) | (signed ? 0 : 1u << 16) | N(n) | D(rd);
    public static uint FromBits(bool d, int rd, int n) => 0x1E270000 | W(d) | T(d) | N(n) | D(rd);
    public static uint ToBits(bool d, int rd, int n) => 0x1E260000 | W(d) | T(d) | N(n) | D(rd);

    /// <summary>The 8 bits of fmov's immediate; -1: the constant has none.</summary>
    public static int Imm8(long bits, bool d)
    {
        if (!d)
        {
            uint s = (uint)bits;
            uint e = s >> 25 & 0x3F;
            if ((s & 0x7FFFF) != 0 || e is not (0x20 or 0x1F)) return -1;
            return (int)(s >> 31 << 7 | (e == 0x1F ? 1u : 0) << 6 | s >> 19 & 0x3F);
        }
        ulong v = (ulong)bits;
        ulong x = v >> 54 & 0x1FF;
        if ((v & 0xFFFFFFFFFFFF) != 0 || x is not (0x100 or 0xFF)) return -1;
        return (int)(v >> 63 << 7 | (x == 0xFF ? 1u : 0) << 6 | v >> 48 & 0x3F);
    }
    public static uint FmovI(bool d, int rd, int imm8) => 0x1E201000 | T(d) | (uint)imm8 << 13 | D(rd);

    // ---- vectors: q: 16 bytes; size: the logarithm of an element's bytes ----

    private static uint Q(bool q) => q ? 1u << 30 : 0;
    public static uint VZero(int d) => 0x6F00E400 | D(d);
    public static uint VMov(int d, int n) => 0x4EA01C00 | M(n) | N(n) | D(d);
    public static uint VDup(int size, int d, int n) => 0x4E000C00 | 1u << 16 + size | N(n) | D(d);
    public static uint VCnt(int d, int n) => 0x0E205800 | N(n) | D(d);
    public static uint VAddv(int d, int n) => 0x0E31B800 | N(n) | D(d);
    /// <summary>The bits of n where d has ones, of m elsewhere.</summary>
    public static uint VBsl(int d, int n, int m) => 0x2E601C00 | M(m) | N(n) | D(d);
}

/// <summary>A buffer of instruction words, and what the linker has to fill in.</summary>
public sealed class A64Assembler
{
    public uint[] Code = new uint[512];
    public int Count;
    public readonly List<CodeReloc> Relocs = [];

    public int Pos => 4 * Count;
    public void Reset() { Count = 0; Relocs.Clear(); }

    public void Put(uint word)
    {
        if (Count == Code.Length) Array.Resize(ref Code, 2 * Count);
        Code[Count++] = word;
    }

    public void Put(ReadOnlySpan<uint> words) { foreach (uint w in words) Put(w); }

    public void Reloc(uint word, RelocKind kind, Func? fn, Var? sym, long addend = 0)
    {
        Relocs.Add(new CodeReloc { At = Pos, Kind = kind, Fn = fn, Sym = sym, Addend = addend });
        Put(word);
    }

    public void Call(Func f) => Reloc(A64.CallWord, RelocKind.Branch26, f, null);

    /// <summary>The address of a variable or function. Any distance to 4 GB.</summary>
    public void Address(int d, Func? fn, Var? sym, long addend)
    {
        Reloc(A64.Adrp(d), RelocKind.Page, fn, sym, addend);
        Reloc(A64.AddI(true, d, d, 0), RelocKind.Low, fn, sym, addend);
    }

    /// <summary>How many instructions <see cref="Mov"/> takes.</summary>
    public static int MovLength(long v, bool w)
    {
        if (!w) v = (uint)v;
        int zeros = 0, ones = 0, n = w ? 4 : 2;
        for (int k = 0; k < n; k++)
        {
            int part = (int)(v >> 16 * k) & 0xFFFF;
            if (part == 0) zeros++;
            if (part == 0xFFFF) ones++;
        }
        int moves = Math.Max(1, n - Math.Max(zeros, ones));
        return moves > 1 && A64.Bitmask((ulong)v, w) >= 0 ? 1 : moves;
    }

    /// <summary>A constant; the flags stay.</summary>
    public void Mov(bool w, int d, long v)
    {
        if (!w) v = (uint)v;
        int zeros = 0, ones = 0, n = w ? 4 : 2;
        for (int k = 0; k < n; k++)
        {
            int part = (int)(v >> 16 * k) & 0xFFFF;
            if (part == 0) zeros++;
            if (part == 0xFFFF) ones++;
        }
        if (n - Math.Max(zeros, ones) > 1 && A64.Bitmask((ulong)v, w) is >= 0 and var bits) { Put(A64.LogI(A64.Logic.Orr, w, d, A64.Zr, bits)); return; }
        bool not = ones > zeros;
        int skip = not ? 0xFFFF : 0;
        bool first = true;
        for (int k = 0; k < n; k++)
        {
            int part = (int)(v >> 16 * k) & 0xFFFF;
            if (part == skip) continue;
            Put(!first ? A64.Movk(w, d, part, k) : not ? A64.Movn(w, d, ~part, k) : A64.Movz(w, d, part, k));
            first = false;
        }
        if (first) Put(not ? A64.Movn(w, d, 0) : A64.Movz(w, d, 0));
    }

    public byte[] Bytes()
    {
        var b = new byte[4 * Count];
        for (int k = 0; k < Count; k++) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4 * k), Code[k]);
        return b;
    }
}
