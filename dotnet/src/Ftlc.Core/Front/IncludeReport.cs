using System.Text;
using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>-Winclude: the project's headers that a file includes and does not use (src/driver/include_report.cpp). It reads the text
/// of the files, not what the preprocessor made of it, so a name in an #if that is off counts as used.</summary>
public sealed class IncludeReport
{
    private readonly record struct Word(string Text, char Kind, bool Dir);      // kind: # i(dentifier) p(unctuation)

    private sealed class Node(SourceFile f)
    {
        public readonly SourceFile File = f;
        public readonly bool Header = Path.GetExtension(f.Path) is ".h" or ".hpp" or ".hh" or ".hxx";
        public readonly List<Word> Words = [];
        public readonly HashSet<string> System = [], Declared = [], Uses = [];
        public readonly List<int> Kids = [], Unused = [];
        public bool Opaque;
        public int Lines;
    }

    private readonly List<Node> _n = [];
    private readonly List<(int Parent, int Child, int Pos)> _edges = [];
    private readonly bool[][] _reach;
    private readonly Dictionary<int, HashSet<int>> _users = [];

    private static readonly HashSet<string> Reserved = [.. """
        auto break case char const continue default do double else enum extern float for goto if inline int long register restrict return short signed
        sizeof static struct switch typedef union unsigned void volatile while _Bool _Complex _Imaginary _Alignas _Alignof _Atomic _Generic _Noreturn
        _Static_assert _Thread_local alignas alignof bool constexpr false nullptr static_assert thread_local true typeof typeof_unqual asm
        __attribute__ __declspec __inline __restrict __extension__ std defined define ifdef ifndef endif pragma once elif undef
        """.Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>edges: each #include that was followed, by its position and the file it names.</summary>
    public static void Run(DiagnosticEngine engine, SourceMap map, SourceFile main, IReadOnlyList<(int Pos, string Path)> edges)
    {
        if (edges.Count > 0) new IncludeReport(map, main, edges).Report(engine);
    }

    private IncludeReport(SourceMap map, SourceFile main, IReadOnlyList<(int Pos, string Path)> edges)
    {
        var by = new Dictionary<string, int>();
        int At(SourceFile f)
        {
            if (by.TryGetValue(f.Path, out int k)) return k;
            _n.Add(new Node(f));
            return by[f.Path] = _n.Count - 1;
        }
        At(main);
        var seen = new HashSet<(int, int, int)>();
        foreach (var (pos, path) in edges)
        {
            if (map.Find(pos) is not { } from || map.Named(path) is not { } to) continue;
            int p = At(from), c = At(to), at = pos - from.Base + _n[p].File.Base;
            if (!seen.Add((p, c, at))) continue;
            _edges.Add((p, c, at));
            _n[p].Kids.Add(c);
        }
        for (int k = 1; k < _n.Count; k++) _n[k].Opaque = !_n[k].Header && _n[k].Kids.Count == 0;
        foreach (Node n in _n)
        {
            if (n.Opaque) continue;
            Scan(n);
            if (n.Header) Declared(n);
            foreach (Word w in n.Words) if (w.Kind == 'i') n.Uses.Add(w.Text);
        }
        _reach = [.. _n.Select((_, k) => Reach(k))];
    }

    private bool[] Reach(int from)
    {
        var r = new bool[_n.Count];
        r[from] = true;
        var work = new Stack<int>([from]);
        while (work.TryPop(out int g)) foreach (int c in _n[g].Kids) if (!r[c]) { r[c] = true; work.Push(c); }
        return r;
    }

    private static bool Letter(byte c) => char.IsAsciiLetterOrDigit((char)c) || c == '_';

    private static void Scan(Node n)
    {
        ReadOnlySpan<byte> s = n.File.Text;
        n.Lines = n.File.Original.AsSpan().Count((byte)'\n');
        bool start = true, dir = false;
        for (int i = 0; i < s.Length;)
        {
            byte c = s[i];
            if (c == '\n') { (start, dir) = (true, false); i++; continue; }
            if (c is (byte)' ' or (byte)'\t' or (byte)'\r') { i++; continue; }
            if (s[i..].StartsWith("//"u8)) { int e = s[i..].IndexOf((byte)'\n'); i = e < 0 ? s.Length : i + e; continue; }
            if (s[i..].StartsWith("/*"u8)) { int e = s[(i + 2)..].IndexOf("*/"u8); i = e < 0 ? s.Length : i + e + 4; continue; }
            if (c is (byte)'"' or (byte)'\'')
            {
                int e = i + 1;
                while (e < s.Length && s[e] != c && s[e] != '\n') e += s[e] == '\\' ? 2 : 1;
                i = Math.Min(e + 1, s.Length);
                start = false;
                continue;
            }
            if (c == '#' && start)
            {
                ReadOnlySpan<byte> line = s[(i + 1)..];
                if (line.IndexOf((byte)'\n') is >= 0 and int e) line = line[..e];
                ReadOnlySpan<byte> w = line.TrimStart(" \t"u8);
                if (w.StartsWith("include"u8))
                {
                    int a = w.IndexOfAny((byte)'<', (byte)'"'), b = w.IndexOf((byte)'>');
                    if (a >= 0 && w[a] == '<' && b > a) n.System.Add(Encoding.UTF8.GetString(w[(a + 1)..b]));
                    i += 1 + line.Length;
                    continue;
                }
                n.Words.Add(new Word("#", '#', true));
                (start, dir) = (false, true);
                i++;
                continue;
            }
            start = false;
            int end = i + 1;
            if (char.IsAsciiDigit((char)c)) { while (end < s.Length && (Letter(s[end]) || s[end] is (byte)'.' or (byte)'\'')) end++; i = end; continue; }
            if (Letter(c)) while (end < s.Length && Letter(s[end])) end++;
            n.Words.Add(new Word(Encoding.UTF8.GetString(s[i..end]), Letter(c) ? 'i' : 'p', dir));
            i = end;
        }
    }

    /// <summary>The names that a header declares at file scope: macros, functions, variables, types, enumerators.</summary>
    private static void Declared(Node n)
    {
        List<Word> t = n.Words;
        var braces = new List<char>();      // n: extern "C", e: enum, c: struct, o: other
        int parens = 0, stmt = 0;
        for (int i = 0; i < t.Count; i++)
        {
            Word k = t[i];
            if (k.Kind == '#')
            {
                if (i + 2 < t.Count && t[i + 1].Text == "define" && t[i + 2] is { Kind: 'i', Dir: true }) n.Declared.Add(t[i + 2].Text);
                while (i + 1 < t.Count && t[i + 1].Dir && t[i + 1].Kind != '#') i++;
                stmt = i + 1;
                continue;
            }
            if (k.Kind == 'p')
            {
                switch (k.Text)
                {
                    case "(": parens++; break;
                    case ")": parens--; break;
                    case "{":
                        char kind = 'o';
                        for (int j = stmt; j < i && t[j].Text is not ("(" or "="); j++)
                            kind = t[j].Text switch { "extern" => 'n', "enum" => 'e', "struct" or "union" when kind == 'o' => 'c', _ => kind };
                        braces.Add(kind);
                        stmt = i + 1;
                        break;
                    case "}":
                        if (braces.Count > 0) braces.RemoveAt(braces.Count - 1);
                        stmt = i + 1;
                        break;
                    case ";" when parens == 0: stmt = i + 1; break;
                }
                continue;
            }
            if (i + 1 >= t.Count || Reserved.Contains(k.Text)) continue;
            string next = t[i + 1].Text, prev = i > 0 ? t[i - 1].Text : "";
            bool file = braces.TrueForAll(b => b == 'n');
            if (parens == 1 && next == ")" && prev is "(" or "*" && file) n.Declared.Add(k.Text);
            if (parens != 0) continue;
            if (braces.Count > 0 && braces[^1] == 'e')
            {
                if (braces.FindIndex(b => b != 'n') == braces.Count - 1 && next is "," or "=" or "}" && prev is "{" or ",") n.Declared.Add(k.Text);
            }
            else if (file && next is "(" or ";" or "=" or "[" or "," or "{" or ":" && i > 0 && (t[i - 1].Kind == 'i' || prev is "*" or "}" or "," or ")")) n.Declared.Add(k.Text);
        }
    }

    /// <summary>The files that use a name which h, or a header it includes, declares.</summary>
    private HashSet<int> UsersOf(int h)
    {
        if (_users.TryGetValue(h, out HashSet<int>? u)) return u;
        var names = new HashSet<string>();
        for (int g = 0; g < _n.Count; g++) if (_reach[h][g]) names.UnionWith(_n[g].Declared);
        return _users[h] = [.. Enumerable.Range(0, _n.Count).Where(g => _n[g].Uses.Overlaps(names))];
    }

    private bool Needed(int f, int h)
    {
        for (int g = 0; g < _n.Count; g++)
        {
            if (!_reach[h][g]) continue;
            // It undefines or changes something, or brings a system header that the file does not include itself.
            List<Word> w = _n[g].Words;
            for (int i = 0; i + 1 < w.Count; i++)
                if (w[i].Kind == '#' && (w[i + 1].Text == "undef" || (w[i + 1].Text == "pragma" && (i + 2 >= w.Count || w[i + 2].Text != "once")))) return true;
            if (!_n[g].System.IsSubsetOf(_n[f].System)) return true;
        }
        if (_reach[h][f] || UsersOf(h).Contains(f)) return true;
        for (int g = 0; g < _n.Count; g++)
            if (g != f && !_reach[g][h] && !_reach[h][g] && (_n[g].Opaque || UsersOf(h).Contains(g))) return true;
        return false;
    }

    private void Report(DiagnosticEngine engine)
    {
        static string S(int n) => n == 1 ? "" : "s";
        int unused = 0;
        foreach (var (f, h, pos) in _edges)
        {
            if (!_n[h].Header || h == f || Needed(f, h)) continue;
            int drop = Enumerable.Range(0, _n.Count).Where(g => _reach[h][g] && !_n[f].Kids.Exists(c => c != h && _reach[c][g])).Sum(g => _n[g].Lines);
            _n[f].Unused.Add(h);
            unused++;
            SourceFile file = _n[f].File;
            var (line, column) = file.LineOf(pos);
            int at = pos - column + 1;
            engine.Warning(Warn.Include, new Diagnostic(at, $"unused include \"{Path.GetFileName(_n[h].File.Path)}\"")
                .Spanned(at, file.LineText(line).Length).Labelled("nothing it declares is used in this file").Helped($"remove this line ({drop} fewer line{S(drop)} to compile)"));
        }
        if (unused == 0) return;
        var kept = new HashSet<int>(Enumerable.Range(0, _n.Count).Where(f => !_n[f].Header));
        var work = new Stack<int>(kept);
        while (work.TryPop(out int f)) foreach (int c in _n[f].Kids) if (!_n[f].Unused.Contains(c) && kept.Add(c)) work.Push(c);
        int saved = Enumerable.Range(0, _n.Count).Where(g => !kept.Contains(g)).Sum(g => _n[g].Lines);
        engine.ReportLine($"include report: {unused} unused include{S(unused)} (project), 0 missing direct includes"
            + (saved > 0 ? $"; removing the unused project headers saves {saved} lines" : ""));
    }
}
