using System.Buffers;
using System.Globalization;
using System.Text;

namespace Ftlc.Support;

// One diagnostic as text for people, or as a line of JSON for tools (src/support/diag_render.cpp).
public sealed partial class DiagnosticEngine
{
    private sealed record Style(string Reset, string Bold, string Dim, string Red, string Yellow, string Cyan, string Blue, string Green, string Key, string Type, string Num, string Str, string Comment);

    private static readonly Style Colors = new("\e[0m", "\e[1m", "\e[2m", "\e[1;31m", "\e[1;33m", "\e[1;36m", "\e[1;34m", "\e[1;32m", "\e[35m", "\e[34m", "\e[36m", "\e[32m", "\e[2;3m");
    private static readonly Style Plain = new("", "", "", "", "", "", "", "", "", "", "", "", "");
    private readonly Style S = options is { Color: true, Json: false } ? Colors : Plain;

    private static readonly SearchValues<char> NameChars = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_");
    private static bool IsName(byte b) => b < 0x80 && (char.IsAsciiLetterOrDigit((char)b) || b == '_');
    private static bool IsName(string s) => s.Length > 0 && !s.AsSpan().ContainsAnyExcept(NameChars);
    private static string Utf8(ReadOnlySpan<byte> s) => Encoding.UTF8.GetString(s);

    private static readonly byte[][] Operators = [.. "<<= >>= ... <=> ->* :: -> ++ -- << >> <= >= == != && || += -= *= /= %= &= |= ^= .*".Split(' ').Select(Encoding.ASCII.GetBytes)];

    /// <summary>The length of the token at <paramref name="i"/> of a line.</summary>
    private static int TokenLength(ReadOnlySpan<byte> s, int i)
    {
        if (i >= s.Length) return 1;
        byte c = s[i];
        int j = i;
        if (IsName(c))
        {
            bool number = char.IsAsciiDigit((char)c);
            while (j < s.Length && (IsName(s[j]) || s[j] >= 0x80 || (number && s[j] is (byte)'.' or (byte)'\''))) j++;
            return j - i;
        }
        if (c is (byte)'"' or (byte)'\'')
        {
            for (j++; j < s.Length && s[j] != c;) j += s[j] == '\\' ? 2 : 1;
            return (j < s.Length ? j + 1 : s.Length) - i;
        }
        foreach (byte[] op in Operators) if (s[i..].StartsWith(op)) return op.Length;
        return 1;
    }

    /// <summary>The bytes from one token to the end of another on the same line; 0 when they are not.</summary>
    public int SpanLength(int from, int last)
    {
        if (_map.Find(from) is not { } f || _map.Find(last) != f) return 0;
        var (l1, c1) = f.LineOf(from);
        var (l2, c2) = f.LineOf(last);
        return l1 != l2 || c2 < c1 ? 0 : c2 - c1 + TokenLength(f.LineText(l2), c2 - 1);
    }

    private static int DisplayColumn(ReadOnlySpan<byte> s, int i)
    {
        int c = Math.Max(0, i - s.Length);
        foreach (byte b in s[..Math.Min(i, s.Length)])
            if (b == '\t') c = (c / 4 + 1) * 4;
            else if ((b & 0xC0) != 0x80) c++;
        return c;
    }

    private static readonly HashSet<string> TypeWords =
    [
        "int", "char", "void", "bool", "_Bool", "short", "long", "float", "double", "signed", "unsigned", "auto", "const", "constexpr",
        "static", "struct", "class", "union", "enum", "typename", "template", "namespace", "using", "typedef", "inline", "virtual",
        "volatile", "extern", "size_t", "nullptr", "true", "false", "this", "public", "private", "protected", "friend", "operator",
        "mutable", "explicit", "override", "final", "noexcept", "consteval", "constinit", "register", "static_cast", "const_cast",
        "reinterpret_cast", "dynamic_cast", "decltype", "sizeof", "alignof", "concept", "requires", "NULL",
    ];
    private static readonly HashSet<string> ControlWords =
    [
        "if", "else", "for", "while", "do", "switch", "case", "default", "break", "continue", "return", "goto", "try", "catch",
        "throw", "new", "delete", "co_return", "co_yield", "co_await",
    ];

