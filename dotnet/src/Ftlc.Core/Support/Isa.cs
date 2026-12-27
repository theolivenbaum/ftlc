namespace Ftlc;

/// <summary>The x86-64 processor that a program is compiled for, as <see cref="X64Isa"/> read it from the options. One per
/// process, as <see cref="Target"/>. The default is Haswell, and code is made of its instructions throughout: the driver
/// refuses a processor without them. What newer ones add is there for intrinsics; AVX-512 is left out.</summary>
public static class Isa
{
    private static IsaBits s_bits = IsaBits.Haswell;

    public static long Bits => (long)(s_bits & ~(IsaBits.Avx512 | IsaBits.Avx512Icl | IsaBits.Avx512Vnni | IsaBits.Avx512Bf16));
    public static bool Has(int bit) => (Bits >> bit & 1) != 0;
    public static void Select(X64Isa processor) => s_bits = processor.Bits;
}
