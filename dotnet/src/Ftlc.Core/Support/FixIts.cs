using System.Text;

namespace Ftlc.Support;

/// <summary>A change in a file. Lines and columns from 1; text and columns are bytes, a char each (Latin-1).</summary>
public sealed record FileEdit(string File, int Line, int Col, int Len, string Text, string Expect, bool WholeLine);

public sealed record Fix(IReadOnlyList<FileEdit> Edits, string What);

// From the edits a diagnostic proposes to edits of files, and how they are shown (src/support/fixit.cpp).
public sealed partial class DiagnosticEngine
{
    private readonly List<Fix> _fixes = [];
    private readonly HashSet<string> _fixKeys = [];

    public IReadOnlyList<Fix> Fixes => _fixes;

    private static string Bytes(ReadOnlySpan<byte> s) => Encoding.Latin1.GetString(s);
    private static string Shown(string bytes) => Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(bytes));

    private Fix? Resolve(Diagnostic d)
    {
        var l = new List<(FileEdit E, string Old)>();
        foreach (Edit e in d.Fixes)
        {
            if (e.Kind == EditKind.Include)
            {
                if (_map.Find(d.Pos) is not { } f || f.Path.StartsWith('<') || IncludeLine(f.Original) is not (> 0 and var line)) return null;
                string nl = f.Original.AsSpan().IndexOf("\r\n"u8) >= 0 ? "\r\n" : "\n";
                l.Add((new FileEdit(f.Path, line, 1, 0, $"#include <{e.Text}>{nl}", "", true), ""));
                continue;
            }
            int pos = e.Pos, len = e.Len;
            if (e.Kind == EditKind.Span)
            {
                if (d.SpanPos == 0 || d.InsertAfter) return null;
                (pos, len) = (d.SpanPos, d.SpanLen);
            }
            if (SpotOf(pos) is not { } p || p.File.Path.StartsWith('<')) return null;
            ReadOnlySpan<byte> s = p.Text;
            int c = p.Col - 1;
            if (c > s.Length || (e.Kind == EditKind.Span && IsName(e.Text) && (c == s.Length || !IsName(s[c])))) return null;
            if (e.Kind == EditKind.Token || (e.Kind == EditKind.Span && len == 0)) len = TokenLength(s, c);
            if (e.Kind == EditKind.AfterToken) { c += TokenLength(s, c); len = 0; }
            if (c + len > s.Length || InMacroUse(p, s, c, len)) return null;
            l.Add((new FileEdit(p.File.Path, p.Line, c + 1, len, Bytes(Encoding.UTF8.GetBytes(e.Text)), Bytes(s), false), Bytes(s.Slice(c, len))));
        }
        if (l.Count == 0) return null;
        l = [.. l.OrderBy(x => l.FindIndex(y => y.E.File == x.E.File)).ThenBy(x => x.E.Line).ThenBy(x => x.E.Col)];
        return new Fix([.. l.Select(x => x.E)], string.Join("; ", l.Select(x => Describe(x.E, x.Old))));
    }

    private static string Describe(FileEdit e, string old)
    {
        static string Q(string s) => "'" + Shown(s.Length > 40 ? s[..37] + "..." : s) + "'";
        string t = e.Text.TrimEnd('\n').TrimEnd('\r');
        return e.WholeLine ? "add " + Q(t) : e.Len == 0 ? "insert " + Q(t) : t.Length == 0 ? "remove " + Q(old) : $"replace {Q(old)} with {Q(t)}";
    }

    /// <summary>Whether bytes of a line belong to the use of a macro: a change there may mean something else.</summary>
    private bool InMacroUse(Spot p, ReadOnlySpan<byte> s, int c, int len)
    {
        if (Macros == null) return false;
        int line = p.File.Base;     // the positions of the line: columns may be off after a backslash-newline, lines are not
        foreach (int use in Macros.UsesIn(line, line + p.File.Text.Length))
        {
            var (l, col) = p.File.LineOf(use);
            if (l < p.Line) continue;
            if (l > p.Line) break;
            int b = col - 1, e = b;
            while (e < s.Length && IsName(s[e])) e++;
            int q = e;
            while (q < s.Length && s[q] is (byte)' ' or (byte)'\t') q++;
            if (q < s.Length && s[q] == '(')
            {
                e = s.Length;
                for (int depth = 0; q < s.Length; q++)
                    if (s[q] == '(') depth++;
                    else if (s[q] == ')' && --depth == 0) { e = q + 1; break; }
            }
            if (c >= b ? c < e : c + len > b) return true;
        }
        return false;
    }

    /// <summary>The line before which an #include belongs; 0 when that is not clear.</summary>
    private static int IncludeLine(byte[] text)
    {
        string[] lines = Bytes(text).Split('\n');
        int depth = 0, angle = 0, quoted = 0, code = 0, commentFrom = 0;
        bool directive = false, comment = false, continued = false;
        static bool Opens(string s)
        {
            for (int a = 0; (a = s.IndexOf('/', a)) >= 0 && a + 1 < s.Length; a++)
            {
                if (s[a + 1] == '/') return false;
                if (s[a + 1] != '*') continue;
                if ((a = s.IndexOf("*/", a + 2, StringComparison.Ordinal)) < 0) return true;
                a++;
            }
            return false;
        }
        for (int i = 0; i < lines.Length; i++)
        {
            string s = lines[i].TrimEnd('\r'), t = s.TrimStart(' ', '\t');
            if (comment)
            {
                if (!t.Contains("*/", StringComparison.Ordinal)) continue;
                comment = false;
                if (angle == commentFrom) angle = i + 1;
                continue;
            }
            bool goesOn = continued;
            continued = s.EndsWith('\\');
            if (goesOn || t.Length == 0 || t.StartsWith("//", StringComparison.Ordinal) || (i == 0 && s.StartsWith("#!", StringComparison.Ordinal))) continue;
            if (comment = Opens(t)) commentFrom = i + 1;
            if (t.StartsWith("/*", StringComparison.Ordinal)) continue;
            if (code == 0) code = i + 1;
            if (t[0] != '#') break;
            string d = t[1..].TrimStart(' ', '\t');
            directive = true;
            if (d.StartsWith("if", StringComparison.Ordinal)) depth++;
            else if (d.StartsWith("endif", StringComparison.Ordinal)) depth--;
            else if (depth == 0 && d.StartsWith("include", StringComparison.Ordinal) && d.IndexOfAny(['<', '"']) is var q and >= 0)
            {
                if (d[q] == '<') angle = i + 1;
                else if (quoted == 0) quoted = i + 1;
            }
        }
        return angle > 0 ? angle + 1 : quoted > 0 ? quoted : !directive ? code : 0;
    }

    private void Commit(StringBuilder o, Diagnostic d, Fix fix, int width)
    {
        if (d.Help.Length > 0 && !d.NoPreview) Preview(o, fix, width);
        if (d.SuggestOnly) return;
        if (_fixKeys.Add(string.Join('\n', fix.Edits))) _fixes.Add(fix);
    }

    /// <summary>The lines as they would be, with what is new underlined.</summary>
    private void Preview(StringBuilder o, Fix fix, int width)
    {
        for (int i = 0; i < fix.Edits.Count; i++)
        {
            FileEdit e = fix.Edits[i];
            if (e.WholeLine)
            {
                SourceFile? f = _map.Named(e.File);
                if (f != null && e.Line >= 2) CodeRow(o, width, (e.Line - 1).ToString(), f.LineText(e.Line - 1));
                Gutter(o, width, e.Line.ToString(), "+", S.Green);
                o.Append(S.Green).Append(Shown(e.Text.TrimEnd('\n', '\r'))).Append(S.Reset).Append('\n');
                if (f != null && e.Line == 1) CodeRow(o, width, "", f.LineText(1));
                continue;
            }
            string s = e.Expect;
            var marks = new List<(int At, int Len, char Ch)>();
            int shift = 0, j = i;
            for (; j < fix.Edits.Count && fix.Edits[j] is { WholeLine: false } x && x.File == e.File && x.Line == e.Line; j++)
            {
                int at = x.Col - 1 + shift;
                s = s[..at] + x.Text + s[(at + x.Len)..];
                marks.Add((at, x.Text.Length, x.Len > 0 ? '~' : '+'));
                shift += x.Text.Length - x.Len;
            }
            i = j - 1;
            byte[] b = Encoding.Latin1.GetBytes(s);
            CodeRow(o, width, e.Line.ToString(), TrimRight(b));
            Gutter(o, width, "");
            o.Append(S.Green);
            int col = 0;
            foreach (var (at, len, ch) in marks)
            {
                int dc = DisplayColumn(b, at), dl = Math.Max(1, DisplayColumn(b, at + len) - dc);
                if (dc < col) continue;
                o.Append(' ', dc - col).Append(ch, dl);
                col = dc + dl;
            }
            o.Append(S.Reset).Append('\n');
        }
    }
}

