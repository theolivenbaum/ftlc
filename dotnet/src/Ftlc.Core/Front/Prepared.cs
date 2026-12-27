using System.Runtime.InteropServices;
using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>The runtime and the C++ library as the lexer and preprocessor leave them, made when the driver is built
/// (tools/Ftlc.Image) and part of it: a compilation then begins with reading some megabytes instead of lexing them.
/// Without it everything is made from the sources, with the same result.</summary>
public static class Prepared
{
    /// <summary>Set by the driver: the stream of an image by name, null when there is none.</summary>
    public static Func<string, Stream?>? Source { get; set; }

    /// <summary>The image's bytes, when it is for the target of this compilation.</summary>
    internal static ImageReader? Open(string name) =>
        Target.Current == Target.X64Linux && BitConverter.IsLittleEndian && Source?.Invoke(name) is { } s ? new ImageReader(s) : null;

    /// <summary>Writes the images, for the build.</summary>
    public static void Write(string dir)
    {
        using (FileStream f = File.Create(Path.Combine(dir, "runtime"))) RuntimeSource.Instance.Save(new ImageWriter(f));
        using (FileStream f = File.Create(Path.Combine(dir, "library"))) Library.Instance.Save(new ImageWriter(f));
    }
}

internal sealed class ImageWriter(Stream s)
{
    public void Raw<T>(ReadOnlySpan<T> v) where T : unmanaged { Int(v.Length); s.Write(MemoryMarshal.AsBytes(v)); }

    public void Int(int v) => s.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<int>(in v)));

    public void Text(string v) => Raw<byte>(System.Text.Encoding.UTF8.GetBytes(v));

    /// <summary>Tokens, most of them in four to six bytes: kind, flags, name and distance as numbers of variable length.</summary>
    public void Tokens(ReadOnlySpan<Token> t)
    {
        var b = new List<byte>(t.Length * 6);
        int at = 0, count = 0;
        List<int> starts = [], before = [];      // of each piece
        foreach (ref readonly Token x in t)
        {
            if (count++ % TokenStore.Piece == 0) { starts.Add(b.Count); before.Add(at); }
            b.Add((byte)x.Kind);
            b.Add((byte)x.Flags);
            Number((uint)(x.Sym << 1 ^ x.Sym >> 31));
            int d = x.Pos - at;
            Number((uint)(d << 1 ^ d >> 31));
            at = x.Pos;
        }
        Int(t.Length);
        Raw<int>(CollectionsMarshal.AsSpan(starts));
        Raw<int>(CollectionsMarshal.AsSpan(before));
        Raw<byte>(CollectionsMarshal.AsSpan(b));
        void Number(uint v)
        {
            for (; v >= 0x80; v >>= 7) b.Add((byte)(v | 0x80));
            b.Add((byte)v);
        }
    }
}

internal sealed class ImageReader(Stream s)
{
    public T[] Raw<T>() where T : unmanaged
    {
        T[] v = GC.AllocateUninitializedArray<T>(Int());
        s.ReadExactly(MemoryMarshal.AsBytes(v.AsSpan()));
        return v;
    }

    public int Int()
    {
        int v = 0;
        s.ReadExactly(MemoryMarshal.AsBytes(new Span<int>(ref v)));
        return v;
    }

    public string Text() => System.Text.Encoding.UTF8.GetString(Raw<byte>());

    /// <summary>The image stays in memory: what is read from it later is not copied.</summary>
    public unsafe TokenStore Tokens()
    {
        int n = Int();
        int[] at = Raw<int>(), pos = Raw<int>();
        int size = Int();
        byte* data;
        if (s is UnmanagedMemoryStream u) { data = u.PositionPointer; u.Seek(size, SeekOrigin.Current); }
        else
        {
            data = (byte*)NativeMemory.Alloc((nuint)size);      // (as long as the process)
            s.ReadExactly(new Span<byte>(data, size));
        }
        return new TokenStore(n, data, at, pos);
    }
}