    /// <summary>A line of source, tabs as spaces, with colors when they are on.</summary>
    private void Code(StringBuilder o, ReadOnlySpan<byte> s)
    {
        int col = 0;
        void Raw(ReadOnlySpan<byte> t)
        {
            while (t.Length > 0)
            {
                int tab = t.IndexOf((byte)'\t');
                ReadOnlySpan<byte> part = tab < 0 ? t : t[..tab];
                string text = Utf8(part);
                o.Append(text);
                foreach (byte b in part) if ((b & 0xC0) != 0x80) col++;
                if (tab < 0) return;
                int n = (col / 4 + 1) * 4 - col;
                o.Append(' ', n);
                col += n;
                t = t[(tab + 1)..];
            }
        }
        void Styled(string style, ReadOnlySpan<byte> t) { o.Append(style); Raw(t); if (style.Length > 0) o.Append(S.Reset); }

        if (S.Reset.Length == 0) { Raw(s); return; }
        int first = s.IndexOfAnyExcept((byte)' ', (byte)'\t');
        if (first >= 0 && s[first] == '#')
        {
            int e = first + 1;
            while (e < s.Length && (s[e] == ' ' || IsName(s[e]))) e++;
            Raw(s[..first]);
            Styled(S.Key, s[first..e]);
            Styled(S.Str, s[e..]);
            return;
        }
        for (int i = 0, n; i < s.Length; i += n)
        {
            byte c = s[i], d = i + 1 < s.Length ? s[i + 1] : (byte)0;
            n = 1;
            if (c == '/' && d == '/') { Styled(S.Comment, s[i..]); return; }
            if (c == '/' && d == '*')
            {
                int e = s[(i + 2)..].IndexOf("*/"u8);
                n = e < 0 ? s.Length - i : e + 4;
                Styled(S.Comment, s.Slice(i, n));
            }
            else if (c is (byte)'"' or (byte)'\'') Styled(S.Str, s.Slice(i, n = TokenLength(s, i)));
            else if (char.IsAsciiDigit((char)c)) Styled(S.Num, s.Slice(i, n = TokenLength(s, i)));
            else if (IsName(c))
            {
                while (i + n < s.Length && IsName(s[i + n])) n++;
                string w = Utf8(s.Slice(i, n));
                Styled(TypeWords.Contains(w) ? S.Type : ControlWords.Contains(w) ? S.Key : "", s.Slice(i, n));
            }
            else
            {
                while (i + n < s.Length && (s[i + n] & 0xC0) == 0x80) n++;
                Raw(s.Slice(i, n));
            }
        }
    }

    private void Gutter(StringBuilder o, int width, string num, string bar = "\u2502", string? color = null) =>
        o.Append(color ?? S.Dim).Append(' ', Math.Max(0, width + 1 - num.Length)).Append(num).Append(' ').Append(bar).Append(' ').Append(S.Reset);

    private void CodeRow(StringBuilder o, int width, string num, ReadOnlySpan<byte> line)
    {
        Gutter(o, width, num);
        Code(o, line);
        o.Append('\n');
    }

    private static ReadOnlySpan<byte> TrimRight(ReadOnlySpan<byte> s) => s.TrimEnd(" \t"u8);

    /// <summary>A physical line: where a position's text is.</summary>
    private readonly record struct Spot(SourceFile File, int Line, int Col)
    {
        public ReadOnlySpan<byte> Text => File.LineText(Line);
        public string Shown => File.Presumed(Line).Line.ToString(CultureInfo.InvariantCulture);
    }

    private Spot? SpotOf(int pos)
    {
        if (pos == 0 || _map.Find(pos) is not { } f) return null;
        var (l, c) = f.LineOf(pos);
        return new Spot(f, l, c);
    }

    private void Snippet(StringBuilder o, Spot p, int len, bool after, string color, char mark, string label, int width)
    {
        ReadOnlySpan<byte> s = p.Text;
        int at = p.Col - 1;
        if (len == 0) len = TokenLength(s, at);
        if (after) { at += len; len = 1; }
        s = TrimRight(s);
        const int Window = 160;
        bool front = false, back = false;
        if (s.Length > Window + Window / 2)
        {
            int from = Math.Max(0, at - Window / 2);
            if (from + Window > s.Length) from = s.Length - Window;
            while (from > 0 && (s[from] & 0xC0) == 0x80) from--;
            int to = Math.Min(s.Length, Math.Max(from + Window, at + len));
            while (to < s.Length && (s[to] & 0xC0) == 0x80) to++;
            (front, back) = (from > 0, to < s.Length);
            s = s[from..to];
            at = Math.Max(0, at - from);
            if (at + len > s.Length) len = Math.Max(1, s.Length - at);
        }
        Gutter(o, width, p.Shown);
        if (front) o.Append("...");
        Code(o, s);
        if (back) o.Append("...");
        o.Append('\n');
        int dc = DisplayColumn(s, at), dl = Math.Max(1, DisplayColumn(s, at + len) - dc);
        Gutter(o, width, "");
        o.Append(' ', dc + (front ? 3 : 0)).Append(color).Append(mark, dl);
        if (label.Length > 0) o.Append(' ').Append(label);
        o.Append(S.Reset).Append('\n');
    }

