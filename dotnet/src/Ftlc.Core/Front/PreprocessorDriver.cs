using System.Text;
using Ftlc.Support;

namespace Ftlc.Front;

// What the driver sets and asks, pragmas, #line, where headers are, and the text of -E.
public sealed partial class Preprocessor : IMacroTrace
{
    private readonly Dictionary<int, Macro> _uses = [];
    private readonly List<(string Path, bool System)> _read = [];
    private readonly HashSet<string> _readSet = [];
    private int[]? _useOrder;

    /// <summary>Gets warnings, and errors that do not end the preprocessing.</summary>
    public DiagnosticEngine? Engine { get; set; }
    /// <summary>How many of the include directories, from the first, only <c>#include "..."</c> searches: -iquote.</summary>
    public int QuoteCount { get; init; }
    /// <summary>From which of the include directories headers count as system headers: -isystem.</summary>
    public int SystemFrom { get; init; } = int.MaxValue;
    /// <summary>__STDC_VERSION__; 0 for C90. Before C23 its new keywords are names like others, but for the macros of headers.</summary>
    public int StdC { get; init; } = 202311;
    public IReadOnlyList<(string From, string To)> PrefixMap { get; init; } = [];

    private string Mapped(string file)
    {
        for (int k = PrefixMap.Count - 1; k >= 0; k--)
            if (file.StartsWith(PrefixMap[k].From, StringComparison.Ordinal)) return PrefixMap[k].To + file[PrefixMap[k].From.Length..];
        return file;
    }
    /// <summary>For -E: pragmas and built-in headers stay in the output.</summary>
    public bool Verbatim { get; init; }
    /// <summary>The header files that were read, in order.</summary>
    public IReadOnlyList<(string Path, bool System)> HeadersRead => _read;
    /// <summary>For -Winclude: every #include of a file, also of one that is not read again.</summary>
    public List<(int Pos, string Path)>? Followed { get; init; }

    private static readonly (string Word, int Since, string Header)[] LaterWords =
    [
        ("bool", 202311, "stdbool.h"), ("true", 202311, "stdbool.h"), ("false", 202311, "stdbool.h"), ("nullptr", 202311, ""), ("constexpr", 202311, ""),
        ("alignas", 202311, "stdalign.h"), ("alignof", 202311, "stdalign.h"), ("static_assert", 202311, "assert.h"), ("thread_local", 202311, "threads.h"),
        ("typeof_unqual", 202311, ""), ("restrict", 199901, ""), ("inline", 199901, ""),
    ];

    /// <summary>Makes ordinary names of what is no keyword yet in the standard asked for: names that print the same.</summary>
    private void Demote(List<Token> tokens)
    {
        if (StdC >= 202311) return;
        var to = new Dictionary<int, int>();
        foreach (var (w, since, header) in LaterWords)
            if (StdC < since && !_builtinRead.Contains(header) && !(w == "inline" && !Strict)) to[_names.Intern(w)] = _names.Intern(w + "\u200b");
        if (Strict && StdC < 202311) to[_names.Intern("typeof")] = _names.Intern("typeof\u200b");
        if (Strict && StdC < 202311) to[_names.Intern("asm")] = _names.Intern("asm\u200b");
        foreach (ref Token t in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(tokens))
            if (t.Kind == Tok.Ident && t.Sym < (int)Kw.Count && to.TryGetValue(t.Sym, out int s)) t.Sym = s;
    }

    private bool Strict => _macros.ContainsKey(_names.Intern("__STRICT_ANSI__"));
    private readonly HashSet<string> _builtinRead = [];
    public IReadOnlySet<string> Included => _builtinRead;

    private void NoteHeader(string path, bool system) { if (_readSet.Add(path)) _read.Add((path, system)); }

    /// <summary>The path of a header, and the number of the directory it is in.</summary>
    private string? Resolve(string name, bool angled, int pos, bool next, out int dir)
    {
        dir = -1;
        if (Path.IsPathRooted(name)) return _files.Read(name) != null ? name : null;
        SourceFile? from = _map.Find(pos);
        if (!angled && !next && from != null)
        {
            string p = Path.Combine(Path.GetDirectoryName(from.Path) ?? "", name);
            if (_files.Read(p) != null) { dir = from.Dir; return p; }
        }
        for (dir = next && from != null ? from.Dir + 1 : angled ? QuoteCount : 0; dir < _includeDirs.Count; dir++)
        {
            string p = Path.Combine(_includeDirs[dir], name);
            if (_files.Read(p) != null) return p;
        }
        dir = -1;
        return null;
    }

    private CompileError NotFound(string name, int pos)
    {
        CompileError e = _map.Error(pos, $"'{name}' file not found");
        var s = new Suggester(name);
        foreach (string h in KnownHeaders.Value) s.Consider(h);
        return s.Unique ? e.Help($"did you mean <{s.Best}>?") : e;
    }

