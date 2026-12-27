using Ftlc.Front;
using static Ftlc.Backend.A64;

namespace Ftlc.Backend;

/// <summary>The runtime's functions in ARM64 machine code.</summary>
public static class A64MachineCode
{
    /// <summary>The library and the name of what macOS defines; the library "env": libSystem.</summary>
    public static (string Module, string Name)? Import(Func f) => f.HasBody || Target.Current.Os != Os.MacOS ? null
        : f.Name.StartsWith("__darwin_", StringComparison.Ordinal) ? ("env", f.Name["__darwin_".Length..]) : HostNames.Import(f);

    public static bool Is(Func f, Os os) => Import(f) != null || f.Runtime && (f.Name is "setjmp" or "longjmp" or "sigsetjmp" or "__ftl_fnptr_raw" or "memcpy" or "memmove" or "memset"
        || (os == Os.MacOS ? f.Name == "__ftl_host_entry"
            : f.Name is "__ftl_sig_tramp" or "__ftl_vdso_call" or "__ftl_clone" or "__ftl_spawn_clone" or "__ftl_clear_cache"));

    public static string[] Callees(Func f, Os os) => f.Name switch
    {
        "__ftl_sig_tramp" => ["__ftl_sig_dispatch"], "__ftl_clone" => ["__ftl_thread_main"], "__ftl_spawn_clone" => ["__ftl_spawn_child"],
        "sigsetjmp" when os == Os.MacOS => ["__ftl_host_sigmask"],
        "__ftl_host_entry" => ["__ftl_host_signal", "__ftl_host_thread", "__ftl_thread_main"], _ => [],
    };

    public static FuncCode? Make(Func f, Os os, Func<string, Func> runtime)
    {
        if (Import(f) != null) return null;
        var a = new A64Assembler();
        string[] callees = Callees(f, os);
        void Call(int k) => a.Call(runtime(callees[k]));
        const int T0 = 9, T1 = 10;
        uint push = Pair(false, false, 3, Fp, Lr, Sp, -16, 3), pop = Pair(true, false, 3, Fp, Lr, Sp, 16, 1);
        switch (f.Name)
        {
            // The buffer: x19-x28, fp and lr at 80, sp at 96, d8-d15 at 104, whether the mask was saved at 176, the mask.
            case "setjmp":
                a.Put(Mem(3, 0, false, Zr, 0, 176));
                Save(a);
                break;
            case "sigsetjmp":
            {
                a.Put([Sbfm(true, T0, 1, 0, 31), Mem(3, 0, false, T0, 0, 176)]);
                int skip = a.Count;
                a.Put(Cbz(false, 1, nz: false));
                if (os == Os.MacOS)
                {
                    a.Put(Pair(false, false, 3, 0, Lr, Sp, -16, 3));
                    Call(0);
                    a.Put(Pair(true, false, 3, 0, Lr, Sp, 16, 1));
                }
                else
                    a.Put([MovR(true, T1, 0), Movz(true, 0, 0), Movz(true, 1, 0), AddI(true, 2, T1, 184), Movz(true, 3, 8), Movz(true, 8, 135), Svc, MovR(true, 0, T1)]);
                Here(a, skip);
                Save(a);
                break;
            }
            case "longjmp":
                for (int k = 0; k < 10; k += 2) a.Put(Pair(true, false, 3, 19 + k, 20 + k, 0, 8 * k));
                a.Put([Pair(true, false, 3, Fp, Lr, 0, 80), Mem(3, 1, false, T0, 0, 96), MovSp(Sp, T0)]);
                for (int k = 0; k < 8; k += 2) a.Put(Pair(true, true, 3, 8 + k, 9 + k, 0, 104 + 8 * k));
                a.Put([AddI(false, Zr, 1, 0, sub: true, flags: true), Csel(false, 0, 1, Zr, Ne, inc: true), Ret]);
                break;
            case "__ftl_sig_tramp":
            {
                // Gives the address of the handler, or of the return from it, that follow.
                uint self = Adr(0), skip = Cbz(true, T0, nz: false);
                Aim(ref self, 16);
                Aim(ref skip, 8);
                a.Put([MovR(true, T0, 0), self, skip, AddI(true, 0, 0, 20), Ret, push, MovSp(Fp, Sp)]);
                Call(0);
                a.Put([pop, Ret, Movz(true, 8, 139), Svc, Udf]);
                break;
            }
            case "__ftl_host_entry":
            {
                uint signal = Adr(0), thread = Adr(1);
                Aim(ref signal, 16);
                Aim(ref thread, 32);
                a.Put([AddI(true, Zr, 0, 0, sub: true, flags: true), signal, thread, Csel(true, 0, 0, 1, Eq), Ret, push, MovSp(Fp, Sp)]);
                Call(0);
                a.Put([pop, Ret, push, MovSp(Fp, Sp), MovR(true, 19, 0)]);
                Call(1);
                a.Put(MovR(true, 0, 19));
                Call(2);
                a.Put(Udf);
                break;
            }
            case "__ftl_clear_cache":
                // From x0 to x1, by lines whose sizes CTR_EL0 gives: dc cvau, dsb ish, ic ivau, dsb ish, isb.
                a.Put([0xD53B0024, 0x52800085, 0xD3504C82, 0x9AC220A2, 0x92400C83, 0x9AC320A3, 0xD1000446, 0x8A260006, 0xEB0100DF, 0x54000082, 0xD50B7B26, 0x8B0200C6,
                    0x17FFFFFC, 0xD5033B9F, 0xD1000466, 0x8A260006, 0xEB0100DF, 0x54000082, 0xD50B7526, 0x8B0300C6, 0x17FFFFFC, 0xD5033B9F, 0xD5033FDF, 0xD65F03C0]);
                break;
            case "__ftl_vdso_call": a.Put(JumpR(2)); break;
            case "__ftl_fnptr_raw":
                // Calls x0(x1, ..., x5) unless it is a small number: then 0.
                a.Put([0xF140401F, 0x54000103, 0xAA0003F0, 0xAA0103E0, 0xAA0203E1, 0xAA0303E2, 0xAA0403E3, 0xAA0503E4, 0xD61F0200, 0xD2800000, 0x2F00E400, 0xD65F03C0]);
                break;
            case "__ftl_clone" or "__ftl_spawn_clone":
            {
                uint child = Cbz(true, 0, nz: false);
                Aim(ref child, 8);
                a.Put([MovR(true, T0, 5), MovR(true, T1, 3), MovR(true, 3, 4), MovR(true, 4, T1), Movz(true, 8, 220), Svc, child, Ret, Movz(true, Fp, 0), MovR(true, 0, T0)]);
                Call(0);
                a.Put(Udf);
                break;
            }
            case "memcpy" or "memmove": Move(a, overlap: f.Name == "memmove"); break;
            case "memset": Set(a); break;
            default: throw new InvalidOperationException(f.Name);
        }
        return new FuncCode { Name = f.Name, Fn = f, Code = a.Bytes(), Relocs = [.. a.Relocs] };
    }

