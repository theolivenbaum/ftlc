using Ftlc.Front;

namespace Ftlc.Backend;

/// <summary>Runtime functions that are written in machine code: those that C cannot express, and the memory kernels.</summary>
public static class MachineCode
{
    public static bool Is(Func f) => f.Runtime && f.Name is "setjmp" or "longjmp" or "sigsetjmp" or "__ftl_sig_tramp" or "__ftl_fnptr_raw"
        or "__ftl_vdso_call" or "__ftl_clone" or "__ftl_spawn_clone" or "memcpy" or "memmove" or "memset" && f.Runtime;

    /// <summary>The function that a body here calls.</summary>
    public static string? Callee(Func f) => f.Name switch
    {
        "__ftl_sig_tramp" => "__ftl_sig_dispatch", "__ftl_clone" => "__ftl_thread_main", "__ftl_spawn_clone" => "__ftl_spawn_child", _ => null,
    };

    public static readonly string[] Linux = ["sigsetjmp", "__ftl_sig_tramp", "__ftl_fnptr_raw", "__ftl_clone", "__ftl_spawn_clone"];

    public static FuncCode Make(Func f, Func? callee)
    {
        var a = new Assembler();
        switch (f.Name)
        {
            case "setjmp":
                a.Bytes([0x48, 0xC7, 0x47, 0x40, 0, 0, 0, 0]);
                SaveContext(a);
                break;
            case "sigsetjmp":
                a.Bytes([0x49, 0x89, 0xF8, 0x48, 0x63, 0xC6, 0x48, 0x89, 0x47, 0x40, 0x85, 0xF6, 0x74, 0x18, 0x31, 0xFF, 0x31, 0xF6, 0x49, 0x8D, 0x50,
                    0x48, 0x41, 0xBA, 0x08, 0, 0, 0, 0xB8, 0x0E, 0, 0, 0, 0x0F, 0x05, 0x4C, 0x89, 0xC7]);
                SaveContext(a);
                break;
            case "longjmp":
                a.Bytes([0x89, 0xF0, 0x85, 0xC0, 0x75, 0x05, 0xB8, 0x01, 0x00, 0x00, 0x00, 0x48, 0x8B, 0x1F, 0x48, 0x8B, 0x6F, 0x08, 0x4C, 0x8B, 0x67,
                    0x10, 0x4C, 0x8B, 0x6F, 0x18, 0x4C, 0x8B, 0x77, 0x20, 0x4C, 0x8B, 0x7F, 0x28, 0x48, 0x8B, 0x67, 0x30, 0xFF, 0x67, 0x38]);
                break;
            case "__ftl_sig_tramp":
                a.Bytes([0x48, 0x8D, 0x05, 0, 0, 0, 0, 0x48, 0x85, 0xFF, 0x74, 0x05, 0x48, 0x83, 0xC0, 29, 0xC3, 0x48, 0x83, 0xC0, 15, 0xC3,
                    0x48, 0x83, 0xEC, 0x08]);
                a.Call(callee!);
                a.Bytes([0x48, 0x83, 0xC4, 0x08, 0xC3, 0xB8, 0x0F, 0, 0, 0, 0x0F, 0x05, 0x0F, 0x0B]);
                break;
            case "__ftl_fnptr_raw":
                a.Bytes([0x48, 0x81, 0xFF, 0, 0, 1, 0, 0x72, 0x15, 0x49, 0x89, 0xFB, 0x48, 0x89, 0xF7, 0x48, 0x89, 0xD6, 0x48, 0x89, 0xCA, 0x4C, 0x89,
                    0xC1, 0x4D, 0x89, 0xC8, 0x41, 0xFF, 0xE3, 0x31, 0xC0, 0x31, 0xD2, 0x66, 0x0F, 0xEF, 0xC0, 0xC3]);
                break;
            case "__ftl_vdso_call": a.Bytes([0xFF, 0xE2]); break;
            case "__ftl_clone" or "__ftl_spawn_clone":
                a.Bytes([0x49, 0x89, 0xCA, 0xB8, 0x38, 0, 0, 0, 0x0F, 0x05, 0x48, 0x85, 0xC0, 0x75, 0x0C, 0x31, 0xED, 0x4C, 0x89, 0xCF]);
                a.Call(callee!);
                a.Bytes([0x0F, 0x0B, 0xC3]);
                break;
            case "memcpy" or "memmove": Move(a); break;
            case "memset": Set(a); break;
            default: throw new InvalidOperationException(f.Name);
        }
        return new FuncCode { Name = f.Name, Fn = f, Code = a.Code.AsSpan(0, a.Pos).ToArray(), Relocs = [.. a.Relocs] };
    }

