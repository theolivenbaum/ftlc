using System.Text;

namespace Ftlc.Plugins;

/// <summary>How the holes of a literal are written: <c>${x}</c> (with a fence of n backticks n dollars), or <c>{x}</c>.</summary>
public enum HoleStyle : byte { Dollar, Brace }

/// <summary>A part of a literal's text: as it is, or the code in a hole.</summary>
public readonly record struct LiteralPart(bool Hole, int Begin, int End);

/// <summary>What is between the backticks: indentation that all lines share is taken away.</summary>
public sealed record LiteralText(string Tag, byte[] Text, int Fence, IReadOnlyList<LiteralPart> Parts)
{
    public ReadOnlySpan<byte> Part(LiteralPart p) => Text.AsSpan(p.Begin, p.End - p.Begin);
}

/// <summary>The C++ that a plugin writes, in pieces: each says from which byte of the input it is, for messages.</summary>
public sealed class Code
{
    internal enum Kind : byte { Code, Source, String }
    internal readonly record struct Piece(Kind Kind, int At, int End, byte[] Text, SourcePlace Place);

    internal List<Piece> Pieces { get; } = [];
    internal List<(int At, string Text)> Warnings { get; } = [];
    internal List<(SourcePlace At, string Text)> PlacedWarnings { get; } = [];
    internal StringBuilder Declarations { get; } = new();

    /// <summary>What <c>__import_type("file")</c> names: a type that the code declares.</summary>
    public string Type { get; set; } = "";

    /// <summary>Whole tokens of C++.</summary>
    public void Add(string text, int at) => Pieces.Add(new Piece(Kind.Code, at, at, Encoding.UTF8.GetBytes(text), default));
    /// <summary>The same for code that belongs to a declaration of the program.</summary>
    public void Add(string text, SourcePlace at) => Pieces.Add(new Piece(Kind.Code, 0, 0, Encoding.UTF8.GetBytes(text), at));
    /// <summary>Bytes of the input as code.</summary>
    public void Source(int begin, int end) => Pieces.Add(new Piece(Kind.Source, begin, end, [], default));
    /// <summary>A string literal of this value.</summary>
    public void String(ReadOnlySpan<byte> value, int at) => Pieces.Add(new Piece(Kind.String, at, at, value.ToArray(), default));
    public void String(string value, int at) => String(Encoding.UTF8.GetBytes(value), at);
    public void Warning(int at, string text) => Warnings.Add((at, text));
    public void Warning(SourcePlace at, string text) => PlacedWarnings.Add((at, text));
    /// <summary>Of a collector: declarations in front of the table.</summary>
    public void Declare(string text) => Declarations.Append(text);

    /// <summary>A string literal of C++ with these bytes.</summary>
    public static byte[] Quote(ReadOnlySpan<byte> s)
    {
        var r = new List<byte>(s.Length + 2) { (byte)'"' };
        bool utf8 = System.Text.Unicode.Utf8.IsValid(s);
        for (int k = 0; k < s.Length; k++)
        {
            byte c = s[k];
            if (c is (byte)'"' or (byte)'\\') r.AddRange([(byte)'\\', c]);
            else if (c == '\n') r.AddRange("\\n"u8);
            else if (c == '\t') r.AddRange("\\t"u8);
            else if (c == '\r') r.AddRange("\\r"u8);
            else if (c == '?' && k + 1 < s.Length && s[k + 1] == '?') r.AddRange("?\\"u8);
            else if (c < 0x20 || c == 0x7F || c >= 0x80 && !utf8) r.AddRange([(byte)'\\', (byte)('0' + (c >> 6)), (byte)('0' + (c >> 3 & 7)), (byte)('0' + (c & 7))]);
            else r.Add(c);
        }
        r.Add((byte)'"');
        return [.. r];
    }

    /// <summary>For --plugin-trace.</summary>
    internal string Show(Func<Piece, ReadOnlyMemory<byte>> source)
    {
        var o = new StringBuilder();
        foreach (Piece p in Pieces) o.Append(Encoding.UTF8.GetString(p.Kind switch { Kind.Code => p.Text, Kind.String => Quote(p.Text), _ => source(p).Span })).Append(' ');
        return o.ToString().TrimEnd();
    }
}

/// <summary>A place in the program, of a declaration.</summary>
public readonly record struct SourcePlace(string File, int Line, int Column, int Pos);