    /// <summary>A file that -include names: before the source.</summary>
    public SourceFile Forced(string name)
    {
        string? path = _files.Read(name) != null ? name : null;
        int dir = -1;
        for (int k = 0; path == null && k < _includeDirs.Count; k++)
            if (_files.Read(Path.Combine(_includeDirs[k], name)) != null) (path, dir) = (Path.Combine(_includeDirs[k], name), k);
        if (path == null)
        {
            if (!IsBuiltinHeader(name)) throw new CompileError($"'{name}' file not found");
            return _map.Add("<command line>", Encoding.UTF8.GetBytes($"#include <{name}>\n"));
        }
        SourceFile f = _map.Add(path, _files.Read(path)!, cxx: Cxx);
        f.Dir = dir;
        NoteHeader(path, false);
        return f;
    }

    // ---- pragmas and #line ----

    private bool Word(ReadOnlySpan<Token> t, int k, string w) => k < t.Length && t[k].Kind == Tok.Ident && _names.Name(t[k].Sym) == w;

    private string Literal(in Token t) => Unquote(_names.Name(t.Sym));

    /// <summary>The text of a string literal of the simple kind that pragmas have.</summary>
    private static string Unquote(string s)
    {
        int q = s.IndexOf('"');
        if (q < 0 || s.Length < q + 2) return "";
        var o = new StringBuilder();
        for (int k = q + 1; k < s.Length - 1; k++) o.Append(s[k] == '\\' && s[k + 1] is '\\' or '"' ? s[++k] : s[k]);
        return o.ToString();
    }

    private void NamedPragma(ReadOnlySpan<Token> t, int pos)
    {
        bool gcc = Word(t, 0, "GCC");
        if ((gcc || Word(t, 0, "clang")) && Word(t, 1, "diagnostic"))
        {
            if (t.Length > 2 && t[2].Kind == Tok.Ident) Engine?.Pragma(pos, _names.Name(t[2].Sym), t.Length > 3 && t[3].Kind == Tok.Str ? Literal(t[3]) : null);
            return;
        }
        if (gcc && Word(t, 1, "system_header") && _map.Find(pos) is { IncludedAt: > 0 } f) { f.System = true; return; }
        if (gcc && Word(t, 1, "poison"))
        {
            foreach (ref readonly Token x in t[2..])
            {
                if (x.Kind != Tok.Ident) continue;
                (_poisoned ??= []).Add(x.Sym);
                _macros[x.Sym] = new Macro { Name = x.Sym, Special = Special.Poisoned };
            }
            return;
        }
        int at = gcc ? 1 : 0, level = gcc ? Word(t, 1, "error") ? 2 : Word(t, 1, "warning") ? 1 : -1 : Word(t, 0, "message") ? 0 : -1;
        if (level < 0) return;
        var text = new StringBuilder();
        for (int k = at + 1; k < t.Length; k++) if (t[k].Kind == Tok.Str) text.Append(Literal(t[k]));
        int first = at;
        for (int k = t.Length - 1; k > at; k--) if (t[k].Kind == Tok.Str) first = k;
        if (level == 2) { Report(t[first].Pos, text.ToString()); return; }
        if (level == 1) Engine?.PlainWarning(new Diagnostic(t[first].Pos, text.ToString()));
        else Engine?.ReportLine($"{_map.Describe(pos)}: note: '#pragma message: {text}'");
    }

    private HashSet<int>? _poisoned;

    private void Report(int pos, string message)
    {
        CompileError e = _map.Error(pos, message);
        if (Engine == null) throw e;
        Engine.Error(e.Diagnostic);
    }

    /// <summary>_Pragma("..."): the directive that the string spells.</summary>
    private void PragmaOperator(List<Token> arg, int pos)
    {
        if (arg is not [{ Kind: Tok.Str }]) arg = [.. ExpandList(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(arg))];
        if (arg is not [{ Kind: Tok.Str } s]) throw _map.Error(pos, "_Pragma takes a parenthesized string literal");
        Token[] line = Lexer.Lex(new SourceFile("<pragma>", Encoding.UTF8.GetBytes("#pragma " + Literal(s)), 1), _names, _map);
        for (int k = 0; k < line.Length; k++) line[k].Pos = pos;
        Push(new Source { Tokens = line, End = line.Length - 1, IsFile = true });
        Directive(null, _conds);
    }

    private void LineDirective(ReadOnlySpan<Token> t, in Token at)
    {
        if (t.Length > 0 && t[0].Kind == Tok.Ident) t = ExpandList(t);
        if (t.Length == 0) throw _map.Error(at.Pos, "unexpected end of line after #line");
        if (t[0].Kind != Tok.Num || !long.TryParse(_names.Name(t[0].Sym), out long n)) throw _map.Error(t[0].Pos, $"\"{Spell(t[..1])}\" after #line is not a positive integer");
        if (n > int.MaxValue) throw _map.Error(t[0].Pos, "line number out of range");
        if (t.Length > 1 && t[1].Kind != Tok.Str) throw _map.Error(t[1].Pos, $"invalid filename \"{Spell(t.Slice(1, 1))}\"");
        if (t.Length > 2 && at.Kind != Tok.Num) Engine?.PlainWarning(new Diagnostic(t[2].Pos, "extra tokens at end of #line directive"));
        if (_map.Find(at.Pos) is { } f) f.Mark(f.LineOf(at.Pos).Line, (int)n, t.Length > 1 ? Literal(t[1]) : null);
    }

