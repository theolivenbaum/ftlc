using Ftlc.IR;
using System.Buffers.Binary;
using System.Text;
using Ftlc.Front;

namespace Ftlc.Backend.Windows;

public sealed class WindowsBackEnd : BackEnd
{
    public override ICodeGen NewGenerator(in CodeOptions o) => o.X64();
    public override bool Provides(Func f) => Win64.Import(f) != null || f.Runtime && f.Name is "__ftl_host_entry" or "__ftl_fnptr_raw" or "sigsetjmp"
        || MachineCode.Is(f) && Array.IndexOf(MachineCode.Linux, f.Name) < 0;

    public override string[] Callees(Func f) => f.Name switch
    {
        "sigsetjmp" when f.Runtime => ["__ftl_host_sigmask"],
        "__ftl_host_entry" when f.Runtime => [.. Win64.Entries, "__ftl_thread_main", "__ftl_host_attach"],
        _ => [],
    };

    public override FuncCode Make(Func f, Func<string, Func> runtime)
    {
        var a = new Assembler();
        if (Win64.Import(f) != null) Win64.Thunk(a, f);
        else
            switch (f.Name)
            {
                case "__ftl_host_entry": Win64.HostEntry(a, runtime); break;
                case "__ftl_fnptr_raw":
                    // A call of what is no address gives 0.
                    a.Bytes([0x48, 0x81, 0xFF, 0, 0, 1, 0, 0x73, 0x07, 0x31, 0xC0, 0x66, 0x0F, 0xEF, 0xC0, 0xC3]);
                    Win64.HostCall(a, [false, false, false, false, false], null, null);
                    break;
                case "sigsetjmp":
                    a.Bytes([0x48, 0x63, 0xC6, 0x48, 0x89, 0x47, 0x40, 0x85, 0xF6, 0x74, 0x07, 0x57]);
                    a.Call(runtime("__ftl_host_sigmask"));
                    a.Byte(0x5F);
                    MachineCode.SaveContext(a);
                    break;
                default: return MachineCode.Make(f, null);
            }
        return new FuncCode { Name = f.Name, Fn = f, Code = a.Code.AsSpan(0, a.Pos).ToArray(), Relocs = [.. a.Relocs] };
    }

    public override string[] Roots => ["__ftl_host_init"];
    public override string[] RootVars => [];

    public override byte[] Link(LinkInput p)
    {
        List<FuncCode> code = [.. p.Code];
        var exports = new List<(string, FuncCode)>();
        foreach (var (name, f) in p.Exports)
        {
            var a = new Assembler();
            Win64.Export(a, f, p.Runtime("__ftl_host_attach"));
            var c = new FuncCode { Name = "__ftl_export." + f.Name, Code = a.Code.AsSpan(0, a.Pos).ToArray(), Relocs = [.. a.Relocs] };
            code.Add(c);
            exports.Add((name, c));
        }
        exports.Sort((x, y) => string.CompareOrdinal(x.Item1, y.Item1));
        return new PeLinker(p.Runtime("__ftl_host_init")) { First = p.First, Packed = p.Packed, Gui = p.Gui, Exports = exports, OutputName = p.OutputName }.Link(code, p.Main, p.Exit, p.Extra, p.Symbols);
    }
}

/// <summary>Writes a PE file for a fixed address: the segments of <see cref="Linker"/> as sections, and the import tables.</summary>
public sealed class PeLinker(Func init) : Linker
{
    private const int FileAlign = 512;
    public bool Gui { get; init; }
    public List<(string Name, FuncCode Code)> Exports { get; init; } = [];
    public string OutputName { get; init; } = "";

    private sealed class Library(string name)
    {
        public readonly string Name = name;
        public readonly List<string> Names = [];
        public long Table;
    }

    private readonly List<Library> _libraries = [];
    private readonly Dictionary<Func, (Library Library, int Index)> _imports = [];