/// <summary>--fix: what the fixes make of the files. No I/O: the caller gives the texts and writes the results.</summary>
public sealed class FixApplier(IReadOnlyList<Fix> fixes, Func<string, bool> mayChange, Func<string, byte[]?> read)
{
    private const string SameLine = "the same line is added by an earlier fix";
    private readonly Dictionary<string, (string Text, string[] Lines, bool Bom)?> _files = [];

    public sealed record Changed(string Path, byte[] Before, byte[] After, List<int> Fixes);

    public List<(FileEdit At, string What, string Why)> Refused { get; } = [];
    public List<Changed> Files { get; } = [];

    private (string Text, string[] Lines, bool Bom)? Load(string path)
    {
        if (_files.TryGetValue(path, out var f)) return f;
        if (read(path) is not { } b) return _files[path] = null;
        bool bom = b.AsSpan().StartsWith("\uFEFF"u8);
        string t = Encoding.Latin1.GetString(bom ? b.AsSpan(3) : b);
        string[] lines = t.Split('\n');
        if (lines[^1].Length == 0) lines = lines[..^1];
        return _files[path] = (t, lines, bom);
    }

    public void Run()
    {
        var by = new Dictionary<string, List<(FileEdit E, int K)>>();
        var order = new List<string>();
        for (int k = 0; k < fixes.Count; k++)
        {
            string? why = null;
            foreach (FileEdit e in fixes[k].Edits) if ((why = Refuse(e, by.GetValueOrDefault(e.File))) != null) break;
            if (why != null)
            {
                if (why != SameLine) Refused.Add((fixes[k].Edits[0], fixes[k].What, why));
                continue;
            }
            foreach (FileEdit e in fixes[k].Edits)
            {
                if (!by.TryGetValue(e.File, out var l)) { by[e.File] = l = []; order.Add(e.File); }
                l.Add((e, k));
            }
        }
        foreach (string path in order)
        {
            var (text, _, bom) = Load(path)!.Value;
            string after = Apply(text, by[path].Select(x => x.E));
            byte[] Encode(string s) => [.. bom ? "\uFEFF"u8 : default, .. Encoding.Latin1.GetBytes(s)];
            Files.Add(new Changed(path, Encode(text), Encode(after), [.. by[path].Select(x => x.K).Distinct()]));
        }
    }