    internal static void SaveContext(Assembler a) =>
        a.Bytes([0x48, 0x89, 0x1F, 0x48, 0x89, 0x6F, 0x08, 0x4C, 0x89, 0x67, 0x10, 0x4C, 0x89, 0x6F, 0x18, 0x4C, 0x89, 0x77, 0x20, 0x4C, 0x89, 0x7F,
            0x28, 0x48, 0x8D, 0x54, 0x24, 0x08, 0x48, 0x89, 0x57, 0x30, 0x48, 0x8B, 0x14, 0x24, 0x48, 0x89, 0x57, 0x38, 0x31, 0xC0, 0xC3]);

    // ---- a few labels, for the kernels ----

    private const int B = 2, Ae = 3, E = 4, Be = 6, A = 7;

    private static int Jump(Assembler a, int cc) { if (cc < 0) a.Byte(0xE9); else { a.Byte(0x0F); a.Byte(0x80 | cc); } a.Int32(0); return a.Pos; }
    private static void Here(Assembler a, int from) => BitConverter.TryWriteBytes(a.Code.AsSpan(from - 4), a.Pos - from);
    private static void Back(Assembler a, int cc, int to) { Jump(a, cc); BitConverter.TryWriteBytes(a.Code.AsSpan(a.Pos - 4), to - a.Pos); }
    private static MemRef At(int b, long d = 0) => new(b, d);
    private static MemRef End(int b, long d) => new(b, d) { Index = R.Rdx };
    private static void Ld(Assembler a, int x, MemRef m, bool l) => a.VexRM(1, 0, 0x10, x, 0, m, l: l);
    private static void St(Assembler a, int x, MemRef m, bool l) => a.VexRM(1, 0, 0x11, x, 0, m, l: l);

    /// <summary>memcpy and memmove: everything is read before what it overlaps is written.</summary>
    private static void Move(Assembler a)
    {
        const int D = R.Rdi, S = R.Rsi, N = R.Rdx;
        a.MovRR(R.Rax, D);
        a.AluRI(7, N, 16, true);
        int upTo16 = Jump(a, B);
        a.AluRI(7, N, 32, true);
        int over32 = Jump(a, A);
        Ld(a, 0, At(S), false); Ld(a, 1, End(S, -16), false);
        St(a, 0, At(D), false); St(a, 1, End(D, -16), false);
        a.Byte(0xC3);
        Here(a, over32);
        a.AluRI(7, N, 64, true);
        int over64 = Jump(a, A);
        Ld(a, 0, At(S), true); Ld(a, 1, End(S, -32), true);
        St(a, 0, At(D), true); St(a, 1, End(D, -32), true);
        a.Byte(0xC3);
        Here(a, over64);
        a.AluRI(7, N, 128, true);
        int over128 = Jump(a, A);
        Ld(a, 0, At(S), true); Ld(a, 1, At(S, 32), true); Ld(a, 2, End(S, -64), true); Ld(a, 3, End(S, -32), true);
        St(a, 0, At(D), true); St(a, 1, At(D, 32), true); St(a, 2, End(D, -64), true); St(a, 3, End(D, -32), true);
        a.Byte(0xC3);

        Here(a, over128);
        a.MovRR(R.Rcx, D);
        a.AluRR(5, R.Rcx, S, true);
        a.AluRR(7, R.Rcx, N, true);
        int backward = Jump(a, B);
        // Forward. The last 128 bytes are read first.
        for (int k = 0; k < 4; k++) Ld(a, 4 + k, End(S, -128 + 32 * k), true);
        a.Lea(R.R8, new MemRef(D, -128) { Index = N });
        int loop = a.Pos;
        for (int k = 0; k < 4; k++) Ld(a, k, At(S, 32 * k), true);
        for (int k = 0; k < 4; k++) St(a, k, At(D, 32 * k), true);
        a.AluRI(5, S, -128, true);
        a.AluRI(5, D, -128, true);
        a.AluRR(7, D, R.R8, true);
        Back(a, B, loop);
        for (int k = 0; k < 4; k++) St(a, 4 + k, At(R.R8, 32 * k), true);
        a.Byte(0xC3);
        // Backward. The first 128 bytes are read first.
        Here(a, backward);
        for (int k = 0; k < 4; k++) Ld(a, 4 + k, At(S, 32 * k), true);
        loop = a.Pos;
        for (int k = 0; k < 4; k++) Ld(a, k, End(S, -32 - 32 * k), true);
        for (int k = 0; k < 4; k++) St(a, k, End(D, -32 - 32 * k), true);
        a.AluRI(0, N, -128, true);
        a.AluRI(7, N, 128, true);
        Back(a, A, loop);
        for (int k = 0; k < 4; k++) St(a, 4 + k, At(D, 32 * k), true);
        a.Byte(0xC3);

        Here(a, upTo16);
        a.AluRI(7, N, 8, true);
        int under8 = Jump(a, B);
        a.RM(0x8B, R.Rcx, At(S), true); a.RM(0x8B, R.R8, End(S, -8), true);
        a.RM(0x89, R.Rcx, At(D), true); a.RM(0x89, R.R8, End(D, -8), true);
        a.Byte(0xC3);
        Here(a, under8);
        a.AluRI(7, N, 4, true);
        int under4 = Jump(a, B);
        a.RM(0x8B, R.Rcx, At(S), false); a.RM(0x8B, R.R8, End(S, -4), false);
        a.RM(0x89, R.Rcx, At(D), false); a.RM(0x89, R.R8, End(D, -4), false);
        a.Byte(0xC3);
        Here(a, under4);
        a.RR(0x85, N, N, true);
        int none = Jump(a, E);
        // 1 to 3 bytes: the first, the middle, the last.
        a.MovRR(R.R9, N);
        a.ShiftI(5, R.R9, 1, true);
        a.RM(0x0FB6, R.Rcx, At(S), false);
        a.RM(0x0FB6, R.R8, new MemRef(S) { Index = R.R9 }, false);
        a.RM(0x0FB6, S, End(S, -1), false);
        a.RM(0x88, R.Rcx, At(D), false, byteReg: true);
        a.RM(0x88, R.R8, new MemRef(D) { Index = R.R9 }, false, byteReg: true);
        a.RM(0x88, S, End(D, -1), false, byteReg: true);
        Here(a, none);
        a.Byte(0xC3);
    }