    protected override long HeaderSize => Page;
    protected override long NextSegment(long end) => Align(end, Page);

    /// <summary>The entry: no arguments; the runtime finds them, and gives argc, argv and envp in an array.</summary>
    protected override FuncCode Start(Func main, Func exit, List<Var> globals)
    {
        var a = new Assembler();
        a.AluRI(5, R.Rsp, 0x28, true);
        a.Bytes([0xDB, 0xE3]);                          // fninit: Windows starts with 53 bits of precision
        a.MovRAddr(R.Rdi, RelocKind.VarAbs, null, null, 0);
        a.Call(init);
        a.RM(0x8B, R.Rdi, new MemRef(R.Rax), false);
        a.RM(0x8B, R.Rsi, new MemRef(R.Rax, 8), true);
        a.RM(0x8B, R.Rdx, new MemRef(R.Rax, 16), true);
        CallFirst(a);
        if (First != null)
        {
            // The canary, from the thread's block to where code reads it.
            a.MovRAddr(R.Rax, RelocKind.VarAbs, null, null, 0);
            a.RM(0x8B, R.Rax, new MemRef(R.Rax, 0x28), true);
            a.RM(0x89, R.Rax, Win64.Canary, true);
        }
        a.Call(main);
        a.MovRR(R.Rdi, R.Rax, true);
        a.Call(exit);
        a.Bytes([0x0F, 0x0B]);
        return new FuncCode { Name = "_start", Code = a.Code.AsSpan(0, a.Pos).ToArray(), Relocs = [.. a.Relocs] };
    }

    /// <summary>The tables that Windows fills with the addresses of the imports.</summary>
    protected override long Reserve(long at)
    {
        foreach (Func f in Imported)
        {
            var (library, name) = Win64.Import(f)!.Value;
            if (_libraries.Find(l => l.Name == library) is not { } l) _libraries.Add(l = new Library(library));
            _imports[f] = (l, l.Names.Count);
            l.Names.Add(name);
        }
        foreach (Library l in _libraries) { l.Table = at; at += 8 * (l.Names.Count + 1); }
        return at;
    }

    protected override long ImportAddress(Func f) => _imports[f] is var (l, k) ? l.Table + 8 * k : 0;

    private readonly record struct Section(string Name, long Address, byte[] Bytes, long Size, uint Flags);

    protected override byte[] Finish(byte[] file, FuncCode start, IReadOnlyList<FuncCode> code, Layout s, bool symbols)
    {
        long importsAt = Align(s.BssEnd, Page), rva = importsAt - Base;
        byte[] rw = file.AsSpan((int)s.RwOff).ToArray();
        byte[] imports = Imports(rva, rw.AsSpan(), s.RwStart);
        int exportsAt = (imports.Length + 3) & ~3;
        byte[] exports = ExportTable(rva + exportsAt);
        if (exports.Length > 0) { Array.Resize(ref imports, exportsAt + exports.Length); exports.CopyTo(imports, exportsAt); }
        var sections = new List<Section>
        {
            new(".text", s.TextStart + Page, file.AsSpan((int)Page, (int)(s.TextEnd - s.TextStart - Page)).ToArray(), s.TextEnd - s.TextStart - Page, 0x60000020),
            new(".rdata", s.RoStart, file.AsSpan((int)s.RoOff, (int)(s.RoEnd - s.RoStart)).ToArray(), s.RoEnd - s.RoStart, 0x40000040),
            new(".data", s.RwStart, rw, s.BssEnd - s.RwStart, 0xC0000040),
            new(".idata", importsAt, imports, imports.Length, 0x40000040),
        };
        sections.RemoveAll(x => x.Size == 0);

        int headers = (int)Align(128 + 24 + 240 + 40 * sections.Count, FileAlign);
        long end = headers;
        foreach (Section x in sections) end += Align(x.Bytes.Length, FileAlign);
        var o = new byte[end];
        void U16(int at, int v) => BinaryPrimitives.WriteUInt16LittleEndian(o.AsSpan(at), (ushort)v);
        void U32(int at, long v) => BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(at), (uint)v);
        void U64(int at, long v) => BinaryPrimitives.WriteInt64LittleEndian(o.AsSpan(at), v);

