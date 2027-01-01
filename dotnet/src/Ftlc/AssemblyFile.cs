using System.Buffers;
using System.Text;
using Ftlc.Front;

namespace Ftlc;

/// <summary>
/// Assembly source files: the text becomes a file-scope asm of a C file, so that the compiler's own assembler and linker
/// take it from there. Those with a capital S go through the preprocessor first.
/// </summary>
public static class AssemblyFile
{
    private const string Dollar = "__FTL_DOLLAR__ ";
    private static readonly SearchValues<char> Escaped = SearchValues.Create([.. "\"\\", .. Enumerable.Range(0, 32).Where(c => c != '\t').Select(c => (char)c)]);
    private static readonly HashSet<string> Directives = ["include", "include_next", "define", "undef", "if", "ifdef", "ifndef", "elif",
        "elifdef", "elifndef", "else", "endif", "error", "warning", "line", "pragma", ""];

    /// <summary>The lines of an assembly file as one file-scope asm, on the same lines.</summary>
    public static byte[] AsC(ReadOnlySpan<byte> text)
    {
        var o = new StringBuilder(text.Length + text.Length / 4 + 64).Append("__asm__(");
        foreach (ReadOnlySpan<char> line in Encoding.Latin1.GetString(text).AsSpan().EnumerateLines())
        {
            o.Append('"');
            ReadOnlySpan<char> rest = line;
            for (int k; (k = rest.IndexOfAny(Escaped)) >= 0; rest = rest[(k + 1)..])
            {
                o.Append(rest[..k]).Append('\\');
                if (rest[k] is '"' or '\\') o.Append(rest[k]);
                else o.Append('0').Append((char)('0' + (rest[k] >> 3))).Append((char)('0' + (rest[k] & 7)));
            }
            o.Append(rest).Append("\\n\"\n");
        }
        return Encoding.Latin1.GetBytes(o.Append(");\n").ToString());
    }

    /// <summary>For the preprocessor of C: '#' that begins a comment and '$' mean nothing to it.</summary>
    public static byte[] ForPreprocessor(ReadOnlySpan<byte> text)
    {
        var o = new StringBuilder(text.Length + 64);
        bool directive = false, comment = false;
        foreach (ReadOnlySpan<char> whole in Encoding.Latin1.GetString(text).AsSpan().EnumerateLines())
        {
            ReadOnlySpan<char> line = whole, t = line.Trim();
            if (!directive && !comment && t.StartsWith('#'))
            {
                ReadOnlySpan<char> w = t[1..].TrimStart();
                int n = 0;
                while (n < w.Length && (char.IsAsciiLetterLower(w[n]) || w[n] == '_')) n++;
                directive = Directives.GetAlternateLookup<ReadOnlySpan<char>>().Contains(w[..n]) && !(n == 0 && t.Length > 1);
                if (!directive) line = default;
            }
            char quote = '\0';
            for (int k = 0; k < line.Length; k++)
            {
                char c = line[k];
                if (comment) comment = !(c == '/' && k > 0 && line[k - 1] == '*');
                else if (quote != 0 && c == '\\' && k + 1 < line.Length) { o.Append(c); c = line[++k]; }
                else if (quote != 0) { if (c == quote) quote = '\0'; }
                else if (c == '"') quote = c;
                else if (c == '/' && k + 1 < line.Length && line[k + 1] == '/') break;
                else if (c == '/' && k + 1 < line.Length && line[k + 1] == '*') { comment = true; o.Append(c); c = line[++k]; }
                else if (c == '#' && !directive) break;
                else if (c == '$') { o.Append(Dollar); continue; }
                o.Append(c);
            }
            directive = directive && line.EndsWith('\\');
            o.Append('\n');
        }
        return Encoding.Latin1.GetBytes(o.ToString());
    }

    /// <summary>What the preprocessor wrote, as assembly again.</summary>
    public static string Restore(string text) => text.Replace(Dollar, "$");

    /// <summary>Line markers become empty lines, so that the lines of the file itself keep their numbers.</summary>
    public static string WithoutMarkers(string text, string path)
    {
        var o = new StringBuilder(text.Length);
        int at = 1;
        string shown = $"\"{path}\"";
        foreach (ReadOnlySpan<char> l in text.AsSpan().EnumerateLines())
        {
            if (l is ['#', ' ', >= '0' and <= '9', ..])
            {
                ReadOnlySpan<char> n = l[2..];
                int q = n.IndexOf('"'), e = n.IndexOf(' ');
                if (q >= 0 && n[q..].StartsWith(shown) && int.TryParse(n[..e], out int line)) for (; at < line; at++) o.Append('\n');
                continue;
            }
            o.Append(l).Append('\n');
            at++;
        }
        return o.ToString();
    }
}

/// <summary>The files that a preprocessed assembly file includes.</summary>
public sealed class AssemblyIncludes(IFileProvider files) : IFileProvider
{
    public byte[]? Read(string path) => files.Read(path) is { } b ? AssemblyFile.ForPreprocessor(b) : null;
}
