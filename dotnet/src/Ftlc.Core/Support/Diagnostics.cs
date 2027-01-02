using System.Text;

namespace Ftlc.Support;

/// <summary>A fatal error in the user's program (or an unsupported feature). With a <see cref="Diagnostic"/> the parser
/// may report it and go on after the statement; else it ends the compilation.</summary>
public sealed class CompileError : Exception
{
    public Diagnostic Diagnostic { get; }
    /// <summary>Nothing else is to be tried: the program uses what is not supported.</summary>
    public bool Fatal => Diagnostic.Message.Contains("FTLC does not support", StringComparison.Ordinal);
    /// <summary>The message is already what the user sees.</summary>
    public bool Rendered { get; init; }

    public CompileError(string message) : base(message) =>
        Diagnostic = new Diagnostic(0, message.StartsWith("error: ", StringComparison.Ordinal) ? message[7..] : message);

    public CompileError(Diagnostic d, string where) : base($"{where}: error: {d.Message}") => Diagnostic = d;

    /// <summary>Text under the marks.</summary>
    public CompileError Label(string text) { Diagnostic.Label = text; return this; }
    public CompileError Help(string text) { Diagnostic.Help = text; return this; }
    /// <summary>Marks another place than the error's own.</summary>
    public CompileError Span(int pos, int len = 0) { (Diagnostic.SpanPos, Diagnostic.SpanLen) = (pos, len); return this; }
    /// <summary>The place is just after the token at <paramref name="pos"/>.</summary>
    public CompileError After(int pos) { (Diagnostic.SpanPos, Diagnostic.InsertAfter) = (pos, true); return this; }
    public CompileError Note(string text, int pos = 0, int len = 0) { Diagnostic.Notes.Add(new Note(text, pos, len)); return this; }
    public CompileError Second(int pos, int len, string label) { Diagnostic.Seconds.Add(new Note(label, pos, len)); return this; }
    public CompileError Kind(string kind) { Diagnostic.Kind = kind; return this; }
    public CompileError Fix(Edit e, bool sure = true) { Diagnostic.Fixes.Add(e); Diagnostic.SuggestOnly |= !sure; return this; }
}

/// <summary>A remark that belongs to a diagnostic; at 0 it has no place.</summary>
public readonly record struct Note(string Text, int Pos = 0, int Len = 0, string Kind = "note", string LabelText = "");

public enum EditKind : byte { At, Token, AfterToken, Span, Include }

/// <summary>A change to the source that a diagnostic proposes: <paramref name="Len"/> bytes at a place become a text.</summary>
public readonly record struct Edit(EditKind Kind, string Text, int Pos = 0, int Len = 0);

/// <summary>An error or a warning, before it is rendered. Positions are in the global space of the <see cref="SourceMap"/>.</summary>
public sealed class Diagnostic(int pos, string message)
{
    public int Pos = pos;
    public string Message = message;
    public Warn? Warning;               // null: an error
    public string? Plugin;              // whose warning it is
    public string Flag => Plugin != null ? "plugin-" + Plugin : WarningOptions.Name(Warning!.Value);
    public string Kind = "generic";     // for tools: the JSON form
    public string Label = "", Help = "";
    public int SpanPos, SpanLen;        // what to mark, when it is not the token at Pos
    public bool InsertAfter, HelpLast, SuggestOnly, NoPreview;
    public List<Note> Notes = [], Seconds = [];
    public List<Edit> Fixes = [];

    public Diagnostic Labelled(string text) { Label = text; return this; }
    public Diagnostic Helped(string text) { Help = text; return this; }
    public Diagnostic Spanned(int at, int len = 0) { (SpanPos, SpanLen) = (at, len); return this; }
    public Diagnostic Noted(string text, int at = 0, int len = 0) { Notes.Add(new Note(text, at, len)); return this; }
    public Diagnostic Second(int at, int len, string label) { Seconds.Add(new Note(label, at, len)); return this; }
    public Diagnostic Fixed(Edit e, bool sure = true) { Fixes.Add(e); SuggestOnly |= !sure; return this; }
}

/// <summary>A place for people: the file as diagnostics name it, and line and column (in bytes) from 1.</summary>
public readonly record struct Place(string File, int Line, int Column);