    private readonly record struct Mark(string Color, string Label, Spot At, int Len, bool After, char Ch);

    /// <summary>Several marks, near each other in one file.</summary>
    private void Snippets(StringBuilder o, List<Mark> marks, int width)
    {
        Mark[] m = [.. marks.OrderBy(x => x.At.Line).ThenBy(x => x.At.Col)];
        int prev = 0;
        for (int i = 0, j; i < m.Length; i = j)
        {
            Spot p = m[i].At;
            for (j = i; j < m.Length && m[j].At.Line == p.Line; j++) { }
            ReadOnlySpan<byte> s = TrimRight(p.Text);
            if (prev != 0 && p.Line > prev + 2) o.Append(S.Dim).Append(' ', width + 2).Append("\u22ee\n").Append(S.Reset);
            else if (prev != 0 && p.Line == prev + 2) CodeRow(o, width, (p with { Line = prev + 1 }).Shown, (p with { Line = prev + 1 }).Text);
            prev = p.Line;
            CodeRow(o, width, p.Shown, s);
            Gutter(o, width, "");
            int cur = 0;
            var below = new Stack<(int Col, Mark M)>();
            for (int k = i; k < j; k++)
            {
                Mark x = m[k];
                int at = x.At.Col - 1, len = x.Len > 0 ? x.Len : TokenLength(s, at);
                if (x.After) { at += len; len = 1; }
                int dc = DisplayColumn(s, at), dl = Math.Max(1, DisplayColumn(s, at + len) - dc);
                dc = Math.Max(dc, cur);
                o.Append(' ', dc - cur).Append(x.Color).Append(x.Ch, dl).Append(S.Reset);
                cur = dc + dl;
                if (x.Label.Length == 0) continue;
                if (k + 1 == j) o.Append(' ').Append(x.Color).Append(x.Label).Append(S.Reset);
                else below.Push((dc, x));
            }
            o.Append('\n');
            foreach (var (col, x) in below)
            {
                Gutter(o, width, "");
                o.Append(' ', col).Append(x.Color).Append(x.Label).Append(S.Reset).Append('\n');
            }
        }
    }

    private void NoteLine(StringBuilder o, string kind, string color, string text, int width) =>
        o.Append(' ', width + 2).Append(color).Append(kind).Append(':').Append(S.Reset).Append(' ')
            .Append(text.Replace("\n", "\n" + new string(' ', width + 4 + kind.Length))).Append('\n');

    // ---- where in a macro ----

    /// <summary>What is settled when a diagnostic is made: marks in a macro's text, and marks too far away for one picture.</summary>
    private void Finish(Diagnostic d, bool error)
    {
        if (error && d.Pos != 0)
        {
            MacroOrigin(d);
            if (Macros?.ExpansionAt(d.Pos) is var (what, where)) d.Notes.Add(new Note($"in expansion of {what}", where));
        }
        if (SpotOf(d.SpanPos != 0 ? d.SpanPos : d.Pos) is not { } at) return;
        for (int k = 0; k < d.Seconds.Count; k++)
        {
            Note n = d.Seconds[k];
            if (SpotOf(n.Pos) is { } p && p.File == at.File && Math.Abs(p.Line - at.Line) <= 4) continue;
            d.Notes.Add(n);
            d.Seconds.RemoveAt(k--);
        }
    }

