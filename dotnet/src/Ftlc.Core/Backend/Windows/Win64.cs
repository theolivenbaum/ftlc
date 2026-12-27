using Ftlc.Front;

namespace Ftlc.Backend.Windows;

/// <summary>The meeting of the compiler's calling convention (System V's) and Microsoft's: calls into the system, calls from
/// it, the thread pointer, and the stack that grows page by page.</summary>
public static class Win64
{
    private const int Page = 4096;

    /// <summary>The runtime keeps the thread pointer in a TLS slot of Windows, which is a field of the thread's block.</summary>
    private const int TcbSlot = 0x1480 + 8 * 47;

    public static MemRef ThreadPointer => new(R.None, Target.Current.Os == Os.Windows ? TcbSlot : 0) { Tls = true };

    /// <summary>The canary of -fstack-protector: where GCC has it, at %fs:0x28, or in a slot next to the thread pointer's.</summary>
    public static MemRef Canary => new(R.None, Target.Current.Os == Os.Windows ? TcbSlot - 8 : 0x28) { Tls = true };

    private static ReadOnlySpan<int> Ints => [R.Rcx, R.Rdx, R.R8, R.R9];
    private static ReadOnlySpan<int> UserInts => [R.Rdi, R.Rsi, R.Rdx, R.Rcx, R.R8, R.R9];

    /// <summary>Makes room on the stack. Windows adds pages only when the one below the last is touched first.</summary>
    public static void Grow(Assembler a, int bytes)
    {
        if (Target.Current.Os == Os.Windows)
        {
            if (bytes > 16 * Page)
            {
                a.Lea(R.R10, new MemRef(R.Rsp, -(bytes & -Page)));
                int top = a.Pos;
                Probe(a);
                a.AluRR(7, R.Rsp, R.R10, true);
                a.Bytes([0x0F, 0x85]);
                a.Int32(top - (a.Pos + 4));
                bytes &= Page - 1;
            }
            for (; bytes > Page; bytes -= Page) Probe(a);
        }
        if (bytes > 0) a.AluRI(5, R.Rsp, bytes, true);
        if (Target.Current.Os == Os.Windows && bytes > Page - 64) a.AluMI(1, new MemRef(R.Rsp), 0, false);
    }

    private static void Probe(Assembler a)
    {
        a.AluRI(5, R.Rsp, Page, true);
        a.AluMI(1, new MemRef(R.Rsp), 0, false);
    }

    private static bool IsFloat(CType t) => t.Kind is TypeKind.Float or TypeKind.Double;

    private static void MovSd(Assembler a, bool store, int x, MemRef m) => a.VexRM(1, 3, store ? 0x11 : 0x10, x, 0, m);

    /// <summary>A call of a system function with this compiler's convention. <paramref name="import"/>: the function; else its
    /// address is the first argument.</summary>
    public static void HostCall(Assembler a, ReadOnlySpan<bool> floats, CType? result, Func? import)
    {
        int n = floats.Length, stack = 16, ints = import != null ? 0 : 1, vectors = 0;
        a.Push(R.Rbp);
        a.MovRR(R.Rbp, R.Rsp);
        a.AluRI(5, R.Rsp, (Math.Max(n, 4) * 8 + 15) & ~15, true);
        a.AluRI(4, R.Rsp, -16, true);
        if (import == null) a.MovRR(R.Rax, R.Rdi);
        for (int k = 0; k < n; k++)
        {
            var slot = new MemRef(R.Rsp, 8 * k);
            if (floats[k] && vectors < 8) { MovSd(a, true, vectors++, slot); continue; }
            int r = R.R10;
            if (!floats[k] && ints < 6) r = UserInts[ints++];
            else { a.RM(0x8B, r, new MemRef(R.Rbp, stack), true); stack += 8; }
            a.RM(0x89, r, slot, true);
        }
        for (int k = 0; k < Math.Min(n, 4); k++)
        {
            var slot = new MemRef(R.Rsp, 8 * k);
            if (floats[k]) MovSd(a, false, k, slot);
            a.RM(0x8B, Ints[k], slot, true);
        }
        if (import != null)
        {
            a.Bytes([0xFF, 0x15]);
            a.Relocs.Add(new CodeReloc { At = a.Pos, Kind = RelocKind.Import, Fn = import });
            a.Int32(0);
        }
        else a.Bytes([0xFF, 0xD0]);
        // Only the low part of a small result is defined.
        if (result is { Size: 1 or 2 } && result.IsInteger)
            a.RR((result.IsUnsigned ? 0x0FB6 : 0x0FBE) + (result.Size == 2 ? 1 : 0), R.Rax, R.Rax, false);
        a.Bytes([0xC9, 0xC3]);
    }