    private static void Set(Assembler a)
    {
        const int D = R.Rdi, N = R.Rdx;
        a.MovRR(R.Rax, D);
        a.VexRR(1, 1, 0x6E, 0, 0, R.Rsi);
        a.VexRR(2, 1, 0x78, 0, 0, 0, l: true);
        a.AluRI(7, N, 16, true);
        int under16 = Jump(a, B);
        a.AluRI(7, N, 32, true);
        int over32 = Jump(a, A);
        St(a, 0, At(D), false); St(a, 0, End(D, -16), false);
        a.Byte(0xC3);
        Here(a, over32);
        a.AluRI(7, N, 64, true);
        int over64 = Jump(a, A);
        St(a, 0, At(D), true); St(a, 0, End(D, -32), true);
        a.Byte(0xC3);
        Here(a, over64);
        a.Lea(R.R8, new MemRef(D, -64) { Index = N });
        int loop = a.Pos;
        St(a, 0, At(D), true); St(a, 0, At(D, 32), true);
        a.AluRI(0, D, 64, true);
        a.AluRR(7, D, R.R8, true);
        Back(a, B, loop);
        St(a, 0, At(R.R8), true); St(a, 0, At(R.R8, 32), true);
        a.Byte(0xC3);
        Here(a, under16);
        a.AluRI(7, N, 8, true);
        int under8 = Jump(a, B);
        a.VexRM(1, 1, 0xD6, 0, 0, At(D)); a.VexRM(1, 1, 0xD6, 0, 0, End(D, -8));
        a.Byte(0xC3);
        Here(a, under8);
        a.AluRI(7, N, 4, true);
        int under4 = Jump(a, B);
        a.VexRM(1, 1, 0x7E, 0, 0, At(D)); a.VexRM(1, 1, 0x7E, 0, 0, End(D, -4));
        a.Byte(0xC3);
        Here(a, under4);
        a.RR(0x85, N, N, true);
        int none = Jump(a, E);
        a.MovRR(R.R9, N);
        a.ShiftI(5, R.R9, 1, true);
        a.RM(0x88, R.Rsi, At(D), false, byteReg: true);
        a.RM(0x88, R.Rsi, new MemRef(D) { Index = R.R9 }, false, byteReg: true);
        a.RM(0x88, R.Rsi, End(D, -1), false, byteReg: true);
        Here(a, none);
        a.Byte(0xC3);
    }
}
