using System.Runtime.Intrinsics.X86;
using Ftlc.Support;

namespace Ftlc;

/// <summary>The x86-64 processor that a program is compiled for: -march=, -mavx2 and the like. One per process, as
/// <see cref="Target"/>. The default is Haswell, and code is made of its instructions throughout: a processor without them
/// is an error. What newer ones add is there for intrinsics; AVX-512 is left out, macros included.</summary>
public static class Isa
{
    public const long Haswell = 0xa68ffff;
    // AVX2, FMA, F16C, BMI, BMI2, LZCNT and what these need.
    private const long Needed = 0x3fff & ~(1L << 5), Avx512 = 0xFL << 42, Vector = 0xD00000780;

    private static long s_base = Haswell, s_on, s_off;
    private static readonly SortedSet<string> s_extra = new(StringComparer.Ordinal);

    public static long Bits => (s_base & ~s_off | s_on) & ~Avx512;
    public static bool Has(int bit) => (Bits >> bit & 1) != 0;

    /// <summary>Whether this is an option about the processor; it then counts.</summary>
    public static bool Apply(string option)
    {
        bool x64 = Target.Current.Arch == Arch.X64;
        if (option.StartsWith("-mtune=", StringComparison.Ordinal)) return true;
        if (option.StartsWith("-march=", StringComparison.Ordinal))
        {
            if (!x64) return true;
            string cpu = option[7..];
            if (cpu == "native") s_base = Native();
            else if (Find(Processors, cpu) is { } p) s_base = Convert.ToInt64(p[1], 16);
            else return false;
            return true;
        }
        if (!x64 || !option.StartsWith("-m", StringComparison.Ordinal)) return false;
        bool no = option.StartsWith("-mno-", StringComparison.Ordinal);
        string name = option[(no ? 5 : 2)..];
        if (Find(Flags, name) is { } f)
        {
            long bits = Convert.ToInt64(f[no ? 2 : 1], 16);
            if (no) (s_on, s_off) = (s_on & ~bits, s_off | bits);
            else (s_on, s_off) = (s_on | bits, s_off & ~bits);
            return true;
        }
        if (Find(Extra, name) is not { } x) return false;
        foreach (string macro in x.AsSpan(1))
            if (no) s_extra.Remove(macro); else s_extra.Add(macro);
        return true;
    }

    /// <summary>An error if code for this processor cannot be made.</summary>
    public static void Check()
    {
        if (Target.Current.Arch == Arch.X64 && (Bits & Needed) != Needed)
            throw new CompileError("error: FTLC does not support x86-64 processors without AVX2, FMA, BMI2 and LZCNT yet (C# port)");
    }

    /// <summary>The macros that this processor has and Haswell does not, or the other way round.</summary>
    public static IEnumerable<(string Name, bool Defined)> Macros()
    {
        long bits = Bits;
        for (int k = 0; k < s_macros.Length; k++)
            if (((bits ^ Haswell) >> k & 1) != 0) yield return (s_macros[k], (bits >> k & 1) != 0);
        foreach (string x in s_extra) yield return (x, true);
    }

    private static string[]? Find(string table, string name)
    {
        for (int at = 0; (at = table.IndexOf(name, at, StringComparison.Ordinal)) >= 0; at++)
        {
            int end = at + name.Length;
            if (at > 0 && table[at - 1] is not ('\n' or ',') || end < table.Length && table[end] is not (' ' or ',' or '\n')) continue;
            int stop = table.AsSpan(end).IndexOfAny(',', '\n');
            return table[at..(stop < 0 ? table.Length : end + stop)].Split(' ');
        }
        return null;
    }

