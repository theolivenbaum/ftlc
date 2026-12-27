using System.Runtime.Intrinsics.X86;

namespace Ftlc;

/// <summary>The extensions of x86-64 that a program may be compiled for (src/arch/x64/isa_bits.h).</summary>
[Flags]
public enum IsaBits : ulong
{
    Sse2 = 1ul << 0, Sse3 = 1ul << 1, Ssse3 = 1ul << 2, Sse41 = 1ul << 3, Sse42 = 1ul << 4, Crc32 = 1ul << 5,
    Popcnt = 1ul << 6, Avx = 1ul << 7, Avx2 = 1ul << 8, Fma = 1ul << 9, F16c = 1ul << 10, Bmi = 1ul << 11,
    Bmi2 = 1ul << 12, Lzcnt = 1ul << 13, Movbe = 1ul << 14, Pclmul = 1ul << 15, Aes = 1ul << 16, Sha = 1ul << 17,
    Adx = 1ul << 18, Rdrnd = 1ul << 19, Rdseed = 1ul << 20, Xsave = 1ul << 21, Xsaveopt = 1ul << 22,
    Xsavec = 1ul << 23, Xsaves = 1ul << 24, Fsgsbase = 1ul << 25, Prfchw = 1ul << 26, Sahf = 1ul << 27,
    Clflushopt = 1ul << 28, Clwb = 1ul << 29, Sse4a = 1ul << 30, Abm = 1ul << 31, Vpclmulqdq = 1ul << 32,
    Gfni = 1ul << 33, Vaes = 1ul << 34, AvxVnni = 1ul << 35, Rdpid = 1ul << 36, Pku = 1ul << 37, Movdiri = 1ul << 38,
    Movdir64b = 1ul << 39, Serialize = 1ul << 40, Waitpkg = 1ul << 41, Avx512 = 1ul << 42, Avx512Icl = 1ul << 43,
    Avx512Vnni = 1ul << 44, Avx512Bf16 = 1ul << 45,
    Haswell = 0xa68ffff,
}

/// <summary>-march= and -m options, and the macros they define (src/arch/x64/isa.h). The tables are the original's.</summary>
public sealed class X64Isa
{
    private IsaBits _base = IsaBits.Haswell, _on, _off;
    private ulong _extra;

    public IsaBits Bits => (_base & ~_off) | _on;

    /// <summary>False when it is no such option.</summary>
    public bool Apply(string a)
    {
        if (a.StartsWith("-mtune=", StringComparison.Ordinal)) return true;
        if (a.StartsWith("-march=", StringComparison.Ordinal))
        {
            string m = a[7..];
            if (m == "native") { _base = Native(); return true; }
            foreach (var (name, bits) in Arches) if (name == m) { _base = (IsaBits)bits; return true; }
            return false;
        }
        if (!a.StartsWith("-m", StringComparison.Ordinal)) return false;
        bool no = a.StartsWith("-mno-", StringComparison.Ordinal);
        string n = a[(no ? 5 : 2)..];
        if (Array.Find(Flags, x => x.Name == n) is { Name: not null } f)
        {
            if (!no) { Enable((IsaBits)f.Set); return true; }
            _off |= (IsaBits)f.Unset;
            _on &= ~(IsaBits)f.Unset;
            for (int k = 0; k < Extras.Length; k++) if ((Implied(k) & (IsaBits)f.Unset) != 0) _extra &= ~(1ul << k);
            return true;
        }
        int e = Array.FindIndex(Extras, x => x.Name == n);
        if (e < 0) return false;
        if (!no) { _extra |= 1ul << e; Enable(Implied(e)); return true; }
        string[] own = Words(Extras[e].Own);
        for (int j = 0; j < Extras.Length; j++) if (j == e || Words(Extras[j].Own).Intersect(own).Any()) _extra &= ~(1ul << j);
        return true;
    }

    private void Enable(IsaBits s) { _on |= s; _off &= ~s; }