        "MZ"u8.CopyTo(o);
        foreach (var (at, v) in (ReadOnlySpan<(int, int)>)[(2, 0x90), (4, 3), (8, 4), (12, 0xFFFF), (16, 0xB8), (24, 0x40), (60, 128)]) U32(at, v);
        ((ReadOnlySpan<byte>)[0x0E, 0x1F, 0xBA, 0x0E, 0x00, 0xB4, 0x09, 0xCD, 0x21, 0xB8, 0x01, 0x4C, 0xCD, 0x21]).CopyTo(o.AsSpan(64));
        "This program cannot be run in DOS mode.\r\r\n$"u8.CopyTo(o.AsSpan(78));

        const int pe = 128, opt = pe + 24;
        "PE\0\0"u8.CopyTo(o.AsSpan(pe));
        U16(pe + 4, 0x8664);
        U16(pe + 6, sections.Count);
        U16(pe + 20, 240);
        U16(pe + 22, 0x23);                             // fixed address, executable, large addresses
        long data = 0;
        foreach (Section x in sections) if (x.Name != ".text") data += Align(x.Bytes.Length, FileAlign);
        U16(opt, 0x20B);
        o[opt + 2] = 1;
        U32(opt + 4, sections[0].Size);
        U32(opt + 8, data);
        U32(opt + 16, start.Address - Base);
        U32(opt + 20, sections[0].Address - Base);
        U64(opt + 24, Base);
        U32(opt + 32, Page);
        U32(opt + 36, FileAlign);
        U16(opt + 40, 6); U16(opt + 42, 2);             // Windows 8 and up, for WaitOnAddress
        U16(opt + 48, 6); U16(opt + 50, 2);
        U32(opt + 56, Align(sections[^1].Address + sections[^1].Size, Page) - Base);
        U32(opt + 60, headers);
        U16(opt + 68, Gui ? 2 : 3);                     // the subsystem: with a console or without
        U16(opt + 70, 0x8100);                          // no execution of data
        U64(opt + 72, 8 << 20);
        U64(opt + 80, 65536);
        U64(opt + 88, 1 << 20);
        U64(opt + 96, 4096);
        U32(opt + 108, 16);
        if (exports.Length > 0)
        {
            U32(opt + 112, rva + exportsAt);
            U32(opt + 112 + 4, exports.Length);
        }
        if (_libraries.Count > 0)
        {
            U32(opt + 112 + 8, rva);
            U32(opt + 112 + 12, 20 * (_libraries.Count + 1));
            U32(opt + 112 + 8 * 12, s.RwStart - Base);
            Library last = _libraries[^1];
            U32(opt + 112 + 8 * 12 + 4, last.Table + 8 * (last.Names.Count + 1) - s.RwStart);
        }

        int row = opt + 240, off = headers;
        foreach (Section x in sections)
        {
            Encoding.ASCII.GetBytes(x.Name, o.AsSpan(row));
            int size = (int)Align(x.Bytes.Length, FileAlign);
            U32(row + 8, x.Size);
            U32(row + 12, x.Address - Base);
            U32(row + 16, size);
            U32(row + 20, size == 0 ? 0 : off);
            U32(row + 36, x.Flags);
            x.Bytes.CopyTo(o, off);
            row += 40;
            off += size;
        }
        if (symbols) o = AddCoffSymbols(o, pe, code.Prepend(start), sections[0].Address);

