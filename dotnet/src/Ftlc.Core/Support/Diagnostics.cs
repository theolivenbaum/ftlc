using System.Text;

namespace Ftlc.Support;

/// <summary>A fatal error in the user's program (or an unsupported feature): the driver prints it and exits 1.</summary>
public sealed class CompileError(string message) : Exception(message)
{
    /// <summary>Nothing else is to be tried: the program uses what is not supported.</summary>
    public bool Fatal { get; } = message.Contains("FTLC does not support", StringComparison.Ordinal);
}

/// <summary>A source file's text, at a range of the one global position space.</summary>
public sealed class SourceFile(string path, byte[] text, int basePos)
{
    public string Path { get; } = path;
    public byte[] Text { get; } = text;
    public int Base { get; } = basePos;

    public (int Line, int Column) LineOf(int pos)
    {
        ReadOnlySpan<byte> before = Text.AsSpan(0, Math.Clamp(pos - Base, 0, Text.Length));
        return (before.Count((byte)'\n') + 1, before.Length - (before.LastIndexOf((byte)'\n') + 1) + 1);
    }
}

public sealed class SourceMap
{
    private readonly List<SourceFile> _files = [];
    private int _next = 1;

    public SourceMap() { }
    public SourceMap(SourceMap seed) { _files.AddRange(seed._files); _next = seed._next; }

    public SourceFile Add(string path, byte[] text)
    {
        var f = new SourceFile(path, text, _next);
        _next = checked(_next + text.Length + 1);
        _files.Add(f);
        return f;
    }

    public SourceFile? Find(int pos)
    {
        int lo = 0, hi = _files.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            SourceFile f = _files[mid];
            if (pos < f.Base) hi = mid - 1;
            else if (pos > f.Base + f.Text.Length) lo = mid + 1;
            else return f;
        }
        return null;
    }

    public string Describe(int pos)
    {
        if (Find(pos) is not { } f) return "ftlc";
        var (line, col) = f.LineOf(pos);
        return $"{f.Path}:{line}:{col}";
    }

    private static readonly bool Trace = Environment.GetEnvironmentVariable("FTLC_STACK") == "1";

    public CompileError Error(int pos, string message)
    {
        var sb = new StringBuilder($"{Describe(pos)}: error: {message}");
        if (Find(pos) is { } f)
        {
            var (line, col) = f.LineOf(pos);
            int start = pos - f.Base - (col - 1);
            ReadOnlySpan<byte> rest = f.Text.AsSpan(start);
            int end = rest.IndexOf((byte)'\n');
            string text = Encoding.UTF8.GetString(end < 0 ? rest : rest[..end]);
            if (text.Length < 400) sb.Append($"\n{line,5} | {text}\n      | {new string(' ', col - 1)}^");
        }
        // For work on the compiler itself: where the error comes from.
        if (Trace) sb.Append('\n').Append(Environment.StackTrace);
        return new CompileError(sb.ToString());
    }
}