    // ---- where macros are used ----

    (string, int)? IMacroTrace.UseAt(int pos) =>
        _uses.TryGetValue(pos, out Macro? m) && m.Special == Special.None ? (_names.Name(m.Name), InUserFile(m.Pos) ? m.Pos : 0) : null;

    private bool InUserFile(int pos) => _map.Find(pos) is { } f && !f.Path.StartsWith('<');

    (int, string)? IMacroTrace.Spelled(int use, string word)
    {
        if (!_uses.TryGetValue(use, out Macro? top)) return null;
        int w = _names.Intern(word);
        var seen = new HashSet<Macro> { top };
        var todo = new Queue<Macro>(seen);
        while (todo.TryDequeue(out Macro? m))
            foreach (ref readonly Token t in m.Body.AsSpan())
            {
                if (t.Kind != Tok.Ident || (m.Params != null && Array.IndexOf(m.Params, t.Sym) >= 0)) continue;
                if (t.Sym == w) return InUserFile(t.Pos) ? (t.Pos, _names.Name(m.Name)) : null;
                if (_macros.TryGetValue(t.Sym, out Macro? x) && seen.Add(x)) todo.Enqueue(x);
            }
        return null;
    }

    IEnumerable<int> IMacroTrace.UsesIn(int from, int to)
    {
        if (_useOrder?.Length != _uses.Count) _useOrder = [.. _uses.Keys.Order()];
        int k = Array.BinarySearch(_useOrder, from);
        for (k = k < 0 ? ~k : k; k < _useOrder.Length && _useOrder[k] < to; k++) yield return _useOrder[k];
    }

    // ---- -E ----

    /// <summary>The tokens as text again, with line markers unless <paramref name="noMarkers"/>.</summary>
    public string Print(ReadOnlySpan<Token> tokens, bool noMarkers)
    {
        var o = new StringBuilder();
        string file = "";
        int line = 0;
        Token last = default;
        foreach (ref readonly Token t in tokens)
        {
            if (t.Kind == Tok.Eof) break;
            Place p = _map.At(t.Pos);
            bool start = last.Kind == Tok.Eof || t.LineStart || WholeLine(t) || WholeLine(last) || p.File != file;
            if (start)
            {
                if (last.Kind != Tok.Eof) { o.Append('\n'); line++; }
                if (!noMarkers && (p.File != file || p.Line != line))
                {
                    if (p.File == file && p.Line > line && p.Line - line <= 1) o.Append('\n', p.Line - line);
                    else o.Append("# ").Append(p.Line).Append(" \"").Append(p.File.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append("\"\n");
                }
                (file, line) = (p.File, p.Line);
                if (!WholeLine(t)) o.Append(' ', Math.Clamp(p.Column - 1, 0, 80));
            }
            else if (t.Space || Glues(last, t)) o.Append(' ');
            o.Append(Encoding.UTF8.GetString(Text(t)));
            last = t;
        }
        if (o.Length > 0) o.Append('\n');
        return o.ToString();
    }

    /// <summary>An #include or #pragma that -E keeps, as one token; not a character that C has no use for.</summary>
    private bool WholeLine(in Token t) => t.Kind == Tok.Other && Text(t) is [(byte)'#', _, ..];

    /// <summary>Whether two tokens without a space between them would be read as others.</summary>
    private bool Glues(in Token a, in Token b)
    {
        ReadOnlySpan<byte> x = Text(a), y = Text(b);
        if (x.Length == 0 || y.Length == 0) return false;
        byte p = x[^1], q = y[0];
        static bool Name(byte c) => char.IsAsciiLetterOrDigit((char)c) || c is (byte)'_' or >= 0x80;
        if (Name(p) && (Name(q) || q is (byte)'"' or (byte)'\'')) return true;
        if (a.Kind == Tok.Num && q is (byte)'.' or (byte)'+' or (byte)'-') return a.Kind == Tok.Num;
        return "+-<>=&|#.:/".Contains((char)p) && (q == p || q == '=' || (p == '-' && q == '>') || (p == '/' && q == '*') || (p == '.' && char.IsAsciiDigit((char)q)));
    }

    /// <summary>For -dM: every macro as a #define.</summary>
    public string PrintMacros()
    {
        var o = new StringBuilder();
        foreach (Macro m in _macros.Values.Where(m => m.Special == Special.None).OrderBy(m => _names.Name(m.Name), StringComparer.Ordinal))
        {
            o.Append("#define ").Append(_names.Name(m.Name));
            if (m.Params != null)
            {
                string[] ps = [.. m.Params.Select(p => _names.Name(p))];
                if (m.Variadic) ps[^1] = ps[^1] == "__VA_ARGS__" ? "..." : ps[^1] + "...";
                o.Append('(').AppendJoin(", ", ps).Append(')');
            }
            if (m.Body.Length > 0) o.Append(' ').Append(Spell(m.Body));
            o.Append('\n');
        }
        return o.ToString();
    }
}