    private static void Save(A64Assembler a)
    {
        for (int k = 0; k < 10; k += 2) a.Put(Pair(false, false, 3, 19 + k, 20 + k, 0, 8 * k));
        a.Put([Pair(false, false, 3, Fp, Lr, 0, 80), MovSp(9, Sp), Mem(3, 0, false, 9, 0, 96)]);
        for (int k = 0; k < 8; k += 2) a.Put(Pair(false, true, 3, 8 + k, 9 + k, 0, 104 + 8 * k));
        a.Put([Movz(true, 0, 0), Ret]);
    }

    private static int Skip(A64Assembler a, uint word) { a.Put(word); return a.Count - 1; }
    private static void Here(A64Assembler a, int at) => Aim(ref a.Code[at], 4L * (a.Count - at));
    private static void Back(A64Assembler a, uint word, int to) { Aim(ref word, 4L * (to - a.Count)); a.Put(word); }
    private static uint Cmp(int n, int imm) => AddI(true, Zr, n, imm, sub: true, flags: true);
    private static uint Sub(int d, int n, int imm, bool flags = false) => AddI(true, d, n, imm, sub: true, flags: flags);
    private static uint Low4(int d, int n) => LogI(Logic.And, true, d, n, Bitmask(15, true));

    /// <summary>memcpy, and memmove. Up to 128 bytes: everything is read first, from both ends. More: 64 at a time, the target
    /// aligned, away from the overlap.</summary>
    private static void Move(A64Assembler a, bool overlap)
    {
        void Ld(int q, int n, int off, int mode = 2) => a.Put(Pair(true, true, 4, q, q + 1, n, off, mode));
        void St(int q, int n, int off, int mode = 2) => a.Put(Pair(false, true, 4, q, q + 1, n, off, mode));
        void Ends(int size)
        {
            bool v = size == 4;
            int r = v ? 16 : 4;
            a.Put([Sub(3, 2, 1 << size), Mem(size, 1, v, r, 1, 0), MemX(size, 1, v, r + 1, 1, 3), Mem(size, 0, v, r, 0, 0), MemX(size, 0, v, r + 1, 0, 3), Ret]);
        }
        a.Put(Cmp(2, 16));
        int to16 = Skip(a, JumpIf(Hs)), to8 = Skip(a, Tbz(2, 3, true)), to4 = Skip(a, Tbz(2, 2, true)), none = Skip(a, Cbz(true, 2, false));
        a.Put(Mem(0, 1, false, 4, 1, 0));
        int one = Skip(a, Tbz(2, 1, false));
        a.Put([Sub(3, 2, 2), MemX(1, 1, false, 5, 1, 3), MemX(1, 0, false, 5, 0, 3)]);
        Here(a, one);
        a.Put(Mem(0, 0, false, 4, 0, 0));
        Here(a, none);
        a.Put(Ret);
        Here(a, to4);
        Ends(2);
        Here(a, to8);
        Ends(3);
        Here(a, to16);
        a.Put(Cmp(2, 32));
        int to32 = Skip(a, JumpIf(Hi));
        Ends(4);
        Here(a, to32);
        a.Put([AddR(true, 4, 1, 2), AddR(true, 5, 0, 2), Cmp(2, 128)]);
        int many = Skip(a, JumpIf(Hi));
        Ld(16, 1, 0); Ld(18, 4, -32);
        a.Put(Cmp(2, 64));
        int two = Skip(a, JumpIf(Ls));
        Ld(20, 1, 32); Ld(22, 4, -64);
        St(20, 0, 32); St(22, 5, -64);
        Here(a, two);
        St(16, 0, 0); St(18, 5, -32);
        a.Put(Ret);

        Here(a, many);
        int back = 0;
        if (overlap)
        {
            a.Put([AddR(true, 3, 0, 1, sub: true), AddR(true, Zr, 3, 2, sub: true, flags: true)]);
            back = Skip(a, JumpIf(Lo));
        }
        a.Put([Mem(4, 1, true, 24, 1, 0), Low4(3, 0), AddR(true, 1, 1, 3, sub: true), AddR(true, 2, 2, 3)]);
        Ld(20, 1, 16); Ld(22, 1, 48, 3);
        a.Put([AddR(true, 3, 0, 3, sub: true), Mem(4, 0, true, 24, 0, 0), Sub(3, 3, 16), Sub(2, 2, 144, true)]);
        int tail = Skip(a, JumpIf(Ls)), loop = a.Count;
        St(20, 3, 32); Ld(20, 1, 32); St(22, 3, 64, 3); Ld(22, 1, 64, 3);
        a.Put(Sub(2, 2, 64, true));
        Back(a, JumpIf(Hi), loop);
        Here(a, tail);
        Ld(16, 4, -64); Ld(18, 4, -32);
        St(20, 3, 32); St(22, 3, 64); St(16, 5, -64); St(18, 5, -32);
        a.Put(Ret);
        if (!overlap) return;

        Here(a, back);
        a.Put([MemS(4, 1, true, 24, 4, -16), Low4(3, 5), AddR(true, 4, 4, 3, sub: true), AddR(true, 2, 2, 3, sub: true)]);
        Ld(20, 4, -32); Ld(22, 4, -64, 3);
        a.Put([AddR(true, 3, 5, 3, sub: true), MemS(4, 0, true, 24, 5, -16), Sub(2, 2, 128, true)]);
        int head = Skip(a, JumpIf(Ls));
        loop = a.Count;
        St(20, 3, -32); Ld(20, 4, -32); St(22, 3, -64, 3); Ld(22, 4, -64, 3);
        a.Put(Sub(2, 2, 64, true));
        Back(a, JumpIf(Hi), loop);
        Here(a, head);
        Ld(16, 1, 32); Ld(18, 1, 0);
        St(20, 3, -32); St(22, 3, -64); St(16, 0, 32); St(18, 0, 0);
        a.Put(Ret);
    }

