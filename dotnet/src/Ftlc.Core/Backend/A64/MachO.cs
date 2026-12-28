using System.Buffers.Binary;
using System.Text;
using Ftlc.Front;
using Ftlc.Support;
using static Ftlc.Backend.A64;

namespace Ftlc.Backend;

/// <summary>Writes a Mach-O program for macOS on ARM64: position-independent, linked with libSystem, with the ad-hoc signature
/// that the system demands.</summary>
public sealed class MachO
{
    private const long Base = 0x1_0000_0000, Page = 0x4000;
    private const int HeaderSize = 4096, StubSize = 12, SignPage = 4096;
    private const uint MinVersion = 11 << 16, SdkVersion = 14 << 16;

    private readonly Dictionary<Var, long> _at = [];
    private readonly Dictionary<Func, FuncCode> _code = [];
    private readonly Dictionary<Func, int> _imports = [];
    private readonly List<Func> _importList = [];
    private readonly List<string> _libraries = ["/usr/lib/libSystem.B.dylib"];
    private readonly List<(int Library, string Name)> _places = [];  // of the imports
    private readonly List<long> _pointers = [];      // what the loader moves with the image
    private long _stubs;

    private sealed record Section(string Name, long Address, long Size, long Offset, int Align = 0, uint Flags = 0);
    private sealed record Segment(string Name, long Address, long Memory, long Offset, long Size, uint Protection, uint Flags, params Section[] Sections);

    /// <summary>A stretch of memory being filled.</summary>
    private sealed class Part(long address)
    {
        public readonly long Address = address;
        public long End = address;
        public byte[] Bytes = [];

        public long Reserve(long size, long align)
        {
            long at = Linker.Align(End, align);
            End = at + size;
            if (End - Address > 1 << 30) throw new CompileError("error: the program's data takes more than 1 GB");
            if (End - Address > Bytes.Length) Array.Resize(ref Bytes, (int)Math.Max(End - Address, Math.Min(2L * Bytes.Length, 1 << 30)));
            return at;
        }

        public Span<byte> this[long at] => Bytes.AsSpan((int)(at - Address));
        public ReadOnlySpan<byte> Filled => Bytes.AsSpan(0, (int)(End - Address));
    }

