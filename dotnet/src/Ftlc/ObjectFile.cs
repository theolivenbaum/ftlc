using System.Buffers.Binary;
using System.Text;
using Ftlc.Support;

namespace Ftlc.Cli;

/// <summary>What -c keeps of a source: its text, its headers' and the options that it depends on. The compilation happens at the
/// link, over all units at once, as in the original (whose object files are of another format).</summary>
public sealed record Unit
{
    public required string Path { get; init; }
    public required byte[] Text { get; init; }
    public Dictionary<string, byte[]> Files { get; init; } = [];
    public IReadOnlyList<string> IncludeDirs { get; init; } = [];
    public int QuoteCount { get; init; }
    public int SystemFrom { get; init; }
    public IReadOnlyList<string> Defines { get; init; } = [];
    public IReadOnlyList<string> Forced { get; init; } = [];
    public string Target { get; init; } = Ftlc.Target.Current.Name;
    public int Level { get; init; }
    public bool ForSize { get; init; }
    public bool OldC { get; init; }
    public int StdC { get; init; } = 202311;
    public bool Cxx { get; init; }
    public int StdCxx { get; init; } = 2023;
    public int Contracts { get; init; }
    /// <summary>The options that the link must know: see <see cref="Driver"/>.</summary>
    public IReadOnlyList<string> Flags { get; init; } = [];
    public IReadOnlyList<string> Defined { get; init; } = [];
    public IReadOnlyList<string> Undefined { get; init; } = [];

    public CommandLine Options { get => field ??= CommandLine.Parse([.. Flags, "--target=" + Target, "x.c"]); }

    public Source Source => new(Path, Text)
    {
        Unit = new UnitOptions
        {
            IncludeDirs = IncludeDirs, QuoteCount = QuoteCount, SystemFrom = SystemFrom, Defines = Defines, Forced = Forced, OldC = OldC,
            Cxx = Cxx, StdCxx = StdCxx, Contracts = Contracts, StdC = StdC, Gnu89Inline = Options.Gnu89Inline, Common = Options.Common, PrefixMap = Options.PrefixMap, Files = new StoredFiles(Files),
        },
    };
}

/// <summary>An ELF object with the unit in a section, and its names in a symbol table, for nm and for the index of an archive.</summary>
public static class ObjectFile
{
    private static readonly byte[] Magic = "ftlc-cs-unit 1\n"u8.ToArray();
    private const string Section = ".ftlc.unit";

    // ---- the unit as bytes: fields of a name, a length and a value ----

    private static byte[] Encode(Unit u)
    {
        using var m = new MemoryStream();
        m.Write(Magic);
        void Bytes(string key, ReadOnlySpan<byte> v) { m.Write(Encoding.UTF8.GetBytes($"{key} {v.Length}\n")); m.Write(v); m.WriteByte((byte)'\n'); }
        void Text(string key, string v) => Bytes(key, Encoding.UTF8.GetBytes(v));
        void List(string key, IEnumerable<string> l) { foreach (string s in l) Text(key, s); }
        Text("path", u.Path);
        Text("target", u.Target);
        Text("mode", $"{u.QuoteCount} {u.SystemFrom} {u.Level} {(u.OldC ? 1 : 0)} {u.StdC} {(u.Cxx ? 1 : 0)} {u.StdCxx} {u.Contracts} {(u.ForSize ? 1 : 0)}");
        List("incdir", u.IncludeDirs);
        List("define", u.Defines);
        List("forced", u.Forced);
        List("flag", u.Flags);
        List("def", u.Defined);
        List("undef", u.Undefined);
        foreach (var (p, t) in u.Files) { Text("file", p); Bytes("text", t); }
        Bytes("source", u.Text);
        return m.ToArray();
    }

    private static Unit? Decode(ReadOnlySpan<byte> b, TextPool texts)
    {
        if (!b.StartsWith(Magic)) return null;
        b = b[Magic.Length..];
        List<string> dirs = [], defines = [], forced = [], flags = [], defs = [], undefs = [];
        var files = new Dictionary<string, byte[]>();
        string path = "", target = "", file = "";
        byte[] source = [];
        int[] mode = new int[9];
        while (b.Length > 0)
        {
            int sp = b.IndexOf((byte)' '), nl = b.IndexOf((byte)'\n');
            if (sp < 0 || nl < sp || !int.TryParse(b[(sp + 1)..nl], out int n) || n < 0 || nl + 1 + n >= b.Length) return null;
            string key = Encoding.UTF8.GetString(b[..sp]);
            ReadOnlySpan<byte> v = b.Slice(nl + 1, n);
            b = b[(nl + 2 + n)..];
            string s = key is "text" or "source" ? "" : Encoding.UTF8.GetString(v);
            switch (key)
            {
                case "path": path = s; break;
                case "target": target = s; break;
                case "mode":
                    string[] w = s.Split(' ');
                    for (int k = 0; k < mode.Length && k < w.Length; k++) if (!int.TryParse(w[k], out mode[k])) return null;
                    break;
                case "incdir": dirs.Add(s); break;
                case "define": defines.Add(s); break;
                case "forced": forced.Add(s); break;
                case "flag": flags.Add(s); break;
                case "def": defs.Add(s); break;
                case "undef": undefs.Add(s); break;
                case "file": file = s; break;
                case "text": files[file] = texts.Share(v); break;
                case "source": source = texts.Share(v); break;
            }
        }
        return new Unit
        {
            Path = path, Text = source, Files = files, IncludeDirs = dirs, QuoteCount = mode[0], SystemFrom = mode[1], Level = mode[2], ForSize = mode.Length > 8 && mode[8] != 0, OldC = mode[3] != 0,
            StdC = mode[4], Cxx = mode[5] != 0, StdCxx = mode[6], Contracts = mode[7], Defines = defines, Forced = forced, Flags = flags, Defined = defs, Undefined = undefs, Target = target,
        };
    }