    /// <summary>What Windows calls with one argument, and who gets it.</summary>
    private static void Callback(Assembler a, Func? attach, params ReadOnlySpan<Func> targets)
    {
        a.Push(R.Rbp);
        a.MovRR(R.Rbp, R.Rsp);
        a.Push(R.Rdi);
        a.Push(R.Rsi);
        a.AluRI(5, R.Rsp, 176, true);
        a.AluRI(4, R.Rsp, -16, true);
        for (int k = 0; k < 10; k++) a.VexRM(1, 0, 0x11, 6 + k, 0, new MemRef(R.Rsp, 16 * k));
        var home = new MemRef(R.Rbp, 16);
        a.RM(0x89, R.Rcx, home, true);
        if (attach != null)
        {
            a.AluMI(7, ThreadPointer, 0, true);
            a.Bytes([0x75, 0x05]);
            a.Call(attach);
        }
        foreach (Func f in targets)
        {
            a.RM(0x8B, R.Rdi, home, true);
            a.Call(f);
        }
        for (int k = 0; k < 10; k++) a.VexRM(1, 0, 0x10, 6 + k, 0, new MemRef(R.Rsp, 16 * k));
        a.RM(0x8B, R.Rdi, new MemRef(R.Rbp, -8), true);
        a.RM(0x8B, R.Rsi, new MemRef(R.Rbp, -16), true);
        a.Bytes([0xC9, 0xC3]);
    }

    /// <summary>What GetProcAddress finds for an exported function.</summary>
    public static void Export(Assembler a, Func f, Func attach)
    {
        CType[] p = f.Ty.Params;
        int room = (p.Length * 8 + 15) & ~15, ints = 0, vectors = 0, stack = 0;
        a.Push(R.Rbp);
        a.MovRR(R.Rbp, R.Rsp);
        a.Push(R.Rdi);
        a.Push(R.Rsi);
        a.AluRI(5, R.Rsp, room + 160, true);
        a.AluRI(4, R.Rsp, -16, true);
        for (int k = 0; k < 10; k++) a.VexRM(1, 0, 0x11, 6 + k, 0, new MemRef(R.Rsp, room + 16 * k));
        MemRef Home(int k) => new(R.Rbp, 16 + 8 * k);
        for (int k = 0; k < Math.Min(p.Length, 4); k++)
            if (IsFloat(p[k])) MovSd(a, true, k, Home(k));
            else a.RM(0x89, Ints[k], Home(k), true);
        a.AluMI(7, ThreadPointer, 0, true);
        a.Bytes([0x75, 0x05]);
        a.Call(attach);
        for (int k = 0; k < p.Length; k++)
        {
            if (IsFloat(p[k]) && vectors < 8) { MovSd(a, false, vectors++, Home(k)); continue; }
            int r = !IsFloat(p[k]) && ints < 6 ? UserInts[ints++] : R.Rax;
            // The caller leaves the upper part of a small value undefined.
            if (p[k] is { Size: 1 or 2, IsInteger: true } t) a.RM((t.IsUnsigned || t.Kind == TypeKind.Bool ? 0x0FB6 : 0x0FBE) + (t.Size == 2 ? 1 : 0), r, Home(k), false);
            else a.RM(0x8B, r, Home(k), p[k].Size == 8);
            if (r == R.Rax) { a.RM(0x89, r, new MemRef(R.Rsp, stack), true); stack += 8; }
        }
        a.Call(f);
        for (int k = 0; k < 10; k++) a.VexRM(1, 0, 0x10, 6 + k, 0, new MemRef(R.Rsp, room + 16 * k));
        a.RM(0x8B, R.Rdi, new MemRef(R.Rbp, -8), true);
        a.RM(0x8B, R.Rsi, new MemRef(R.Rbp, -16), true);
        a.Bytes([0xC9, 0xC3]);
    }