    public byte[] Link(LinkInput p)
    {
        List<FuncCode> code = [.. p.Code];
        var exports = new List<(string Name, FuncCode Code)>();
        foreach (var (name, f) in p.Exports)
        {
            // The system leaves the upper half of an int undefined; the program's own calls clear it.
            var a = new A64Assembler();
            int ints = 0;
            foreach (CType t in f.Ty.Params) if (!t.IsFloat && ints++ is < 8 and var r && t.Size < 8) a.Put(MovR(false, r, r));
            a.Reloc(0x14000000, RelocKind.Branch26, f, null);
            code.Add(new FuncCode { Name = "__ftl_export." + f.Name, Code = a.Bytes(), Relocs = [.. a.Relocs] });
            exports.Add(("_" + name, code[^1]));
        }
        exports.Sort((x, y) => string.CompareOrdinal(x.Name, y.Name));
        foreach (FuncCode c in code) if (c.Fn != null) _code[c.Fn] = c;
        List<Var> globals = Linker.Reachable(code, p.Extra);
        FuncCode start = Start(p, globals);
        FuncCode[] all = [start, .. code];

        // __TEXT: the code, the stubs of what is imported, constants without addresses in them.
        const long text = Base + HeaderSize;
        long at = text;
        int codeAlign = 16;
        foreach (FuncCode c in all)
        {
            int al = Math.Max(16, c.Fn?.Align ?? 0);
            if (al > Page) throw new CompileError($"error: '{c.Name}' is aligned to more than {Page} bytes");
            codeAlign = Math.Max(codeAlign, al);
            c.Address = at = Linker.Align(at, al);
            at += c.Code.Length;
            foreach (ref readonly CodeReloc r in c.Relocs.AsSpan())
                if (r.Fn?.Resolved is { } f) Import(f);
        }
        foreach (Var v in globals) foreach (Reloc r in v.Relocs) if (r.Fn?.Resolved is { } f) Import(f);
        void Import(Func f)
        {
            if (A64MachineCode.Import(f) is not { } i || _code.ContainsKey(f) || !_imports.TryAdd(f, _importList.Count)) return;
            _importList.Add(f);
            string library = i.Module == "env" ? _libraries[0] : i.Module;
            if (!_libraries.Contains(library)) _libraries.Add(library);
            _places.Add((_libraries.IndexOf(library) + 1, "_" + i.Name));
        }
        long textEnd = at;
        _stubs = Linker.Align(at, 16);
        var fixedData = new Part(_stubs + StubSize * _importList.Count);
        foreach (Var v in globals) if (Linker.ReadOnly(v) && v.Relocs.Count == 0) Place(v, fixedData);

        // __DATA_CONST: the addresses of the imports, constants with addresses. __DATA: the rest; then thread-local
        // variables, the main thread's block, zeros.
        var constants = new Part(Linker.Align(fixedData.End, Page));
        long got = constants.Reserve(8L * _importList.Count, 8);
        foreach (Var v in globals) if (Linker.ReadOnly(v) && v.Relocs.Count > 0) Place(v, constants);
        var data = new Part(Linker.Align(constants.End, Page));
        int tlsAlign = 64;
        foreach (Var v in globals)
            if (v.Tls)
            {
                if (Linker.AlignOf(v) > 4096) throw new CompileError($"error: thread-local '{v.Name}' is aligned to more than 4096 bytes");
                tlsAlign = Math.Max(tlsAlign, Linker.AlignOf(v));
            }
            else if (!Linker.ReadOnly(v) && !Linker.IsZero(v)) Place(v, data);
        long tlsStart = data.Reserve(0, tlsAlign), tlsInitStart = 0;
        foreach (bool zero in (ReadOnlySpan<bool>)[true, false])
            foreach (Var v in globals)
            {
                if (!v.Tls || Linker.IsZero(v) != zero) continue;
                Place(v, data);
                if (!zero && tlsInitStart == 0) tlsInitStart = _at[v];
            }
        long tcb = data.Reserve(64, tlsAlign), tlsSize = tcb - tlsStart, tlsInit = tlsInitStart != 0 ? tcb - tlsInitStart : 0;
        data.Reserve(tlsInit, 1);
        long image = tcb + 64 - (tlsSize - tlsInit), bss = data.End;
        foreach (bool big in (ReadOnlySpan<bool>)[false, true])
            foreach (Var v in globals)
                if (!Linker.ReadOnly(v) && !v.Tls && Linker.IsZero(v) && v.Ty.Size >= 1 << 20 == big)
                {
                    if (Linker.AlignOf(v) > Page) throw new CompileError($"error: '{v.Name}' is aligned to more than {Page} bytes");
                    _at[v] = bss = Linker.Align(bss, Linker.AlignOf(v));
                    bss += Math.Max(Linker.SizeOf(v), 1);
                }

        // What the variables hold.
        Part PartOf(long a) => a >= data.Address ? data : a >= constants.Address ? constants : fixedData;
        void Pointer(long where, long to)
        {
            BinaryPrimitives.WriteInt64LittleEndian(PartOf(where)[where], to);
            _pointers.Add(where);
        }
        long slot = 0;
        foreach (Var v in globals)
        {
            if (v.Runtime && v.Name == "__ftl_tls_slot") slot = _at[v];
            if (Linker.IsZero(v) && !Linker.ReadOnly(v)) continue;
            Span<byte> o = PartOf(_at[v])[_at[v]];
            v.Data?.CopyTo(o);
            foreach (Reloc r in v.Relocs)
            {
                if (r.Minus is { } m)
                {
                    long d = LabelAt(r.Label!) - LabelAt(m) + r.Addend;
                    if (r.Size == 8) BinaryPrimitives.WriteInt64LittleEndian(o[(int)r.Offset..], d);
                    else BinaryPrimitives.WriteInt32LittleEndian(o[(int)r.Offset..], (int)d);
                    continue;
                }
                long a = r.Label is { } l ? LabelAt(l) : r.Fn != null ? AddressOf(r.Fn) : _at[r.Target!.Resolved];
                Pointer(_at[v] + r.Offset, a + r.Addend);
                if (v.Tls) _pointers.Add(_at[v] + r.Offset + 64 + tlsInit);
            }
            if (v.Runtime && v.Name == "__ftl_tls_info")
            {
                Pointer(_at[v], image);
                BinaryPrimitives.WriteInt64LittleEndian(o[8..], tlsSize);
                Pointer(_at[v] + 16, tcb);
                BinaryPrimitives.WriteInt64LittleEndian(o[24..], tlsAlign);
                BinaryPrimitives.WriteInt64LittleEndian(o[32..], tlsInit);
            }
        }
        Pointer(tcb, tcb);
        if (tlsInit > 0) data[tcb - tlsInit][..(int)tlsInit].CopyTo(data[tcb + 64]);
        _pointers.Sort();

        // The file: everything up to __bss lies in it as in memory.
        long dataSize = Linker.Align(data.End, Page) - data.Address, memoryEnd = Linker.Align(bss, Page);
        var file = new ByteWriter((int)(data.Address - Base + dataSize) + (1 << 16));
        Span<byte> mapped = file.Take((int)(data.Address - Base + dataSize));
        foreach (FuncCode c in all)
        {
            Span<byte> o = mapped.Slice((int)(c.Address - Base), c.Code.Length);
            c.Code.CopyTo(o);
            foreach (ref readonly CodeReloc r in c.Relocs.AsSpan())
            {
                if (r.Kind is RelocKind.SlotPage or RelocKind.SlotLow)
                    A64BackEnd.Relocate(o, r with { Kind = r.Kind == RelocKind.SlotPage ? RelocKind.Page : RelocKind.LowScaled }, slot, c.Address + r.At, tcb);
                else
                    A64BackEnd.Relocate(o, r, r.Fn != null ? AddressOf(r.Fn) : r.Sym != null ? _at[r.Sym.Resolved] : tcb, c.Address + r.At, tcb);
            }
        }
        for (int k = 0; k < _importList.Count; k++)
        {
            Span<byte> o = mapped[(int)(_stubs + StubSize * k - Base)..];
            BinaryPrimitives.WriteUInt32LittleEndian(o, Adrp(16));
            BinaryPrimitives.WriteUInt32LittleEndian(o[4..], Mem(3, 1, false, 16, 16, 0));
            BinaryPrimitives.WriteUInt32LittleEndian(o[8..], JumpR(16));
            A64BackEnd.Relocate(o, new CodeReloc { Kind = RelocKind.Page }, got + 8 * k, _stubs + StubSize * k, 0);
            A64BackEnd.Relocate(o, new CodeReloc { At = 4, Kind = RelocKind.LowScaled }, got + 8 * k, 0, 0);
        }
        foreach (Part part in (ReadOnlySpan<Part>)[fixedData, constants, data]) part.Filled.CopyTo(mapped[(int)(part.Address - Base)..]);

        var segments = new List<Segment>
        {
            new("__PAGEZERO", 0, Base, 0, 0, 0, 0),
            new("__TEXT", Base, constants.Address - Base, 0, constants.Address - Base, 5, 0,
                new("__text", text, textEnd - text, HeaderSize, int.TrailingZeroCount(codeAlign), 0x80000400),
                new("__stubs", _stubs, fixedData.Address - _stubs, _stubs - Base, 2, 0x80000400),
                new("__const", fixedData.Address, fixedData.End - fixedData.Address, fixedData.Address - Base)),
            new("__DATA_CONST", constants.Address, data.Address - constants.Address, constants.Address - Base, data.Address - constants.Address, 3, 0x10,
                new Section("__const", constants.Address, constants.End - constants.Address, constants.Address - Base, 3)),
            new("__DATA", data.Address, memoryEnd - data.Address, data.Address - Base, dataSize, 3, 0,
                new("__data", data.Address, data.End - data.Address, data.Address - Base, 3),
                new("__bss", data.End, bss - data.End, 0, 0, 1)),
        };

        // __LINKEDIT: what the loader and the debuggers read.
        var symbols = new ByteWriter();
        var strings = new ByteWriter();
        strings.U8(0);
        int locals = 0;
        void Symbol(string name, byte type, byte section, ushort desc, long value)
        {
            symbols.U32((uint)strings.Count);
            symbols.U8(type);
            symbols.U8(section);
            symbols.U16(desc);
            symbols.U64((ulong)value);
            strings.Text("_" + name);
        }
        if (p.Symbols)
        {
            foreach (FuncCode c in all) { Symbol(c.Name, 0x0E, 1, 0, c.Address); locals++; }
            foreach (Var v in globals)
            {
                if (v.Tls || v.IsString || v.Name.Length == 0) continue;
                long a = _at[v];
                Symbol(v.Name, 0x0E, (byte)(a >= data.End ? 6 : a >= data.Address ? 5 : a >= constants.Address ? 4 : 3), 0, a);
                locals++;
            }
        }
        foreach (var (library, name) in _places) Symbol(name[1..], 1, 0, (ushort)(library << 8), 0);

        long linkAt = file.Count;
        (uint At, uint Size) Blob(ByteWriter w)
        {
            file.Align(8);
            uint o = (uint)file.Count;
            file.Bytes(w.Written);
            return (o, (uint)w.Count);
        }
        var rebase = Blob(Rebase(segments));
        var bind = Blob(Bind());
        var trie = new List<byte>();
        if (exports.Count > 0) ExportNode(trie, exports.ConvertAll(x => (x.Name, (ulong)(x.Code.Address - Base))), 0);
        var exported = new ByteWriter();
        exported.Bytes([.. trie]);
        var export = exports.Count > 0 ? Blob(exported) : (At: 0, Size: 0);
        var symbolTable = Blob(symbols);
        var stringTable = Blob(strings);
        file.Align(16);
        int signAt = file.Count, pages = (signAt + SignPage - 1) / SignPage;
        byte[] ident = Encoding.UTF8.GetBytes(p.OutputName);
        int hashAt = 88 + ident.Length + 1, signSize = (int)Linker.Align(20 + hashAt + 32L * pages, 16);
        segments.Add(new("__LINKEDIT", memoryEnd, Linker.Align(signAt + signSize - linkAt, Page), linkAt, signAt + signSize - linkAt, 1, 0));

        var commands = new ByteWriter();
        foreach (Segment s in segments) Command(commands, s);
        uint imports = (uint)_importList.Count, n = (uint)locals;
        commands.U32s([0x80000022, 48, rebase.At, rebase.Size, bind.At, bind.Size, 0, 0, 0, 0, export.At, export.Size]);
        commands.U32s([2, 24, symbolTable.At, n + imports, stringTable.At, stringTable.Size]);
        commands.U32s([0xB, 80, 0, n, n, 0, n, imports, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        Command(commands, 0xE, [], "/usr/lib/dyld");
        int uuid = 32 + commands.Count + 8;
        commands.U32s([0x1B, 24, 0, 0, 0, 0]);
        commands.U32s([0x32, 24, 1, MinVersion, SdkVersion, 0]);
        commands.U32s([0x80000028, 24, HeaderSize, 0, 0, 0]);
        foreach (string library in _libraries) Command(commands, 0xC, [2, 0x10000, 0x10000], library);
        commands.U32s([0x1D, 16, (uint)signAt, (uint)signSize]);
        var head = new ByteWriter();
        head.U32s([0xFEEDFACF, 0x0100000C, 0, 2, (uint)(segments.Count + 8 + _libraries.Count), (uint)commands.Count, 0x200085, 0]);
        head.Bytes(commands.Written);
        if (head.Count > HeaderSize) throw new CompileError("error: the names of the libraries that functions are imported from are too long");
        head.Written.CopyTo(file.Written);

        // The signature: the hash of each page. The identity in the first one comes from the hashes without it.
        var hashes = new byte[32 * pages];
        byte[] raw = file.Buffer;
        void Hash(int k) => Sha256.Hash(raw.AsSpan(SignPage * k, Math.Min(SignPage, signAt - SignPage * k)), hashes.AsSpan(32 * k));
        for (int k = 0; k < pages; k++) Hash(k);
        Span<byte> id = stackalloc byte[32];
        Sha256.Hash(hashes, id);
        id[6] = (byte)(id[6] & 0x0F | 0x40);
        id[8] = (byte)(id[8] & 0x3F | 0x80);
        id[..16].CopyTo(raw.AsSpan(uuid));
        Hash(0);
        file.U32sBig([0xFADE0CC0, (uint)(20 + hashAt + hashes.Length), 1, 0, 20]);
        file.U32sBig([0xFADE0C02, (uint)(hashAt + hashes.Length), 0x20400, 0x20002, (uint)hashAt, 88, 0, (uint)pages, (uint)signAt, 0x2002000C, 0, 0, 0, 0,
            0, 0, 0, 0, 0, (uint)(constants.Address - Base), 0, 1]);
        file.Bytes(ident);
        file.U8(0);
        file.Bytes(hashes);
        file.Align(16);
        return file.Written.ToArray();
    }

    private void Place(Var v, Part to)
    {
        if (Linker.AlignOf(v) > Page) throw new CompileError($"error: '{v.Name}' is aligned to more than {Page} bytes");
        _at[v] = to.Reserve(Math.Max(Linker.SizeOf(v), 1), Linker.AlignOf(v));
    }

    private long LabelAt(LabelDef l) => _code[l.Owner!].Address + _code[l.Owner!].Labels[l.AddrId];

    private long AddressOf(Func f)
    {
        f = f.Resolved;
        return _code.TryGetValue(f, out FuncCode? c) ? c.Address
            : _imports.TryGetValue(f, out int k) ? _stubs + StubSize * k : throw new CompileError($"error: undefined function '{f.Name}'");
    }

    /// <summary>The entry, which the system calls as main(argc, argv, envp).</summary>
    private static FuncCode Start(LinkInput p, List<Var> globals)
    {
        var a = new A64Assembler();
        for (int k = 0; k < 3; k++) a.Put(MovR(true, 19 + k, k));
        a.Put([Movz(true, Fp, 0), Movz(true, Lr, 0)]);
        foreach (Var v in globals)
            if (v.Name is "environ" or "__ftl_envp" && v.Ty.Size == 8 && !v.Static)
            {
                a.Address(9, null, v, 0);
                a.Put(Mem(3, 0, false, 2, 9, 0));
            }
        a.Address(0, null, null, 0);
        a.Put([MovR(true, 1, 19), MovR(true, 2, 20)]);
        a.Call(p.Runtime("__ftl_host_init"));
        for (int k = 0; k < 3; k++) a.Put(MovR(true, k, 19 + k));
        a.Call(p.Main);
        a.Call(p.Exit);
        a.Put(Udf);
        return new FuncCode { Name = "_start", Code = a.Bytes(), Relocs = [.. a.Relocs] };
    }

    private static void Name(ByteWriter w, string s)
    {
        Span<byte> name = stackalloc byte[16];
        name.Clear();
        Encoding.ASCII.GetBytes(s, name);
        w.Bytes(name);
    }

    private static void Command(ByteWriter w, Segment s)
    {
        w.U32s([0x19, (uint)(72 + 80 * s.Sections.Length)]);
        Name(w, s.Name);
        foreach (long v in (ReadOnlySpan<long>)[s.Address, s.Memory, s.Offset, s.Size]) w.U64((ulong)v);
        w.U32s([s.Protection, s.Protection, (uint)s.Sections.Length, s.Flags]);
        foreach (Section x in s.Sections)
        {
            Name(w, x.Name);
            Name(w, s.Name);
            w.U64((ulong)x.Address);
            w.U64((ulong)x.Size);
            w.U32s([(uint)x.Offset, (uint)x.Align, 0, 0, x.Flags, 0, 0, 0]);
        }
    }

    private static void Command(ByteWriter w, uint command, ReadOnlySpan<uint> fields, string text)
    {
        int at = 12 + 4 * fields.Length, size = (at + text.Length + 8) & ~7, end = w.Count + size;
        w.U32s([command, (uint)size, (uint)at]);
        w.U32s(fields);
        w.Text(text);
        w.Take(end - w.Count);
    }

    private ByteWriter Rebase(List<Segment> segments)
    {
        var w = new ByteWriter();
        w.U8(0x11);
        for (int i = 0, n; i < _pointers.Count; i += n)
        {
            for (n = 1; i + n < _pointers.Count && _pointers[i + n] == _pointers[i] + 8 * n;) n++;
            int s = segments.FindIndex(x => _pointers[i] < x.Address + x.Memory);
            w.U8((byte)(0x20 | s));
            w.Uleb((ulong)(_pointers[i] - segments[s].Address));
            w.U8(0x60);
            w.Uleb((ulong)n);
        }
        w.U8(0);
        return w;
    }

    /// <summary>A node of the tree of exported names, sorted ones that start alike, and what is below it.</summary>
    private static void ExportNode(List<byte> o, List<(string Name, ulong At)> names, int depth)
    {
        static void Three(List<byte> to, int at, int v) { for (int k = 0; k < 3; k++) to[at + k] = (byte)((v >> 7 * k & 127) | (k < 2 ? 128 : 0)); }
        int first = 0;
        var leaf = new ByteWriter();
        if (names[0].Name.Length == depth) { leaf.U8(0); leaf.Uleb(names[0].At); first = 1; }
        o.Add((byte)leaf.Count);
        o.AddRange(leaf.Written);
        int count = o.Count;
        o.Add(0);
        var below = new List<(int At, int From, int To)>();
        for (int k = first, n; k < names.Count; k = n)
        {
            for (n = k + 1; n < names.Count && names[n].Name[depth] == names[k].Name[depth];) n++;
            o.AddRange([(byte)names[k].Name[depth], 0]);
            below.Add((o.Count, k, n));
            o.AddRange([0, 0, 0]);
            o[count]++;
        }
        foreach (var (at, from, to) in below)
        {
            Three(o, at, o.Count);
            ExportNode(o, names.GetRange(from, to - from), depth + 1);
        }
    }

    /// <summary>The imports, in the order of their places at the start of __DATA_CONST.</summary>
    private ByteWriter Bind()
    {
        var w = new ByteWriter();
        w.U8(0x51);
        w.U8(0x72);
        w.Uleb(0);
        foreach (var (library, name) in _places)
        {
            if (library < 16) w.U8((byte)(0x10 | library)); else { w.U8(0x20); w.Uleb((ulong)library); }
            w.U8(0x40);
            w.Text(name);
            w.U8(0x90);
        }
        w.U8(0);
        return w;
    }
}