    // ---- ELF ----

    public static byte[] Write(Unit u)
    {
        byte[] unit = Encode(u);
        var strings = new MemoryStream();
        strings.WriteByte(0);
        var symbols = new MemoryStream(new byte[24 * (1 + u.Defined.Count + u.Undefined.Count)]);
        symbols.Position = 24;
        Span<byte> e = stackalloc byte[24];
        foreach (var (name, defined) in u.Defined.Select(n => (n, true)).Concat(u.Undefined.Select(n => (n, false))))
        {
            e.Clear();
            BinaryPrimitives.WriteInt32LittleEndian(e, (int)strings.Length);
            e[4] = 0x10;                        // global
            e[6] = (byte)(defined ? 1 : 0);     // in the unit's section, or undefined
            strings.Write(Encoding.UTF8.GetBytes(name + "\0"));
            symbols.Write(e);
        }
        byte[] names = Encoding.ASCII.GetBytes($"\0{Section}\0.symtab\0.strtab\0.shstrtab\0.note.GNU-stack\0");
        byte[] sym = symbols.ToArray(), str = strings.ToArray();
        int NameOf(string n) => names.AsSpan().IndexOf(Encoding.ASCII.GetBytes(n + "\0"));
        (string Name, uint Type, byte[] Data, int Link, int Info, int Entry)[] sections =
            [(Section, 1, unit, 0, 0, 0), (".symtab", 2, sym, 3, 1, 24), (".strtab", 3, str, 0, 0, 0), (".shstrtab", 3, names, 0, 0, 0), (".note.GNU-stack", 1, [], 0, 0, 0)];
        long at = 64;
        var offsets = new long[sections.Length];
        for (int k = 0; k < sections.Length; k++) { offsets[k] = at; at = (at + sections[k].Data.Length + 7) & ~7; }
        var o = new byte[at + 64 * (sections.Length + 1)];
        "\u007fELF\x02\x01\x01"u8.CopyTo(o);
        void W16(long p, int v) => BinaryPrimitives.WriteUInt16LittleEndian(o.AsSpan((int)p), (ushort)v);
        void W32(long p, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan((int)p), v);
        void W64(long p, long v) => BinaryPrimitives.WriteInt64LittleEndian(o.AsSpan((int)p), v);
        W16(16, 1); W16(18, Ftlc.Target.Current.Arch == Arch.A64 ? 183 : 62); W32(20, 1); W64(40, at); W16(52, 64); W16(58, 64); W16(60, sections.Length + 1); W16(62, 4);
        for (int k = 0; k < sections.Length; k++)
        {
            var s = sections[k];
            s.Data.CopyTo(o, offsets[k]);
            long h = at + 64 * (k + 1);
            W32(h, (uint)NameOf(s.Name)); W32(h + 4, s.Type); W64(h + 8, k == 0 ? 2 : 0); W64(h + 24, offsets[k]); W64(h + 32, s.Data.Length); W32(h + 40, (uint)s.Link); W32(h + 44, (uint)s.Info);
            W64(h + 48, s.Type == 2 ? 8 : 1); W64(h + 56, s.Entry);
        }
        return o;
    }

    /// <summary>The unit in an object file; null when it is not one of this compiler.</summary>
    public static Unit? Read(ReadOnlySpan<byte> b, TextPool texts)
    {
        if (b.Length < 64 || !b.StartsWith("\u007fELF\x02\x01"u8)) return null;
        long table = BinaryPrimitives.ReadInt64LittleEndian(b[40..]);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(b[60..]);
        for (int k = 1; k < count; k++)
        {
            long h = table + 64L * k;
            if (h < 0 || h + 64 > b.Length) return null;
            long at = BinaryPrimitives.ReadInt64LittleEndian(b[(int)(h + 24)..]), n = BinaryPrimitives.ReadInt64LittleEndian(b[(int)(h + 32)..]);
            if (at < 0 || n < 0 || at + n > b.Length) continue;
            if (Decode(b.Slice((int)at, (int)n), texts) is { } u) return u;
        }
        return null;
    }

    /// <summary>The members of an archive (of ar): their names and bytes.</summary>
    public static List<(string Name, byte[] Data)>? Members(byte[] b)
    {
        if (!b.AsSpan().StartsWith("!<arch>\n"u8)) return null;
        var l = new List<(string, byte[])>();
        string longNames = "";
        for (int at = 8; at + 60 <= b.Length;)
        {
            string h = Encoding.Latin1.GetString(b, at, 60), name = h[..16].TrimEnd();
            if (!int.TryParse(h.AsSpan(48, 10).Trim(), out int n) || n < 0 || at + 60 + n > b.Length) return null;
            byte[] data = b[(at + 60)..(at + 60 + n)];
            at += 60 + n + (n & 1);
            if (name is "/" or "/SYM64/") continue;
            if (name == "//") { longNames = Encoding.UTF8.GetString(data); continue; }
            if (name.StartsWith('/') && int.TryParse(name.AsSpan(1), out int from) && from < longNames.Length) name = longNames[from..].Split('\n')[0];
            l.Add((name.TrimEnd('/'), data));
        }
        return l;
    }
}