    private void MacroOrigin(Diagnostic d)
    {
        if (Macros?.UseAt(d.Pos) is not var (name, defined)) return;
        void DefinedHere() { if (defined != 0) d.Seconds.Add(new Note($"in expansion of macro '{name}', defined here", defined, name.Length)); }
        int q = d.Message.IndexOf('\''), e = q < 0 ? -1 : d.Message.IndexOf('\'', q + 1);
        string word = e < 0 ? "" : d.Message[(q + 1)..e];
        if (word == name || !IsName(word)) { DefinedHere(); return; }
        if (Macros.Spelled(d.Pos, word) is var (at, macro))
        {
            d.Seconds.Add(new Note($"written here, in macro '{macro}'", at, word.Length));
            (d.SpanPos, d.SpanLen, d.InsertAfter, d.Label) = (d.Pos, name.Length, false, "expanded here");
            return;
        }
        // Then it is an argument.
        if (SpotOf(d.Pos) is not { } p) return;
        ReadOnlySpan<byte> s = p.Text, w = Encoding.UTF8.GetBytes(word);
        for (int from = p.Col - 1 + name.Length; from < s.Length && s[from..].IndexOf(w) is var k and >= 0; from += k + 1)
        {
            int i = from + k, end = i + w.Length;
            if (IsName(s[i - 1]) || (end < s.Length && IsName(s[end]))) continue;
            (d.SpanPos, d.SpanLen, d.InsertAfter) = (d.Pos + i - (p.Col - 1), w.Length, false);
            if (d.Label is "" or "not declared in this scope") d.Label = $"in the arguments of macro '{name}'";
            return;
        }
        DefinedHere();
    }

    // ---- text ----

    /// <summary>The place in the headline: the mark's.</summary>
    private Place Head(Diagnostic d)
    {
        int pos = d.SpanPos != 0 ? d.SpanPos : d.Pos;
        Place p = _map.At(pos);
        return d.SpanPos != 0 && d.InsertAfter && SpotOf(pos) is { } s ? p with { Column = p.Column + TokenLength(s.Text, s.Col - 1) } : p;
    }

    private static int Digits(int n) => n.ToString(CultureInfo.InvariantCulture).Length;

    private string RenderText(Diagnostic d, bool error)
    {
        var o = new StringBuilder();
        if (_printed) o.Append('\n');
        _printed = true;
        Place head = Head(d);
        string color = error ? S.Red : S.Yellow;
        o.Append(S.Bold).Append(head.Line > 0 ? $"{head.File}:{head.Line}:{head.Column}:" : "ftlc:").Append(S.Reset).Append(' ')
            .Append(color).Append(error ? "error:" : "warning:").Append(S.Reset).Append(' ').Append(S.Bold).Append(d.Message).Append(S.Reset);
        if (d.Warning is { } w) o.Append(' ').Append(S.Dim).Append(error ? "[-Werror=" : "[-W").Append(WarningOptions.Name(w)).Append(']').Append(S.Reset);
        o.Append('\n');
        int width = 1;
        Spot? main = SpotOf(d.SpanPos != 0 ? d.SpanPos : d.Pos);
        if (main is { } at)
        {
            width = Math.Max(2, Digits(head.Line));
            foreach (Note n in d.Notes) if (n.Pos != 0) width = Math.Max(width, Digits(_map.At(n.Pos).Line));
            var marks = new List<Mark>();
            foreach (Note n in d.Seconds)
            {
                marks.Add(new Mark(S.Blue, n.Text, SpotOf(n.Pos)!.Value, n.Len, false, '-'));
                width = Math.Max(width, Digits(_map.At(n.Pos).Line + 1));
            }
            int len = d.SpanPos != 0 && !d.InsertAfter ? d.SpanLen : 0;
            if (marks.Count == 0) Snippet(o, at, len, d.InsertAfter, color, '^', d.Label, width);
            else
            {
                marks.Add(new Mark(color, d.Label, at, len, d.InsertAfter, '^'));
                Snippets(o, marks, width);
            }
        }
        else if (d.Label.Length > 0) NoteLine(o, "note", S.Blue, d.Label, width);
        if (!d.HelpLast) HelpAndFixes(o, d, main != null, width);
        foreach (Note n in d.Notes)
        {
            NoteLine(o, "note", S.Blue, n.Text, width);
            if (main != null && SpotOf(n.Pos) is { } p) Snippet(o, p, n.Len, false, S.Blue, '-', n.LabelText, width);
        }
        if (d.HelpLast) HelpAndFixes(o, d, main != null, width);
        return o.ToString();
    }

    private void HelpAndFixes(StringBuilder o, Diagnostic d, bool usable, int width)
    {
        Fix? fix = d.Fixes.Count > 0 && usable ? Resolve(d) : null;
        if (d.Help.Length > 0) NoteLine(o, "help", S.Cyan, fix != null && !d.SuggestOnly && _o.Fix == FixMode.Off ? d.Help + " (ftlc --fix)" : d.Help, width);
        if (fix != null) Commit(o, d, fix, width);
    }

