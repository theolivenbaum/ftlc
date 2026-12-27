using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Ftlc.Support;

/// <summary>Names and literal spellings as small integers. Bytes live in one growing buffer; lookups allocate nothing.</summary>
public sealed class Interner
{
    private byte[] _text;
    private int _used;
    private Entry[] _entries;
    private int[] _table;   // open addressing: entry index + 1
    private int _count;

    private readonly record struct Entry(int Offset, int Length, uint Hash);

    public Interner()
    {
        _text = new byte[1 << 16];
        _entries = new Entry[4096];
        _table = new int[8192];
    }

    /// <summary>A private copy of <paramref name="seed"/>: same ids for everything interned so far.</summary>
    public Interner(Interner seed)
    {
        // With room for the program's own.
        _text = new byte[Math.Max(seed._text.Length, seed._used + (1 << 15))];
        seed._text.AsSpan(0, seed._used).CopyTo(_text);
        _entries = new Entry[Math.Max(seed._entries.Length, seed._count + 2048)];
        seed._entries.AsSpan(0, seed._count).CopyTo(_entries);
        _table = (int[])seed._table.Clone();
        _used = seed._used;
        _count = seed._count;
        if (seed._spellings != null) _spellings = seed._spellings.ToDictionary(p => p.Key, p => p.Value.ToList());
    }

    internal Interner(Front.ImageReader r)
    {
        _text = r.Raw<byte>();
        _entries = r.Raw<Entry>();
        _table = r.Raw<int>();
        _used = _text.Length;
        _count = _entries.Length;
    }

    internal void Save(Front.ImageWriter w)
    {
        w.Raw<byte>(_text.AsSpan(0, _used));
        w.Raw<Entry>(_entries.AsSpan(0, _count));
        w.Raw<int>(_table);
    }

    public int Count => _count;

    private Dictionary<int, List<int>>? _spellings;

    /// <summary>Notes a spelling of a name with \u in it: its number, from 1. Of more than 7 the last ones share one.</summary>
    public int Spelling(int name, ReadOnlySpan<byte> text)
    {
        int id = Intern(text);
        List<int> l = CollectionsMarshal.GetValueRefOrAddDefault(_spellings ??= [], name, out _) ??= [];
        int k = l.IndexOf(id);
        if (k < 0 && l.Count == 7) return 7;
        if (k < 0) { l.Add(id); k = l.Count - 1; }
        return k + 1;
    }

    public int Spelled(int name, int spelling) => _spellings![name][spelling - 1];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Hash(ReadOnlySpan<byte> s)
    {
        uint h = (uint)s.Length * 0x9E3779B1u;
        while (s.Length >= 4)
        {
            h = BitOperations.Crc32C(h, Unsafe.ReadUnaligned<uint>(in s[0]));
            s = s[4..];
        }
        foreach (byte b in s) h = BitOperations.Crc32C(h, b);
        return h * 0x9E3779B1u ^ h >> 15;
    }

    public int Intern(ReadOnlySpan<byte> s)
    {
        uint h = Hash(s);
        int mask = _table.Length - 1;
        for (int k = (int)h & mask; ; k = (k + 1) & mask)
        {
            int e = _table[k];
            if (e == 0) return Add(s, h, k);
            ref readonly Entry x = ref _entries[e - 1];
            if (x.Hash == h && _text.AsSpan(x.Offset, x.Length).SequenceEqual(s)) return e - 1;
        }
    }

    /// <summary>The id of a name that is known already; -1: it is not.</summary>
    public int Find(ReadOnlySpan<byte> s)
    {
        uint h = Hash(s);
        int mask = _table.Length - 1;
        for (int k = (int)h & mask; ; k = (k + 1) & mask)
        {
            int e = _table[k];
            if (e == 0) return -1;
            ref readonly Entry x = ref _entries[e - 1];
            if (x.Hash == h && _text.AsSpan(x.Offset, x.Length).SequenceEqual(s)) return e - 1;
        }
    }

    public int Intern(string s)
    {
        int max = Encoding.UTF8.GetMaxByteCount(s.Length);
        Span<byte> buf = max <= 256 ? stackalloc byte[max] : new byte[max];
        return Intern(buf[..Encoding.UTF8.GetBytes(s, buf)]);
    }

    private int Add(ReadOnlySpan<byte> s, uint h, int slot)
    {
        if (_used + s.Length > _text.Length) Array.Resize(ref _text, Math.Max(_text.Length * 2, _used + s.Length));
        if (_count == _entries.Length) Array.Resize(ref _entries, _count * 2);
        s.CopyTo(_text.AsSpan(_used));
        _entries[_count] = new Entry(_used, s.Length, h);
        _used += s.Length;
        _table[slot] = ++_count;
        if (_count * 2 > _table.Length) Rehash();
        return _count - 1;
    }

    private void Rehash()
    {
        var t = new int[_table.Length * 2];
        for (int e = 0; e < _count; e++)
        {
            int k = (int)_entries[e].Hash & (t.Length - 1);
            while (t[k] != 0) k = (k + 1) & (t.Length - 1);
            t[k] = e + 1;
        }
        _table = t;
    }

    public ReadOnlySpan<byte> Bytes(int id) => _text.AsSpan(_entries[id].Offset, _entries[id].Length);
    public string Name(int id) => Encoding.UTF8.GetString(Bytes(id));
}