    private static void Set(A64Assembler a)
    {
        void St(int n, int off, int mode = 2) => a.Put(Pair(false, true, 4, 16, 16, n, off, mode));
        void Ends(int size) => a.Put([Sub(3, 2, 1 << size), Mem(size, 0, true, 16, 0, 0), MemX(size, 0, true, 16, 0, 3), Ret]);
        a.Put([VDup(0, 16, 1), Cmp(2, 16)]);
        int to16 = Skip(a, JumpIf(Hs)), to8 = Skip(a, Tbz(2, 3, true)), to4 = Skip(a, Tbz(2, 2, true)), none = Skip(a, Cbz(true, 2, false));
        a.Put(Mem(0, 0, false, 1, 0, 0));
        int one = Skip(a, Tbz(2, 1, false));
        a.Put([Sub(3, 2, 2), MemX(1, 0, true, 16, 0, 3)]);
        Here(a, none);
        Here(a, one);
        a.Put(Ret);
        Here(a, to4);
        Ends(2);
        Here(a, to8);
        Ends(3);
        Here(a, to16);
        a.Put(Cmp(2, 32));
        int to32 = Skip(a, JumpIf(Hi));
        Ends(4);
        Here(a, to32);
        a.Put([AddR(true, 5, 0, 2), Cmp(2, 128)]);
        int many = Skip(a, JumpIf(Hi));
        a.Put(Cmp(2, 64));
        int two = Skip(a, JumpIf(Ls));
        St(0, 32); St(5, -64);
        Here(a, two);
        St(0, 0); St(5, -32);
        a.Put(Ret);
        Here(a, many);
        a.Put([Mem(4, 0, true, 16, 0, 0), Low4(3, 0), AddR(true, 2, 2, 3), AddR(true, 3, 0, 3, sub: true), Sub(3, 3, 16), Sub(2, 2, 80)]);
        int loop = a.Count;
        St(3, 32); St(3, 64, 3);
        a.Put(Sub(2, 2, 64, true));
        Back(a, JumpIf(Hi), loop);
        St(5, -64); St(5, -32);
        a.Put(Ret);
    }
}