/// <summary>A source file's text, at a range of the one global position space. <see cref="Text"/> is what the lexer reads:
/// without backslash-newlines; places are always those of <see cref="Original"/>.</summary>
public sealed class SourceFile
{
    private int[]? _anchors;   // pairs: an offset in Text, the offset in Original that it came from
    private int[]? _lines;
    private List<(int From, int Delta, string? File)>? _marks;

    /// <summary>With <paramref name="data"/>: no program, so a backslash or a byte order mark is a byte like others.</summary>
    public SourceFile(string path, byte[] original, int basePos, bool data = false, bool cxx = false)
    {
        if (data) { (Path, Original, Text, Base) = (path, original, original, basePos); return; }
        if (original.AsSpan().StartsWith("\uFEFF"u8)) original = original[3..];
        (Path, Base) = (path, basePos);
        Original = original;
        Text = Front.Lexer.JoinLines(original, out _anchors, cxx);
    }

    /// <summary>A text that was read before, at a place of its own.</summary>
    internal SourceFile(string path, SourceFile same, int basePos) => (Path, Original, Text, _anchors, Base, Same) = (path, same.Original, same.Text, same._anchors, basePos, same.Same ?? same);

    /// <summary>The first file with this very text. There: its tokens, while they may be needed again, and the macro whose
    /// definition makes all of it empty (0: not looked for yet, -1: none).</summary>
    internal SourceFile? Same { get; }
    internal Front.Token[]? Tokens;
    internal int Guard;

    /// <summary>A file lexed before, whose text only messages need.</summary>
    internal SourceFile(string path, int length, int basePos, Func<byte[]> read) => (Path, _length, Base, _read) = (path, length, basePos, read);

    private readonly Func<byte[]>? _read;
    private readonly int _length;

    private byte[] Joined()
    {
        byte[] original = _read!();
        if (original.AsSpan().StartsWith("\uFEFF"u8)) original = original[3..];
        Original = original;
        return Front.Lexer.JoinLines(original, out _anchors, false);
    }

    public string Path { get; }
    public byte[] Text { get => field ??= Joined(); private set; }
    public byte[] Original { get { _ = Text; return field!; } private set; }
    public int Length => _read != null ? _length : Text.Length;
    public int Base { get; }
    /// <summary>A header that warnings leave alone: from -isystem, or part of a program compiled before.</summary>
    public bool System { get; set; }
    /// <summary>The #include that this file's text stands for; 0 for a file given to the compiler.</summary>
    public int IncludedAt { get; set; }
    /// <summary>Which of the include directories it is from, for #include_next; -1: from none.</summary>
    public int Dir { get; set; } = -1;

    private int[] Lines
    {
        get
        {
            if (_lines != null) return _lines;
            var l = new List<int> { 0 };
            ReadOnlySpan<byte> s = Original;
            for (int at = 0; s[at..].IndexOf((byte)'\n') is var k and >= 0;) l.Add(at += k + 1);
            return _lines = [.. l];
        }
    }

    public int LineCount => Lines.Length;

    /// <summary>The offset in <see cref="Original"/>.</summary>
    public int Offset(int pos)
    {
        int at = Math.Clamp(pos - Base, 0, Text.Length);
        if (_anchors == null) return at;
        int lo = 0, hi = _anchors.Length / 2;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (_anchors[mid * 2] <= at) lo = mid + 1; else hi = mid;
        }
        return lo == 0 ? at : Math.Min(Original.Length, _anchors[lo * 2 - 1] + at - _anchors[lo * 2 - 2]);
    }

    public (int Line, int Column) LineOf(int pos)
    {
        int at = Offset(pos), k = Array.BinarySearch(Lines, at);
        if (k < 0) k = ~k - 1;
        return (k + 1, at - Lines[k] + 1);
    }

    /// <summary>A line without its end; empty when there is none.</summary>
    public ReadOnlySpan<byte> LineText(int line)
    {
        if (line < 1 || line > Lines.Length) return default;
        int from = Lines[line - 1], to = line < Lines.Length ? Lines[line] - 1 : Original.Length;
        return Original.AsSpan(from, to - from).TrimEnd((byte)'\r');
    }

    /// <summary>A #line: the line after <paramref name="line"/> is number <paramref name="next"/>.</summary>
    public void Mark(int line, int next, string? file) => (_marks ??= []).Add((line, next - line - 1, file ?? _marks.LastOrDefault().File));

    /// <summary>The number and file that #line gives a line.</summary>
    public (string File, int Line) Presumed(int line)
    {
        if (_marks != null)
            for (int k = _marks.Count - 1; k >= 0; k--)
                if (_marks[k].From < line) return (_marks[k].File ?? Path, Math.Max(1, line + _marks[k].Delta));
        return (Path, line);
    }
}