    /// <summary>The processor this runs on.</summary>
    private static long Native()
    {
        if (!X86Base.IsSupported) return Haswell;
        int max = X86Base.CpuId(0, 0).Eax;
        uint maxExt = (uint)X86Base.CpuId(unchecked((int)0x80000000), 0).Eax;
        (int Eax, int Ebx, int Ecx, int Edx) l1 = X86Base.CpuId(1, 0), l7 = max >= 7 ? X86Base.CpuId(7, 0) : default, l71 = max >= 7 ? X86Base.CpuId(7, 1) : default,
            ld = max >= 13 ? X86Base.CpuId(13, 1) : default, e1 = maxExt >= 0x80000001 ? X86Base.CpuId(unchecked((int)0x80000001), 0) : default;
        ReadOnlySpan<int> words = [l1.Edx, l1.Ecx, l7.Ebx, e1.Ecx, l7.Ecx, l7.Edx, e1.Edx, 0, ld.Eax, l71.Eax];
        // (extension, word, bit): cpuid's.
        ReadOnlySpan<byte> where =
        [
            0, 0, 26,  1, 1, 0,  15, 1, 1,  2, 1, 9,  3, 1, 19,  4, 1, 20,  5, 1, 20,  14, 1, 22,  6, 1, 23,
            16, 1, 25,  21, 1, 26,  19, 1, 30,  25, 2, 0,  11, 2, 3,  12, 2, 8,  20, 2, 18,  18, 2, 19,  28, 2, 23,
            29, 2, 24,  17, 2, 29,  37, 4, 3,  41, 4, 5,  33, 4, 8,  36, 4, 22,  38, 4, 27,  39, 4, 28,  40, 5, 14,
            22, 8, 0,  23, 8, 1,  24, 8, 3,  27, 3, 0,  13, 3, 5,  31, 3, 5,  30, 3, 6,  26, 3, 8,  7, 1, 28,
            9, 1, 12,  10, 1, 29,  8, 2, 5,  34, 4, 9,  32, 4, 10,  35, 9, 4
        ];
        long isa = 0;
        for (int k = 0; k < where.Length; k += 3)
            if ((words[where[k + 1]] >> where[k + 2] & 1) != 0) isa |= 1L << where[k];
        // The system keeps the registers of AVX, or it is not there.
        return Avx.IsSupported ? isa : isa & ~Vector;
    }

    // name, bits to set, bits that go with -mno-name
    private const string Flags = """
        sse2 1 3c0d400007bf,sse3 3 3c0d400007be,ssse3 7 3c0d000007bc,sse4.1 f 3c0d000007b8,sse4.2 7f 3c0d000007b0
        crc32 21 20,popcnt 41 40,avx 2000ff 3c0d00000780,avx2 2001ff 3c0800000100,fma 2002ff 200,f16c 2004ff 400
        bmi 801 800,bmi2 1001 1000,lzcnt 2001 2000,movbe 4001 4000,pclmul 8001 100008000,aes 10001 10000
        sha 20001 20000,adx 40001 40000,rdrnd 80001 80000,rdseed 100001 100000,xsave 200001 3c0901e00780
        xsaveopt 600001 400000,xsavec a00001 800000,xsaves 1200001 1000000,fsgsbase 2000001 2000000
        prfchw 4000001 4000000,sahf 8000001 8000000,clflushopt 10000001 10000000,clwb 20000001 20000000
        sse4a 40000003 40000000,abm 80002041 80000000,vpclmulqdq 1002080ff 100000000,gfni 200000001 200000000
        vaes 4002000ff 400000000,avxvnni 8002001ff 800000000,rdpid 1000000001 1000000000,pku 2000000001 2000000000
        movdiri 4000000001 4000000000,movdir64b 8000000001 8000000000,serialize 10000000001 10000000000
        waitpkg 20000000001 20000000000,avx512f 400002001ff 3c0000000000,avx512vbmi c00002001ff 80000000000
        sse 1 3c0d400007bf,sse4 7f 3c0d000007b8,avx512bw 400002001ff 3c0000000000,avx512cd 400002001ff 340000000000
        avx512dq 400002001ff 340000000000,avx512vl 400002001ff 340000000000,avx512vbmi2 c00002001ff 80000000000
        avx512vpopcntdq c00002001ff 80000000000,avx512bitalg c00002001ff 80000000000
        avx512ifma c00002001ff 80000000000,avx512vnni 1400002001ff 100000000000,avx512bf16 2400002001ff 200000000000
        mmx 1 0,fxsr 1 0
        """;