    private static string[] Words(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static IsaBits Implied(int k)
    {
        IsaBits r = 0;
        foreach (string n in Words(Extras[k].Implies)) r |= (IsaBits)Array.Find(Flags, f => f.Name == n).Set;
        return r;
    }

    /// <summary>The macros that this CPU changes, compared to the default one: NAME, or -NAME to undefine.</summary>
    public IEnumerable<string> Defines()
    {
        foreach (var (bit, names) in Macros)
            if (((Bits ^ IsaBits.Haswell) & bit) != 0)
                foreach (string n in Words(names)) yield return (Bits & bit) != 0 ? n : "-" + n;
        var seen = new HashSet<string>();
        for (int k = 0; k < Extras.Length; k++)
            if ((_extra >> k & 1) != 0) foreach (string n in Words(Extras[k].Own)) if (seen.Add(n)) yield return n;
    }

    private static IsaBits Native()
    {
        if (!X86Base.IsSupported) return IsaBits.Haswell;
        Span<int> w = stackalloc int[10];
        var (max, _, _, _) = X86Base.CpuId(0, 0);
        (_, _, w[1], w[0]) = X86Base.CpuId(1, 0);
        if (max >= 7) { (_, w[2], w[4], w[5]) = X86Base.CpuId(7, 0); (w[9], _, _, _) = X86Base.CpuId(7, 1); }
        if (max >= 13) (w[8], _, _, _) = X86Base.CpuId(13, 1);
        uint ext = (uint)X86Base.CpuId(unchecked((int)0x80000000), 0).Eax;
        if (ext >= 0x80000001) (_, _, w[3], w[6]) = X86Base.CpuId(unchecked((int)0x80000001), 0);
        if (ext >= 0x80000008) (_, w[7], _, _) = X86Base.CpuId(unchecked((int)0x80000008), 0);
        IsaBits isa = 0, gone = 0;
        foreach (var (bit, word, at) in CpuidBits)
            if ((w[word] >> at & 1) != 0) isa |= bit; else gone |= bit;
        isa &= ~gone;
        if (!Avx.IsSupported) isa &= ~(IsaBits.Avx | IsaBits.Fma | IsaBits.F16c | IsaBits.Avx2 | IsaBits.Vaes | IsaBits.Vpclmulqdq | IsaBits.AvxVnni);
        if (!Avx512F.IsSupported || (isa & IsaBits.Avx512) == 0) isa &= ~(IsaBits.Avx512 | IsaBits.Avx512Icl | IsaBits.Avx512Vnni | IsaBits.Avx512Bf16);
        return isa;
    }

    private static readonly (string Name, ulong Set, ulong Unset)[] Flags =
    [
        ("sse2", 0x1, 0x3c0d400007bf), ("sse3", 0x3, 0x3c0d400007be), ("ssse3", 0x7, 0x3c0d000007bc),
        ("sse4.1", 0xf, 0x3c0d000007b8), ("sse4.2", 0x7f, 0x3c0d000007b0), ("crc32", 0x21, 0x20),
        ("popcnt", 0x41, 0x40), ("avx", 0x2000ff, 0x3c0d00000780), ("avx2", 0x2001ff, 0x3c0800000100),
        ("fma", 0x2002ff, 0x200), ("f16c", 0x2004ff, 0x400), ("bmi", 0x801, 0x800), ("bmi2", 0x1001, 0x1000),
        ("lzcnt", 0x2001, 0x2000), ("movbe", 0x4001, 0x4000), ("pclmul", 0x8001, 0x100008000),
        ("aes", 0x10001, 0x10000), ("sha", 0x20001, 0x20000), ("adx", 0x40001, 0x40000), ("rdrnd", 0x80001, 0x80000),
        ("rdseed", 0x100001, 0x100000), ("xsave", 0x200001, 0x3c0901e00780), ("xsaveopt", 0x600001, 0x400000),
        ("xsavec", 0xa00001, 0x800000), ("xsaves", 0x1200001, 0x1000000), ("fsgsbase", 0x2000001, 0x2000000),
        ("prfchw", 0x4000001, 0x4000000), ("sahf", 0x8000001, 0x8000000), ("clflushopt", 0x10000001, 0x10000000),
        ("clwb", 0x20000001, 0x20000000), ("sse4a", 0x40000003, 0x40000000), ("abm", 0x80002041, 0x80000000),
        ("vpclmulqdq", 0x1002080ff, 0x100000000), ("gfni", 0x200000001, 0x200000000),
        ("vaes", 0x4002000ff, 0x400000000), ("avxvnni", 0x8002001ff, 0x800000000),
        ("rdpid", 0x1000000001, 0x1000000000), ("pku", 0x2000000001, 0x2000000000),
        ("movdiri", 0x4000000001, 0x4000000000), ("movdir64b", 0x8000000001, 0x8000000000),
        ("serialize", 0x10000000001, 0x10000000000), ("waitpkg", 0x20000000001, 0x20000000000),
        ("avx512f", 0x400002001ff, 0x3c0000000000), ("avx512vbmi", 0xc00002001ff, 0x80000000000),
        ("sse", 0x1, 0x3c0d400007bf), ("sse4", 0x7f, 0x3c0d000007b8), ("avx512bw", 0x400002001ff, 0x3c0000000000),
        ("avx512cd", 0x400002001ff, 0x340000000000), ("avx512dq", 0x400002001ff, 0x340000000000),
        ("avx512vl", 0x400002001ff, 0x340000000000), ("avx512vbmi2", 0xc00002001ff, 0x80000000000),
        ("avx512vpopcntdq", 0xc00002001ff, 0x80000000000), ("avx512bitalg", 0xc00002001ff, 0x80000000000),
        ("avx512ifma", 0xc00002001ff, 0x80000000000), ("avx512vnni", 0x1400002001ff, 0x100000000000),
        ("avx512bf16", 0x2400002001ff, 0x200000000000), ("mmx", 0x1, 0x0), ("fxsr", 0x1, 0x0),
    ];

    private static readonly (string Name, ulong Bits)[] Arches =
    [
        ("x86-64", 0x1), ("x86-64-v2", 0x800007f), ("x86-64-v3", 0x8207fff), ("x86-64-v4", 0x40008207fff),
        ("nocona", 0x3), ("core2", 0x8000007), ("nehalem", 0x800007f), ("corei7", 0x800007f), ("westmere", 0x800807f),
        ("sandybridge", 0x86080ff), ("corei7-avx", 0x86080ff), ("ivybridge", 0xa6884ff), ("core-avx-i", 0xa6884ff),
        ("haswell", 0xa68ffff), ("core-avx2", 0xa68ffff), ("broadwell", 0xe7cffff), ("skylake", 0x1ffdffff),
        ("skylake-avx512", 0x4203ffdffff), ("cannonlake", 0x4201fffffff), ("icelake-client", 0x1c371fffffff),
        ("rocketlake", 0x1c371fffffff), ("icelake-server", 0x1c373fffffff), ("cascadelake", 0x14203ffdffff),
        ("tigerlake", 0x1cf73fffffff), ("cooperlake", 0x34203ffdffff), ("sapphirerapids", 0x3fff3fffffff),
        ("emeraldrapids", 0x3fff3fffffff), ("alderlake", 0x3ff3fffffff), ("raptorlake", 0x3ff3fffffff),
        ("meteorlake", 0x3ff3fffffff), ("graniterapids", 0x3fff3fffffff), ("graniterapids-d", 0x3fff3fffffff),
        ("arrowlake", 0x3ff3fffffff), ("arrowlake-s", 0x3ff3fffffff), ("lunarlake", 0x3ff3fffffff),
        ("pantherlake", 0x3ff3fffffff), ("bonnell", 0x8004007), ("atom", 0x8004007), ("silvermont", 0xc08c07f),
        ("slm", 0xc08c07f), ("goldmont", 0x1ffbc07f), ("goldmont-plus", 0x101ffbc07f), ("tremont", 0x2d23ffbc07f),
        ("gracemont", 0x3ff3fffffff), ("sierraforest", 0x3ff3fffffff), ("grandridge", 0x3ff3fffffff),
        ("clearwaterforest", 0x3ff3fffffff), ("knl", 0xe7cffff), ("knm", 0xe7cffff), ("k8", 0x1), ("k8-sse3", 0x3),
        ("opteron", 0x1), ("opteron-sse3", 0x3), ("athlon64", 0x1), ("athlon64-sse3", 0x3), ("athlon-fx", 0x1),
        ("amdfam10", 0xcc002043), ("barcelona", 0xcc002043), ("bdver1", 0xcc21a0ff), ("bdver2", 0xcc21aeff),
        ("bdver3", 0xce61aeff), ("bdver4", 0xce69ffff), ("znver1", 0xdfffffff), ("znver2", 0x10ffffffff),
        ("znver3", 0x35ffffffff), ("znver4", 0x3c37ffffffff), ("znver5", 0x3cffffffffff), ("btver1", 0xcc202047),
        ("btver2", 0xcc61ecff), ("lujiazui", 0x8e7df87f), ("yongfeng", 0x8e7fffff), ("eden-x2", 0x8000003),
        ("nano", 0x8000007), ("nano-1000", 0x8000007), ("nano-2000", 0x8000007), ("nano-3000", 0x800000f),
        ("nano-x2", 0x800000f), ("eden-x4", 0x800000f), ("nano-x4", 0x800000f),
    ];

    private static readonly (string Name, string Own, string Implies)[] Extras =
    [
        ("3dnow", "__3dNOW__", ""),
        ("3dnowa", "__3dNOW_A__ __3dNOW__", ""),
        ("amx-bf16", "__AMX_BF16__ __AMX_TILE__", ""),
        ("amx-complex", "__AMX_COMPLEX__ __AMX_TILE__", ""),
        ("amx-fp16", "__AMX_FP16__ __AMX_TILE__", ""),
        ("amx-int8", "__AMX_INT8__ __AMX_TILE__", ""),
        ("amx-tile", "__AMX_TILE__", "xsave"),
        ("apxf", "__APX_F__", ""),
        ("avx10.1", "__AVX10_1_256__ __AVX10_1__ __AVX512BF16__ __AVX512FP16__ __AVX512VNNI__", "avx512vbmi avx512cd avx512dq avx512vl avx512vbmi2 avx512vpopcntdq avx512bitalg avx512ifma"),
        ("avx10.1-256", "__AVX10_1_256__ __AVX10_1__ __AVX512BF16__ __AVX512FP16__ __AVX512VNNI__", "avx512vbmi avx512cd avx512dq avx512vl avx512vbmi2 avx512vpopcntdq avx512bitalg avx512ifma"),
        ("avx10.1-512", "__AVX10_1_256__ __AVX10_1_512__ __AVX10_1__ __AVX512BF16__ __AVX512FP16__ __AVX512VNNI__", "avx512vbmi avx512cd avx512dq avx512vl avx512vbmi2 avx512vpopcntdq avx512bitalg avx512ifma"),
        ("avx5124fmaps", "__AVX5124FMAPS__", "avx512f"),
        ("avx5124vnniw", "__AVX5124VNNIW__", "avx512f"),
        ("avx512er", "__AVX512ER__", "avx512f"),
        ("avx512fp16", "__AVX512FP16__", "avx512bw"),
        ("avx512pf", "__AVX512PF__", "avx512f"),
        ("avx512vp2intersect", "__AVX512VP2INTERSECT__", "avx512dq"),
        ("avxifma", "__AVXIFMA__", "avx2"),
        ("avxneconvert", "__AVXNECONVERT__", "avx2"),
        ("avxvnniint16", "__AVXVNNIINT16__", "avx2"),
        ("avxvnniint8", "__AVXVNNIINT8__", "avx2"),
        ("cldemote", "__CLDEMOTE__", ""),
        ("clzero", "__CLZERO__", ""),
        ("cmpccxadd", "__CMPCCXADD__", ""),
        ("cx16", "", ""),
        ("enqcmd", "__ENQCMD__", ""),
        ("evex512", "", ""),
        ("fma4", "__FMA4__", "avx sse4a"),
        ("hle", "", ""),
        ("hreset", "__HRESET__", ""),
        ("kl", "__KL__", ""),
        ("lwp", "__LWP__", ""),
        ("mwait", "", ""),
        ("mwaitx", "__MWAITX__", ""),
        ("pconfig", "__PCONFIG__", ""),
        ("prefetchi", "__PREFETCHI__", ""),
        ("prefetchwt1", "__PREFETCHWT1__", ""),
        ("ptwrite", "__PTWRITE__", ""),
        ("raoint", "__RAOINT__", ""),
        ("rtm", "__RTM__", ""),
        ("sgx", "__SGX__", ""),
        ("sha512", "__SHA512__", "avx"),
        ("shstk", "__SHSTK__", ""),
        ("sm3", "__SM3__", "avx"),
        ("sm4", "__SM4__", "avx"),
        ("tbm", "__TBM__", ""),
        ("tsxldtrk", "__TSXLDTRK__", ""),
        ("uintr", "__UINTR__", ""),
        ("usermsr", "__USER_MSR__", ""),
        ("wbnoinvd", "__WBNOINVD__", ""),
        ("widekl", "__KL__ __WIDEKL__", ""),
        ("xop", "__FMA4__ __XOP__", "avx sse4a"),
    ];

    private static readonly (IsaBits Bit, string Names)[] Macros =
    [
        (IsaBits.Sse2, "__MMX__ __SSE__ __SSE2__ __FXSR__ __SSE_MATH__ __SSE2_MATH__ __MMX_WITH_SSE__"),
        (IsaBits.Sse3, "__SSE3__"), (IsaBits.Ssse3, "__SSSE3__"), (IsaBits.Sse41, "__SSE4_1__"), (IsaBits.Sse42, "__SSE4_2__"),
        (IsaBits.Crc32, "__CRC32__"), (IsaBits.Popcnt, "__POPCNT__"), (IsaBits.Avx, "__AVX__"), (IsaBits.Avx2, "__AVX2__"),
        (IsaBits.Fma, "__FMA__"), (IsaBits.F16c, "__F16C__"), (IsaBits.Bmi, "__BMI__"), (IsaBits.Bmi2, "__BMI2__"),
        (IsaBits.Lzcnt, "__LZCNT__"), (IsaBits.Movbe, "__MOVBE__"), (IsaBits.Pclmul, "__PCLMUL__"), (IsaBits.Aes, "__AES__"),
        (IsaBits.Sha, "__SHA__"), (IsaBits.Adx, "__ADX__"), (IsaBits.Rdrnd, "__RDRND__"), (IsaBits.Rdseed, "__RDSEED__"),
        (IsaBits.Xsave, "__XSAVE__"), (IsaBits.Xsaveopt, "__XSAVEOPT__"), (IsaBits.Xsavec, "__XSAVEC__"),
        (IsaBits.Xsaves, "__XSAVES__"), (IsaBits.Fsgsbase, "__FSGSBASE__"), (IsaBits.Prfchw, "__PRFCHW__"),
        (IsaBits.Sahf, "__LAHF_SAHF__"), (IsaBits.Clflushopt, "__CLFLUSHOPT__"), (IsaBits.Clwb, "__CLWB__"),
        (IsaBits.Sse4a, "__SSE4A__"), (IsaBits.Abm, "__ABM__"), (IsaBits.Vpclmulqdq, "__VPCLMULQDQ__"), (IsaBits.Gfni, "__GFNI__"),
        (IsaBits.Vaes, "__VAES__"), (IsaBits.AvxVnni, "__AVXVNNI__"), (IsaBits.Rdpid, "__RDPID__"), (IsaBits.Pku, "__PKU__"),
        (IsaBits.Movdiri, "__MOVDIRI__"), (IsaBits.Movdir64b, "__MOVDIR64B__"), (IsaBits.Serialize, "__SERIALIZE__"),
        (IsaBits.Waitpkg, "__WAITPKG__"),
        (IsaBits.Avx512, "__AVX512F__ __AVX512BW__ __AVX512CD__ __AVX512DQ__ __AVX512VL__ __EVEX256__"),
        (IsaBits.Avx512Icl, "__AVX512VBMI__ __AVX512VBMI2__ __AVX512VPOPCNTDQ__ __AVX512BITALG__ __AVX512IFMA__"),
        (IsaBits.Avx512Vnni, "__AVX512VNNI__"), (IsaBits.Avx512Bf16, "__AVX512BF16__"),
    ];

    private static readonly (IsaBits Bit, int Word, int At)[] CpuidBits =
    [
        (IsaBits.Sse2, 0, 26), (IsaBits.Sse3, 1, 0), (IsaBits.Pclmul, 1, 1), (IsaBits.Ssse3, 1, 9), (IsaBits.Sse41, 1, 19),
        (IsaBits.Sse42, 1, 20), (IsaBits.Crc32, 1, 20), (IsaBits.Movbe, 1, 22), (IsaBits.Popcnt, 1, 23), (IsaBits.Aes, 1, 25),
        (IsaBits.Xsave, 1, 26), (IsaBits.Rdrnd, 1, 30), (IsaBits.Fsgsbase, 2, 0), (IsaBits.Bmi, 2, 3), (IsaBits.Bmi2, 2, 8),
        (IsaBits.Rdseed, 2, 18), (IsaBits.Adx, 2, 19), (IsaBits.Clflushopt, 2, 23), (IsaBits.Clwb, 2, 24), (IsaBits.Sha, 2, 29),
        (IsaBits.Pku, 4, 3), (IsaBits.Waitpkg, 4, 5), (IsaBits.Gfni, 4, 8), (IsaBits.Rdpid, 4, 22), (IsaBits.Movdiri, 4, 27),
        (IsaBits.Movdir64b, 4, 28), (IsaBits.Serialize, 5, 14), (IsaBits.Xsaveopt, 8, 0), (IsaBits.Xsavec, 8, 1), (IsaBits.Xsaves, 8, 3),
        (IsaBits.Sahf, 3, 0), (IsaBits.Lzcnt, 3, 5), (IsaBits.Abm, 3, 5), (IsaBits.Sse4a, 3, 6), (IsaBits.Prfchw, 3, 8), (IsaBits.Avx, 1, 28),
        (IsaBits.Fma, 1, 12), (IsaBits.F16c, 1, 29), (IsaBits.Avx2, 2, 5), (IsaBits.Vaes, 4, 9), (IsaBits.Vpclmulqdq, 4, 10),
        (IsaBits.AvxVnni, 9, 4), (IsaBits.Avx512, 2, 16), (IsaBits.Avx512, 2, 17), (IsaBits.Avx512, 2, 28), (IsaBits.Avx512, 2, 30),
        (IsaBits.Avx512, 2, 31), (IsaBits.Avx512Icl, 2, 21), (IsaBits.Avx512Icl, 4, 1), (IsaBits.Avx512Icl, 4, 6),
        (IsaBits.Avx512Icl, 4, 12), (IsaBits.Avx512Icl, 4, 14), (IsaBits.Avx512Vnni, 4, 11), (IsaBits.Avx512Bf16, 9, 5),
    ];
}