    // ---- JSON ----

    public static void JsonString(StringBuilder o, string s)
    {
        o.Append('"');
        foreach (char c in s)
            switch (c)
            {
                case '"' or '\\': o.Append('\\').Append(c); break;
                case '\n': o.Append("\\n"); break;
                case '\t': o.Append("\\t"); break;
                case < ' ': o.Append($"\\u{(int)c:x4}"); break;
                default: o.Append(c); break;
            }
        o.Append('"');
    }

    private static void JsonPlace(StringBuilder o, Place p)
    {
        if (p.Line == 0) { o.Append("\"file\":null,\"line\":0,\"col\":0"); return; }
        o.Append("\"file\":");
        JsonString(o, p.File);
        o.Append(CultureInfo.InvariantCulture, $",\"line\":{p.Line},\"col\":{p.Column}");
    }

    /// <summary>A message without a place, such as the driver's, in either form.</summary>
    public static string Message(bool json, bool error, string text)
    {
        if (!json) return $"ftlc: {(error ? "error" : "warning")}: {text}\n";
        var o = new StringBuilder($"{{\"kind\":\"generic\",\"severity\":\"{(error ? "error" : "warning")}\",\"file\":null,\"line\":0,\"col\":0,\"message\":");
        JsonString(o, text);
        return o.Append(",\"notes\":[],\"fixits\":[]}\n").ToString();
    }

    private string RenderJson(Diagnostic d, bool error)
    {
        bool applies = false;
        if (d.Fixes.Count > 0 && SpotOf(d.Pos) != null && Resolve(d) is { } fix)
        {
            applies = !d.SuggestOnly;
            Commit(new StringBuilder(), d, fix, 80);
        }
        var o = new StringBuilder($"{{\"kind\":\"{d.Kind}\",\"severity\":\"{(error ? "error" : "warning")}\",");
        void Text(string key, string s) { if (s.Length == 0) return; o.Append(",\"").Append(key).Append("\":"); JsonString(o, s); }
        JsonPlace(o, Head(d));
        o.Append(",\"message\":");
        JsonString(o, d.Message);
        if (d.Warning is { } w) o.Append($",\"flag\":\"-W{WarningOptions.Name(w)}\"");
        Text("label", d.Label);
        Text("help", d.Help);
        o.Append(",\"notes\":[");
        bool first = true;
        foreach (Note n in (IEnumerable<Note>)[.. d.Seconds, .. d.Notes])
        {
            o.Append(first ? "{" : ",{").Append($"\"kind\":\"{n.Kind}\",");
            first = false;
            JsonPlace(o, n.Pos == 0 ? default : _map.At(n.Pos));
            o.Append(",\"message\":");
            JsonString(o, n.Text);
            o.Append('}');
        }
        o.Append("],\"fixits\":[");
        first = true;
        foreach (Edit e in d.Fixes)
        {
            o.Append(first ? "{" : ",{");
            first = false;
            if (e.Kind == EditKind.Include) { o.Append("\"include\":"); JsonString(o, e.Text); }
            else
            {
                int pos = e.Kind == EditKind.Span ? (d.SpanPos != 0 ? d.SpanPos : d.Pos) : e.Pos, len = e.Kind == EditKind.Span ? d.SpanLen : e.Len;
                Spot p = SpotOf(pos) ?? default;
                if (p.File != null && (e.Kind is EditKind.Token or EditKind.AfterToken || (e.Kind == EditKind.Span && len == 0)))
                {
                    int n = TokenLength(p.Text, p.Col - 1);
                    if (e.Kind == EditKind.AfterToken) p = p with { Col = p.Col + n }; else len = n;
                }
                string kind = e.Kind switch { EditKind.At => "replace", EditKind.Token => "replace-token", EditKind.AfterToken => "insert-after-token", _ => "replace-span" };
                o.Append($"\"edit\":\"{kind}\",");
                JsonPlace(o, p.File == null ? default : new Place(p.File.Path, p.Line, p.Col));
                o.Append(CultureInfo.InvariantCulture, $",\"len\":{len},\"text\":");
                JsonString(o, e.Text);
            }
            o.Append(applies ? ",\"applies\":true}" : ",\"applies\":false}");
        }
        return o.Append("]}\n").ToString();
    }
}
