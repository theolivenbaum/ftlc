using System.Text;
using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>What few programs have: raw strings, digraphs, universal character names in identifiers.</summary>
public static partial class Lexer
{
    /// <summary>Whether a name before a quote starts a raw string.</summary>
    private static bool IsRawPrefix(ReadOnlySpan<byte> p) => p.Length is > 0 and <= 3 && p[^1] == 'R' && (p.Length == 1 || IsPrefix(p[..^1]));

    /// <summary>The end of the raw string whose quote is at <paramref name="i"/>; -1: it is none.</summary>
    private static int RawEnd(ReadOnlySpan<byte> s, int i)
    {
        int open = i + 1;
        while (open < s.Length && open - i <= 17 && s[open] is not ((byte)'(' or (byte)')' or (byte)'\\') && s[open] > ' ') open++;
        if (open >= s.Length || s[open] != '(') return -1;
        ReadOnlySpan<byte> delimiter = s[(i + 1)..open];
        for (int k = open + 1; k < s.Length; k++)
        {
            int next = s[k..].IndexOf((byte)')');
            if (next < 0) break;
            k += next;
            if (s[(k + 1)..].StartsWith(delimiter) && k + 1 + delimiter.Length < s.Length && s[k + 1 + delimiter.Length] == '"') return k + delimiter.Length + 2;
        }
        return -1;
    }

    /// <summary>The characters of a raw string literal, prefix and quotes included; false: it is not raw.</summary>
    public static bool RawText(ReadOnlySpan<byte> literal, out ReadOnlySpan<byte> text)
    {
        int q = literal.IndexOf((byte)'"');
        text = default;
        if (q < 1 || literal[q - 1] != 'R') return false;
        int open = literal.IndexOf((byte)'('), delimiter = open - q - 1;
        text = literal[(open + 1)..^(delimiter + 2)];
        return true;
    }

    /// <summary>Where the raw strings of a text are, so that nothing in them is joined.</summary>
    private static List<(int From, int To)> RawStrings(ReadOnlySpan<byte> s, bool cxx)
    {
        var all = new List<(int, int)>();
        cxx = cxx && s.Contains(Tick);
        if (!cxx && s.IndexOf("R\""u8) < 0) return all;
        for (int i = 0; i < s.Length;)
        {
            byte c = s[i];
            if (c == '/' && i + 1 < s.Length && s[i + 1] is (byte)'/' or (byte)'*')
            {
                bool line = s[i + 1] == '/';
                int e = line ? s[i..].IndexOf((byte)'\n') : s[(i + 2)..].IndexOf("*/"u8);
                i = e < 0 ? s.Length : line ? i + e : i + e + 4;
            }
            else if (c is (byte)'"' or (byte)'\'')
            {
                for (i++; i < s.Length && s[i] != c && s[i] != '\n'; i++) if (s[i] == '\\') i++;
                i++;
            }
            else if ((Class[c] & ClsIdent) != 0)
            {
                int from = i;
                i = NameEnd(s, i);
                if (i >= s.Length || s[i] != '"' || !IsRawPrefix(s[from..i])) continue;
                int e = RawEnd(s, i);
                if (e < 0) continue;
                all.Add((from, e));
                i = e;
            }
            else if (c == Tick && cxx)
            {
                int e = BacktickToken(s, i);
                all.Add((i, e));
                i = Math.Max(e, i + 1);
            }
            else i++;
        }
        return all;
    }

    /// <summary>At a backslash that starts a \u name: the whole name, with its characters as UTF-8. False: it is none.</summary>
    private static bool UniversalName(ReadOnlySpan<byte> s, ref int i, List<byte> name)
    {
        int at = i;
        Span<byte> u = stackalloc byte[4];
        while (at < s.Length)
        {
            if ((Class[s[at]] & ClsIdent) != 0) { name.Add(s[at++]); continue; }
            if (s[at] != '\\' || at + 1 >= s.Length || s[at + 1] is not ((byte)'u' or (byte)'U')) break;
            ReadOnlySpan<byte> t = s[at..];
            uint c = Literals.Escape(ref t, out _);
            if (!Rune.IsValid(c) || (c < 0x80 && c != '$')) break;
            int n = new Rune(c).EncodeToUtf8(u);
            foreach (byte b in u[..n]) name.Add(b);
            at = s.Length - t.Length;
        }
        if (at == i || name.Count == 0) return false;
        i = at;
        return true;
    }

    public static ReadOnlySpan<byte> DigraphSpelling(Tok k) => k switch
    {
        Tok.LBracket => "<:"u8, Tok.RBracket => ":>"u8, Tok.LBrace => "<%"u8, Tok.RBrace => "%>"u8, Tok.Hash => "%:"u8, _ => "%:%:"u8,
    };
}
