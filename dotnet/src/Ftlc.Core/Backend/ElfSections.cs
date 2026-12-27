using System.Buffers.Binary;
using System.Text;
using Ftlc.Front;

namespace Ftlc.Backend;

/// <summary>Where the parts of a linked program are, in memory and in its file.</summary>
public readonly record struct ImageLayout(long TextStart, long TextEnd, long TextOff, long RoStart, long RoEnd, long RoOff, long RwStart, long RwEnd, long BssEnd, long RwOff);

/// <summary>Bytes in little-endian order, for the tables that debuggers read.</summary>
public sealed class ByteSink
{
    private byte[] _b = new byte[1024];
    public int Length { get; private set; }
    public ReadOnlySpan<byte> Span => _b.AsSpan(0, Length);

    private Span<byte> Room(int n)
    {
        if (Length + n > _b.Length) Array.Resize(ref _b, Math.Max(_b.Length * 2, Length + n));
        Length += n;
        return _b.AsSpan(Length - n, n);
    }

    public void U8(int v) => Room(1)[0] = (byte)v;
    public void U16(int v) => BinaryPrimitives.WriteUInt16LittleEndian(Room(2), (ushort)v);
    public void I32(long v) => BinaryPrimitives.WriteInt32LittleEndian(Room(4), unchecked((int)v));
    public void I64(long v) => BinaryPrimitives.WriteInt64LittleEndian(Room(8), v);
    public void Bytes(ReadOnlySpan<byte> v) => v.CopyTo(Room(v.Length));
    public void Text(string s) { int n = Encoding.UTF8.GetByteCount(s); Encoding.UTF8.GetBytes(s, Room(n)); U8(0); }

    public void Uleb(ulong v)
    {
        for (; v >= 128; v >>= 7) U8((int)(v & 127 | 128));
        U8((int)v);
    }

    public void Sleb(long v)
    {
        while (true)
        {
            int b = (int)(v & 127);
            v >>= 7;
            if ((v == 0 && (b & 64) == 0) || (v == -1 && (b & 64) != 0)) { U8(b); return; }
            U8(b | 128);
        }
    }

    public void Pad(int a) { while (Length % a != 0) U8(0); }
    public void Patch32(int at, long v) => BinaryPrimitives.WriteInt32LittleEndian(_b.AsSpan(at), unchecked((int)v));
}

/// <summary>Sections after a program's segments: symbols, and what else is given. Nothing of it is loaded.</summary>
public static class ElfSections
{
    public static byte[] Append(byte[] file, in ImageLayout l, IEnumerable<FuncCode> code, IEnumerable<(Var V, long At)> globals, IReadOnlyList<(string Name, byte[] Data)> more)
    {
        const int Text = 1, Data = 2, Bss = 3, Strings = 5, Ro = 6;
        var syms = new List<(string Name, int Type, int Section, long At, long Size)>();
        foreach (FuncCode c in code) syms.Add((c.Name, 2, Text, c.Address, c.Code.Length));
        foreach (var (v, at) in globals)
            if (!v.Tls && v.Name.Length > 0 && v.Name[0] != '.')
                syms.Add((v.LinkName, 1, at < l.RoEnd ? Ro : at < l.RwEnd ? Data : Bss, at, Linker.SizeOf(v)));
        var uses = new Dictionary<string, int>();
        foreach (var s in syms) uses[s.Name] = uses.GetValueOrDefault(s.Name) + 1;

        var o = new ByteSink();
        o.Bytes(file);
        o.Pad(8);
        var names = new ByteSink();
        names.U8(0);
        int symAt = o.Length, locals = 1;
        o.Bytes(stackalloc byte[24]);
        foreach (bool local in (ReadOnlySpan<bool>)[true, false])
            foreach (var (name, type, section, at, size) in syms)
            {
                if (uses[name] > 1 != local) continue;
                if (local) locals++;
                o.I32(names.Length);
                o.U8((local ? 0 : 0x10) | type);
                o.U8(0);
                o.U16(section);
                o.I64(at);
                o.I64(size);
                names.Text(name);
            }
        int symSize = o.Length - symAt, strAt = o.Length;
        o.Bytes(names.Span);
        var at2 = new int[more.Count];
        for (int k = 0; k < at2.Length; k++) { at2[k] = o.Length; o.Bytes(more[k].Data); }

        var titles = new ByteSink();
        titles.U8(0);
        int Title(string s) { int n = titles.Length; titles.Text(s); return n; }
        int text = Title(".text"), data = Title(".data"), bss = Title(".bss"), sym = Title(".symtab"), str = Title(".strtab"), ro = Title(".rodata");
        int[] extra = [.. more.Select(m => Title(m.Name))];
        int shstr = Title(".shstrtab"), shstrAt = o.Length;
        o.Bytes(titles.Span);
        o.Pad(8);
        int table = o.Length;
        void Section(int name, int type, long flags, long addr, long off, long size, int link, int info, long align, long entry)
        {
            o.I32(name); o.I32(type); o.I64(flags); o.I64(addr); o.I64(off); o.I64(size); o.I32(link); o.I32(info); o.I64(align); o.I64(entry);
        }
        Section(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        Section(text, 1, 6, l.TextStart, l.TextOff, l.TextEnd - l.TextStart, 0, 0, 16, 0);
        Section(data, 1, 3, l.RwStart, l.RwOff, l.RwEnd - l.RwStart, 0, 0, 8, 0);
        Section(bss, 8, 3, l.RwEnd, l.RwOff + l.RwEnd - l.RwStart, l.BssEnd - l.RwEnd, 0, 0, 8, 0);
        Section(sym, 2, 0, 0, symAt, symSize, Strings, locals, 8, 24);
        Section(str, 3, 0, 0, strAt, names.Length, 0, 0, 1, 0);
        Section(ro, 1, 2, l.RoStart, l.RoOff, l.RoEnd - l.RoStart, 0, 0, 8, 0);
        for (int k = 0; k < extra.Length; k++) Section(extra[k], 1, 0, 0, at2[k], more[k].Data.Length, 0, 0, 1, 0);
        Section(shstr, 3, 0, 0, shstrAt, titles.Length, 0, 0, 1, 0);
        byte[] all = o.Span.ToArray();
        BinaryPrimitives.WriteInt64LittleEndian(all.AsSpan(40), table);
        BinaryPrimitives.WriteUInt16LittleEndian(all.AsSpan(60), (ushort)(8 + extra.Length));
        BinaryPrimitives.WriteUInt16LittleEndian(all.AsSpan(62), (ushort)(7 + extra.Length));
        return all;
    }
}