    private const string Processors = """
        x86-64 1,x86-64-v2 800007f,x86-64-v3 8207fff,x86-64-v4 40008207fff,nocona 3,core2 8000007,nehalem 800007f
        corei7 800007f,westmere 800807f,sandybridge 86080ff,corei7-avx 86080ff,ivybridge a6884ff,core-avx-i a6884ff
        haswell a68ffff,core-avx2 a68ffff,broadwell e7cffff,skylake 1ffdffff,skylake-avx512 4203ffdffff
        cannonlake 4201fffffff,icelake-client 1c371fffffff,rocketlake 1c371fffffff,icelake-server 1c373fffffff
        cascadelake 14203ffdffff,tigerlake 1cf73fffffff,cooperlake 34203ffdffff,sapphirerapids 3fff3fffffff
        emeraldrapids 3fff3fffffff,alderlake 3ff3fffffff,raptorlake 3ff3fffffff,meteorlake 3ff3fffffff
        graniterapids 3fff3fffffff,graniterapids-d 3fff3fffffff,arrowlake 3ff3fffffff,arrowlake-s 3ff3fffffff
        lunarlake 3ff3fffffff,pantherlake 3ff3fffffff,bonnell 8004007,atom 8004007,silvermont c08c07f,slm c08c07f
        goldmont 1ffbc07f,goldmont-plus 101ffbc07f,tremont 2d23ffbc07f,gracemont 3ff3fffffff,sierraforest 3ff3fffffff
        grandridge 3ff3fffffff,clearwaterforest 3ff3fffffff,knl e7cffff,knm e7cffff,k8 1,k8-sse3 3,opteron 1
        opteron-sse3 3,athlon64 1,athlon64-sse3 3,athlon-fx 1,amdfam10 cc002043,barcelona cc002043,bdver1 cc21a0ff
        bdver2 cc21aeff,bdver3 ce61aeff,bdver4 ce69ffff,znver1 dfffffff,znver2 10ffffffff,znver3 35ffffffff
        znver4 3c37ffffffff,znver5 3cffffffffff,btver1 cc202047,btver2 cc61ecff,lujiazui 8e7df87f,yongfeng 8e7fffff
        eden-x2 8000003,nano 8000007,nano-1000 8000007,nano-2000 8000007,nano-3000 800000f,nano-x2 800000f
        eden-x4 800000f,nano-x4 800000f
        """;

    // name, macros
    private const string Extra = """
        3dnow __3dNOW__
        3dnowa __3dNOW_A__ __3dNOW__
        amx-bf16 __AMX_BF16__ __AMX_TILE__
        amx-complex __AMX_COMPLEX__ __AMX_TILE__
        amx-fp16 __AMX_FP16__ __AMX_TILE__
        amx-int8 __AMX_INT8__ __AMX_TILE__
        amx-tile __AMX_TILE__
        apxf __APX_F__
        avxifma __AVXIFMA__
        avxneconvert __AVXNECONVERT__
        avxvnniint16 __AVXVNNIINT16__
        avxvnniint8 __AVXVNNIINT8__
        cldemote __CLDEMOTE__
        clzero __CLZERO__
        cmpccxadd __CMPCCXADD__
        cx16
        enqcmd __ENQCMD__
        evex512
        fma4 __FMA4__
        hle
        hreset __HRESET__
        kl __KL__
        lwp __LWP__
        mwait
        mwaitx __MWAITX__
        pconfig __PCONFIG__
        prefetchi __PREFETCHI__
        prefetchwt1 __PREFETCHWT1__
        ptwrite __PTWRITE__
        raoint __RAOINT__
        rtm __RTM__
        sgx __SGX__
        sha512 __SHA512__
        shstk __SHSTK__
        sm3 __SM3__
        sm4 __SM4__
        tbm __TBM__
        tsxldtrk __TSXLDTRK__
        uintr __UINTR__
        usermsr __USER_MSR__
        wbnoinvd __WBNOINVD__
        widekl __KL__ __WIDEKL__
        xop __FMA4__ __XOP__
        """;

    private static readonly string[] s_macros =
    [
        "", "__SSE3__", "__SSSE3__", "__SSE4_1__", "__SSE4_2__", "__CRC32__", "__POPCNT__", "__AVX__", "__AVX2__",
        "__FMA__", "__F16C__", "__BMI__", "__BMI2__", "__LZCNT__", "__MOVBE__", "__PCLMUL__", "__AES__", "__SHA__",
        "__ADX__", "__RDRND__", "__RDSEED__", "__XSAVE__", "__XSAVEOPT__", "__XSAVEC__", "__XSAVES__", "__FSGSBASE__",
        "__PRFCHW__", "__LAHF_SAHF__", "__CLFLUSHOPT__", "__CLWB__", "__SSE4A__", "__ABM__", "__VPCLMULQDQ__",
        "__GFNI__", "__VAES__", "__AVXVNNI__", "__RDPID__", "__PKU__", "__MOVDIRI__", "__MOVDIR64B__", "__SERIALIZE__",
        "__WAITPKG__"
    ];
}