    /// <summary>Goes in front of a callback that the runtime puts between two instructions of a thread: keeps everything.</summary>
    private static void Interrupted(Assembler a)
    {
        ReadOnlySpan<int> regs = [R.Rax, R.Rcx, R.Rdx, R.Rbx, R.Rsi, R.Rdi, R.R8, R.R9, R.R10, R.R11, R.R12, R.R13, R.R14, R.R15, R.Rbp];
        const int x87 = 32 + 32 * 16;
        a.Byte(0x9C);
        foreach (int r in regs) a.Push(r);
        a.MovRR(R.Rbp, R.Rsp);
        a.AluRI(5, R.Rsp, x87 + 112, true);
        a.AluRI(4, R.Rsp, -32, true);
        for (int k = 0; k < 16; k++) a.VexRM(1, 0, 0x11, k, 0, new MemRef(R.Rsp, 32 + 32 * k), l: true);
        a.Bytes([0xDD, 0xB4, 0x24]);                    // fnsave
        a.Int32(x87);
        a.Bytes([0xFC, 0xE8]);
        int over = a.Pos;
        a.Int32(0);
        a.Bytes([0xDD, 0xA4, 0x24]);                    // frstor
        a.Int32(x87);
        for (int k = 0; k < 16; k++) a.VexRM(1, 0, 0x10, k, 0, new MemRef(R.Rsp, 32 + 32 * k), l: true);
        a.MovRR(R.Rsp, R.Rbp);
        for (int k = regs.Length; k-- > 0;) a.Pop(regs[k]);
        a.Bytes([0x9D, 0xC3]);
        BitConverter.TryWriteBytes(a.Code.AsSpan(over), a.Pos - over - 4);
    }

    /// <summary>What __ftl_host_entry gives the address of, by number, and the function behind it.</summary>
    public static readonly string[] Entries = ["__ftl_host_fault", "__ftl_host_thread", "__ftl_host_console", "__ftl_host_timer", "__ftl_host_interrupt"];

    public static void HostEntry(Assembler a, Func<string, Func> runtime)
    {
        Span<int> lea = stackalloc int[Entries.Length];
        for (int k = 0; k < lea.Length; k++)
        {
            a.Bytes([0x83, 0xFF, (byte)k, 0x75, 0x08, 0x48, 0x8D, 0x05]);
            lea[k] = a.Pos;
            a.Int32(0);
            a.Byte(0xC3);
        }
        a.Bytes([0x0F, 0x0B]);
        for (int k = 0; k < lea.Length; k++)
        {
            BitConverter.TryWriteBytes(a.Code.AsSpan(lea[k]), a.Pos - lea[k] - 4);
            if (k == 4) Interrupted(a);
            Func f = runtime(Entries[k]);
            if (k == 1) Callback(a, null, f, runtime("__ftl_thread_main"));
            else Callback(a, k is 2 or 3 ? runtime("__ftl_host_attach") : null, f);
        }
    }

    /// <summary>The library and the name of an import; the prefix says which.</summary>
    public static (string Library, string Name)? Import(Func f)
    {
        if (f.HasBody) return null;
        if (HostNames.Import(f) is { } i) return i.Module == "env" ? ("KERNEL32.dll", i.Name) : i;
        foreach (var (prefix, library) in (ReadOnlySpan<(string, string)>)[("__k32_", "KERNEL32.dll"), ("__nt_", "ntdll.dll"),
            ("__sync_", "api-ms-win-core-synch-l1-2-0.dll"), ("__ws2_", "WS2_32.dll"), ("__adv_", "ADVAPI32.dll")])
            if (f.Name.StartsWith(prefix, StringComparison.Ordinal)) return (library, f.Name[prefix.Length..]);
        return null;
    }

    public static void Thunk(Assembler a, Func f)
    {
        var floats = new bool[f.Ty.Params.Length];
        for (int k = 0; k < floats.Length; k++) floats[k] = IsFloat(f.Ty.Params[k]);
        HostCall(a, floats, f.Ty.Base, f);
    }
}