public sealed class SourceMap
{
    private readonly List<SourceFile> _files = [];
    private int _next = 1;

    public SourceMap() { }
    internal SourceMap(Front.ImageReader r, Func<string, byte[]> read)
    {
        for (int n = r.Int(); n > 0; n--)
        {
            string path = r.Text();
            int length = r.Int();
            _files.Add(new SourceFile(path, length, _next, () => read(path)));
            _next += length + 1;
        }
    }

    internal void Save(Front.ImageWriter w)
    {
        w.Int(_files.Count);
        foreach (SourceFile f in _files) { w.Text(f.Path); w.Int(f.Length); }
    }

    public SourceMap(SourceMap seed) { _files.AddRange(seed._files); _next = seed._next; }

    public SourceFile Add(string path, byte[] text, bool data = false, bool cxx = false)
    {
        SourceFile? same = data ? null : Known(text, cxx);
        SourceFile f = same != null ? new SourceFile(path, same, _next) : new SourceFile(path, text, _next, data, cxx);
        if (same == null && !data) _texts[cxx ? 1 : 0][text] = f;
        _next = checked(_next + f.Length + 1);
        _files.Add(f);
        return f;
    }

    // By the array: who reads files gives the same one for the same text.
    private readonly Dictionary<object, SourceFile>[] _texts = [new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance)];
    /// <summary>A list that one preprocessor after the other uses.</summary>
    internal List<Front.Token>? Scratch;
    /// <summary>The macros of built-in headers, by the lines that define them.</summary>
    internal Dictionary<(string[] Lines, bool Cxx, bool Soft), Front.Macro[]> Macros { get; } = [];

    internal SourceFile? Known(byte[] text, bool cxx) => _texts[cxx ? 1 : 0].GetValueOrDefault(text);

    /// <summary>All is preprocessed: what only served to do it faster goes.</summary>
    internal void Forget()
    {
        foreach (var d in _texts) { foreach (SourceFile f in d.Values) f.Tokens = null; d.Clear(); }
        Scratch = null;
        Macros.Clear();
    }

    public SourceFile? Find(int pos)
    {
        int lo = 0, hi = _files.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            SourceFile f = _files[mid];
            if (pos < f.Base) hi = mid - 1;
            else if (pos > f.Base + f.Length) lo = mid + 1;
            else return f;
        }
        return null;
    }

    public SourceFile? Named(string path) => _files.Find(f => f.Path == path);

    /// <summary>Whether the text at <paramref name="a"/> is read before that at <paramref name="b"/>, in one translation unit.</summary>
    public bool Before(int a, int b)
    {
        SourceFile? fa = Find(a), fb = Find(b);
        if (fa == null || fb == null) return false;
        if (fa == fb) return a < b;
        for (var (f, at) = (fa, a); ; at = f.IncludedAt, f = Find(at)!)
        {
            for (var (g, bt) = (fb, b); ; bt = g.IncludedAt, g = Find(bt)!)
            {
                if (f == g) return at <= bt;
                if (g.IncludedAt == 0) break;
            }
            if (f.IncludedAt == 0) return false;
        }
    }

    public Place At(int pos)
    {
        if (Find(pos) is not { } f) return new Place("ftlc", 0, 0);
        var (line, col) = f.LineOf(pos);
        var (name, shown) = f.Presumed(line);
        return new Place(name, shown, col);
    }

    public string Describe(int pos) => At(pos) is { Line: > 0 } p ? $"{p.File}:{p.Line}:{p.Column}" : "ftlc";

    // For work on the compiler itself: where an error comes from.
    private static readonly bool Trace = Environment.GetEnvironmentVariable("FTLC_STACK") == "1";

    public CompileError Error(int pos, string message) => new(new Diagnostic(pos, Trace ? $"{message}\n{Environment.StackTrace}" : message), Describe(pos));
}