        // A time stamp that depends on the contents only.
        uint stamp = 2166136261;
        foreach (byte b in o) stamp = (stamp ^ b) * 16777619;
        BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(pe + 8), 0x38000000 + stamp % 0x30000000);
        return o;
    }

    /// <summary>The directory, with the names; these are also what the tables hold in the file.</summary>
    private byte[] Imports(long rva, Span<byte> rw, long rwStart)
    {
        var o = new MemoryStream();
        o.Write(new byte[20 * (_libraries.Count + 1)]);
        Span<byte> directory = stackalloc byte[20];
        for (int k = 0; k < _libraries.Count; k++)
        {
            Library l = _libraries[k];
            directory.Clear();
            BinaryPrimitives.WriteUInt32LittleEndian(directory[12..], (uint)(rva + o.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(directory[16..], (uint)(l.Table - Base));
            Text(l.Name);
            var names = new byte[8 * (l.Names.Count + 1)];
            for (int n = 0; n < l.Names.Count; n++)
            {
                if (o.Length % 2 != 0) o.WriteByte(0);
                BinaryPrimitives.WriteInt64LittleEndian(names.AsSpan(8 * n), rva + o.Length);
                o.WriteByte(0);
                o.WriteByte(0);
                Text(l.Names[n]);
            }
            while (o.Length % 8 != 0) o.WriteByte(0);
            BinaryPrimitives.WriteUInt32LittleEndian(directory, (uint)(rva + o.Length));
            o.Write(names);
            names.CopyTo(rw[(int)(l.Table - rwStart)..]);
            o.Position = 20 * k;
            o.Write(directory);
            o.Position = o.Length;
        }
        return o.ToArray();

        void Text(string s) { o.Write(Encoding.ASCII.GetBytes(s)); o.WriteByte(0); }
    }

    /// <summary>The directory of what GetProcAddress finds: addresses, names, ordinals, and the name of the file.</summary>
    private byte[] ExportTable(long rva)
    {
        int n = Exports.Count, names = 40 + 4 * n, ordinals = names + 4 * n;
        if (n == 0) return [];
        var text = new List<byte>();
        var o = new byte[40 + 10 * n];
        void U32(int at, long v) => BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(at), (uint)v);
        long Text(string t)
        {
            long at = rva + o.Length + text.Count;
            text.AddRange([.. Encoding.UTF8.GetBytes(t), 0]);
            return at;
        }
        U32(12, Text(OutputName));
        U32(16, 1);
        U32(20, n);
        U32(24, n);
        U32(28, rva + 40);
        U32(32, rva + names);
        U32(36, rva + ordinals);
        for (int k = 0; k < n; k++)
        {
            U32(40 + 4 * k, Exports[k].Code.Address - Base);
            U32(names + 4 * k, Text(Exports[k].Name));
            BinaryPrimitives.WriteUInt16LittleEndian(o.AsSpan(ordinals + 2 * k), (ushort)k);
        }
        return [.. o, .. text];
    }

    /// <summary>A COFF symbol table of the functions, for debuggers.</summary>
    private static byte[] AddCoffSymbols(byte[] file, int pe, IEnumerable<FuncCode> code, long text)
    {
        var o = new MemoryStream();
        var strings = new MemoryStream();
        strings.Write(new byte[4]);
        o.Write(file);
        int count = 0;
        Span<byte> e = stackalloc byte[18];
        foreach (FuncCode c in code)
        {
            e.Clear();
            BinaryPrimitives.WriteInt32LittleEndian(e[4..], (int)strings.Length);
            BinaryPrimitives.WriteInt32LittleEndian(e[8..], (int)(c.Address - text));
            e[12] = 1;
            e[14] = 0x20;
            e[16] = 2;
            o.Write(e);
            strings.Write(Encoding.UTF8.GetBytes(c.Name));
            strings.WriteByte(0);
            count++;
        }
        byte[] names = strings.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(names, names.Length);
        o.Write(names);
        byte[] all = o.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(pe + 12), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(pe + 16), count);
        return all;
    }
}