    private string? Refuse(FileEdit e, List<(FileEdit E, int K)>? taken)
    {
        if (!mayChange(e.File)) return "not one of the sources being compiled";
        if (Load(e.File) is not var (_, lines, _) || e.Line == 0 || e.Line > lines.Length + (e.WholeLine ? 1 : 0)) return "the file changed";
        if (e.Expect.Length > 0 && lines[e.Line - 1].TrimEnd('\r') != e.Expect) return "the line differs from the preprocessed text";
        string? why = null;
        if (taken != null)
            foreach (var (o, _) in taken)
            {
                if (o.Line != e.Line || o.WholeLine != e.WholeLine) continue;
                if (e.WholeLine ? o.Text == e.Text : e.Col < o.Col + Math.Max(o.Len, 1) && o.Col < e.Col + Math.Max(e.Len, 1)) why = e.WholeLine ? SameLine : "overlaps an earlier fix";
            }
        return why;
    }

    private static string Apply(string text, IEnumerable<FileEdit> edits)
    {
        var starts = new List<int> { 0 };
        for (int k = 0; k < text.Length; k++) if (text[k] == '\n') starts.Add(k + 1);
        var o = new StringBuilder();
        int pos = 0;
        foreach (var (at, e) in edits.Select(e => (At: e.Line - 1 < starts.Count ? starts[e.Line - 1] + e.Col - 1 : text.Length, E: e)).OrderBy(x => x.At).ThenBy(x => x.E.WholeLine ? 0 : 1))
        {
            o.Append(text, pos, at - pos);
            if (e.WholeLine && at == text.Length && text.Length > 0 && !text.EndsWith('\n')) o.Append('\n');
            o.Append(e.Text);
            pos = at + e.Len;
        }
        return o.Append(text, pos, text.Length - pos).ToString();
    }

