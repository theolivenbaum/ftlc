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
        int at = 0;
        foreach (ref readonly Token x in t)
        {
            b.Add((byte)x.Kind);
            b.Add((byte)x.Flags);
            Number((uint)(x.Sym << 1 ^ x.Sym >> 31));
            int d = x.Pos - at;
            Number((uint)(d << 1 ^ d >> 31));
            at = x.Pos;
        }
        Int(t.Length);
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

    public Token[] Tokens()
    {
        Token[] t = GC.AllocateUninitializedArray<Token>(Int());
        byte[] all = Raw<byte>();
        ReadOnlySpan<byte> b = all;
        int k = 0, at = 0;
        foreach (ref Token x in t.AsSpan())
        {
            x.Kind = (Tok)b[k];
            x.Flags = (TokFlags)b[k + 1];
            k += 2;
            x.Sym = Number(b, ref k);
            x.Pos = at += Number(b, ref k);
        }
        return t;
    }

    private static int Number(ReadOnlySpan<byte> b, ref int k)
    {
        uint v = b[k++];
        if (v >= 0x80)
        {
            v &= 0x7F;
            for (int s = 7; ; s += 7)
            {
                uint x = b[k++];
                v |= (x & 0x7F) << s;
                if (x < 0x80) break;
            }
        }
        return (int)(v >> 1) ^ -(int)(v & 1);
    }
}
