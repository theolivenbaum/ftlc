namespace Ftlc.IR;

/// <summary>The bits of a VX86 instruction's encoding, as src/ir/x86_vops.h and the prelude's __FTL_ macros have them: the opcode in
/// the low byte, then map (0F, 0F38, 0F3A), prefix (66, F2, F3, none) and what follows.</summary>
public static class X86Vector
{
    public const long HasImm = 1 << 12, Group = 1 << 13, Unary = 1 << 14, L256 = 1 << 15, W = 1 << 28, D256 = 1 << 29, X256 = 1L << 30, Y256 = 1L << 31,
        Reversed = 1L << 32, Is4 = 1L << 34, Xmm0 = 1L << 35, SseOnly = 1L << 36, Evex = 1L << 37, KDest = 1L << 44, KSource = 1L << 45, DestSource = 1L << 46,
        Avx512 = Evex | KDest | KSource | 1L << 38 | 1L << 39 | 1L << 40 | 1L << 41 | 1L << 42 | 1L << 43;

    public static int Map(long e) => (int)(e >> 8 & 3) + 1;
    /// <summary>In VEX numbers: 0 none, 1 66, 2 F3, 3 F2.</summary>
    public static int Prefix(long e) => (int)(e >> 10 & 3) switch { 0 => 1, 1 => 3, 2 => 2, _ => 0 };
    public static int ImmOf(long e) => (int)(e >> 16 & 255);
    public static int GroupOf(long e) => (int)(e >> 24 & 7);

    /// <summary>insertps chooses an element of its second operand only when that is a register; from memory it reads one float.</summary>
    public static bool PicksFromRegister(long e) => Map(e) == 3 && (e & 255) == 0x21;
}