    /// <summary>A unified diff with three lines of context.</summary>
    public static string Diff(string path, byte[] before, byte[] after)
    {
        static string[] Lines(string s) { string[] l = s.Split('\n'); return l[^1].Length == 0 ? l[..^1] : l; }
        string a = Encoding.UTF8.GetString(before), b = Encoding.UTF8.GetString(after);
        string[] x = Lines(a), y = Lines(b);
        var ops = new List<(char K, string T, int I, int J)>();
        for (int i = 0, j = 0; i < x.Length || j < y.Length;)
        {
            if (i < x.Length && j < y.Length && x[i] == y[j]) { ops.Add((' ', x[i], i + 1, j + 1)); i++; j++; }
            else if (j < y.Length && (i >= x.Length || (j + 1 < y.Length && x[i] == y[j + 1] && y.Length - j > x.Length - i))) { ops.Add(('+', y[j], i + 1, j + 1)); j++; }
            else
            {
                if (i < x.Length) { ops.Add(('-', x[i], i + 1, j + 1)); i++; }
                if (j < y.Length) { ops.Add(('+', y[j], i, j + 1)); j++; }
            }
        }
        for (int k = 0; k < ops.Count; k++)
        {
            int e = k;
            while (e < ops.Count && ops[e].K != ' ') e++;
            if (e == k) continue;
            var run = ops.GetRange(k, e - k).OrderBy(o => o.K == '-' ? 0 : 1).ToList();
            for (int q = k; q < e; q++) ops[q] = run[q - k];
            k = e;
        }
        var o = new StringBuilder($"--- a/{path}\n+++ b/{path}\n");
        for (int k = 0; k < ops.Count; k++)
        {
            if (ops[k].K == ' ') continue;
            int from = Math.Max(0, k - 3), to = k;
            for (int q = k; q < ops.Count && !(ops[q].K == ' ' && q - to > 6); q++) if (ops[q].K != ' ') to = q;
            int end = Math.Min(ops.Count, to + 4);
            var hunk = ops.GetRange(from, end - from);
            var olds = hunk.Where(p => p.K != '+').ToList();
            var news = hunk.Where(p => p.K != '-').ToList();
            o.Append($"@@ -{(olds.Count > 0 ? olds[0].I : Math.Max(0, ops[from].I - 1))},{olds.Count} +{(news.Count > 0 ? news[0].J : Math.Max(0, ops[from].J - 1))},{news.Count} @@\n");
            foreach (var p in hunk)
            {
                o.Append(p.K).Append(p.T).Append('\n');
                if ((p.K != '+' && p.I == x.Length && !a.EndsWith('\n')) || (p.K != '-' && p.J == y.Length && !b.EndsWith('\n'))) o.Append("\\ No newline at end of file\n");
            }
            k = end - 1;
        }
        return o.ToString();
    }
}
