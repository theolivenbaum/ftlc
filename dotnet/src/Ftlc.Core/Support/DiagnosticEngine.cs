using System.Text;

namespace Ftlc.Support;

public enum FixMode : byte { Off, Apply, DryRun }

/// <summary>How diagnostics are counted and shown.</summary>
public sealed class DiagnosticOptions
{
    public WarningOptions Warnings { get; init; } = new();
    public bool Color { get; set; }
    /// <summary>-Wno-implicit-function-declaration: the library's functions need no header.</summary>
    public bool ImplicitCalls { get; set; }
    public bool Json { get; set; }
    /// <summary>Stops after this many errors.</summary>
    public int ErrorLimit { get; set; } = 20;
    /// <summary>--all-warnings: no folding of many warnings of one kind.</summary>
    public bool AllWarnings { get; set; }
    public FixMode Fix { get; set; }
    /// <summary>The sources given to the driver: --fix changes these, and what is below the current directory.</summary>
    public IReadOnlyList<string> FixInputs { get; set; } = [];
}

/// <summary>Where names of macros were expanded: an error in an expansion is explained with the macro's text.</summary>
public interface IMacroTrace
{
    /// <summary>The macro whose use is at <paramref name="pos"/>: its name, and where that is defined.</summary>
    (string Name, int Defined)? UseAt(int pos);
    /// <summary>Where <paramref name="word"/> is written in the macro used at a place, or in one that it uses.</summary>
    (int Pos, string Macro)? Spelled(int use, string word);
    /// <summary>What wrote the code at a place, and where it was asked to.</summary>
    (string What, int At)? ExpansionAt(int pos);
    /// <summary>The places of uses between two positions, in order.</summary>
    IEnumerable<int> UsesIn(int from, int to);
}

/// <summary>Collects a compilation's diagnostics, as text (or JSON) in <see cref="Text"/>. The rules on what to show when
/// there is much of it are the original's (src/support/diag.cpp).</summary>
public sealed partial class DiagnosticEngine(SourceMap map, DiagnosticOptions options)
{
    private const int ShownPerKind = 3, SummaryThreshold = 20;

    private struct Entry { public string Text; public int Tag, Nth, FollowOns, Ordinal; }

    private enum Level : byte { None, Ignored, Warning, Error }
    private enum PragmaOp : byte { Push, Pop, Set }

    private readonly SourceMap _map = map;
    private readonly DiagnosticOptions _o = options;
    private readonly List<Entry> _out = [];
    private readonly int[] _kindCount = new int[(int)Warn.Count];
    private readonly List<int>?[] _kindHidden = new List<int>?[(int)Warn.Count];
    private readonly Dictionary<int, int> _errorAt = [];
    private readonly HashSet<(string, int, int, Warn, string)> _seen = [];
    private readonly List<(int Pos, PragmaOp Op, Level Level, Warn W)> _pragmas = [];
    private bool _printed, _limitHit;
    private int _warningErrors, _signReported, _perfHidden, _perfShown;

    public IMacroTrace? Macros { get; set; }
    public WarningOptions Warnings => _o.Warnings;
    public int Errors { get; private set; }
    public int WarningCount { get; private set; }
    public int FollowOns { get; private set; }
    /// <summary>Comparisons of signed and unsigned that a check of the values showed harmless.</summary>
    public int ProvenSafe { get; set; }
    public bool LimitReached => Errors >= _o.ErrorLimit;
    public bool Fixing => _o.Fix != FixMode.Off;

    // ---- errors ----

    /// <summary>Reports an error, unless one at that place was reported before.</summary>
    public void Error(Diagnostic d)
    {
        if (d.Pos != 0 && _errorAt.TryGetValue(d.Pos, out int cause)) { FollowOn(cause); return; }
        Errors++;
        if (d.Pos != 0) _errorAt.TryAdd(d.Pos, Errors);
        Add(d, null, -1);
        if (LimitReached) _limitHit = true;
    }

    /// <summary>An error that error number <paramref name="cause"/> explains: only counted.</summary>
    public void FollowOn(int cause)
    {
        FollowOns++;
        Span<Entry> o = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_out);
        int last = -1;
        for (int k = 0; k < o.Length; k++)
        {
            if (o[k].Tag != -1) continue;
            last = k;
            if (o[k].Ordinal == cause) break;
        }
        if (last >= 0) o[last].FollowOns++;
    }

    // ---- warnings ----

    /// <summary>Whether a warning may be wanted anywhere: the first and cheap question.</summary>
    public bool On(Warn w) => _o.Warnings.On(w) || (!_o.Warnings.None && _pragmas.Count > 0 && _pragmas.Exists(p => p.Op == PragmaOp.Set && p.W == w && p.Level > Level.Ignored));

    public bool Asked(Warn w) => _o.Warnings.Asked(w) || (!_o.Warnings.On(w) && On(w));

    public bool Ignored(Warn w, int pos) => LevelAt(w, pos) is Level.Ignored || (LevelAt(w, pos) == Level.None && !_o.Warnings.On(w));

    public void Warning(Warn w, Diagnostic d)
    {
        if (!On(w)) return;
        Level level = LevelAt(w, d.Pos);
        if (level == Level.Ignored || (level == Level.None && !_o.Warnings.On(w)) || _map.Find(d.Pos) is { System: true }) return;
        bool error = level == Level.Error || (level == Level.None && _o.Warnings.IsError(w));
        Place at = _map.At(d.Pos);
        if (!_seen.Add((at.File, at.Line, at.Column, w, d.Message))) return;
        if (w == Warn.SignCompare) _signReported++;
        if (w == Warn.Perf && ++_perfShown > 10) { _perfHidden++; return; }
        if (error) { Errors++; _warningErrors++; } else WarningCount++;
        d.Warning = w;
        Add(d, w, error ? -1 : (int)w);
    }

    /// <summary>A warning of a plugin: -Wno-plugin-NAME turns it off.</summary>
    public void PluginWarning(string plugin, Diagnostic d)
    {
        if (!_o.Warnings.OnFor(plugin)) return;
        d.Plugin = plugin;
        Warning(Warn.Plugin, d);
    }

    /// <summary>A warning that no option names; only -w turns it off.</summary>
    public bool ImplicitCalls => _o.ImplicitCalls;

    public void PlainWarning(Diagnostic d)
    {
        if (_o.Warnings.None || _map.Find(d.Pos) is { System: true }) return;
        if (_o.Warnings.AllErrors) { Errors++; _warningErrors++; } else WarningCount++;
        Add(d, null, _o.Warnings.AllErrors ? -1 : -3);
    }

    // ---- #pragma GCC diagnostic ----

    /// <summary>The words after "#pragma GCC diagnostic" (or clang's).</summary>
    public void Pragma(int pos, string op, string? name)
    {
        if (op == "push") { _pragmas.Add((pos, PragmaOp.Push, Level.None, 0)); return; }
        if (op == "pop") { _pragmas.Add((pos, PragmaOp.Pop, Level.None, 0)); return; }
        Level level = op switch { "ignored" => Level.Ignored, "warning" => Level.Warning, "error" => Level.Error, _ => Level.None };
        if (level == Level.None || name == null || !name.StartsWith("-W", StringComparison.Ordinal)) return;
        name = name[2..];
        if (name.StartsWith("error=", StringComparison.Ordinal)) { name = name[6..]; level = Level.Error; }
        foreach (Warn w in _o.Warnings.InPragma(name)) _pragmas.Add((pos, PragmaOp.Set, level, w));
    }

    private Level LevelAt(Warn w, int pos)
    {
        if (_pragmas.Count == 0 || pos == 0) return Level.None;
        var stack = new Stack<Level>();
        Level now = Level.None;
        foreach (var p in _pragmas)
        {
            if (!_map.Before(p.Pos, pos)) continue;
            if (p.Op == PragmaOp.Push) stack.Push(now);
            else if (p.Op == PragmaOp.Pop) now = stack.TryPop(out Level l) ? l : Level.None;
            else if (p.W == w) now = p.Level;
        }
        return now;
    }

    // ---- output ----

    private void Add(Diagnostic d, Warn? w, int tag)
    {
        Finish(d, tag == -1);
        string text = _o.Json ? RenderJson(d, tag == -1) : RenderText(d, tag == -1);
        var e = new Entry { Text = text, Tag = tag, Ordinal = tag == -1 ? Errors : 0 };
        if (tag >= 0)
        {
            e.Nth = _kindCount[tag]++;
            if (e.Nth >= ShownPerKind && (_kindHidden[tag] ??= []).Count < 4) _kindHidden[tag]!.Add(d.Pos);
        }
        _out.Add(e);
    }

    /// <summary>A line of its own between the diagnostics: for reports.</summary>
    public void ReportLine(string text)
    {
        if (_o.Warnings.None || _o.Json) return;
        _out.Add(new Entry { Text = (_printed ? "\n" : "") + S.Bold + text + S.Reset + "\n", Tag = -2 });
        _printed = true;
    }

    private static string Plural(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    /// <summary>All diagnostics and the summary line.</summary>
    public string Text()
    {
        var sb = new StringBuilder();
        int total = _kindCount.Sum();
        bool fold = !_o.Json && !_o.AllWarnings && total > SummaryThreshold;
        foreach (Entry e in _out)
        {
            if (fold && e.Tag >= 0 && e.Nth >= ShownPerKind) continue;
            sb.Append(e.Text);
            if (e.FollowOns > 0 && !_o.Json) sb.Append($"    {S.Blue}note:{S.Reset} {Plural(e.FollowOns, "follow-on error")} suppressed\n");
        }
        if (fold) KindSummary(sb, total);
        if (!_o.Json && _printed) Summary(sb);
        return sb.ToString();
    }

    private void KindSummary(StringBuilder sb, int total)
    {
        int hidden = _kindCount.Sum(n => Math.Max(0, n - ShownPerKind));
        sb.Append($"\n{S.Bold}warning summary:{S.Reset} {total} warnings, {hidden} not shown (only {ShownPerKind} of each kind; {S.Cyan}--all-warnings{S.Reset} shows all)\n");
        int width = 0, first = -1;
        for (int k = 0; k < _kindCount.Length; k++)
            if (_kindCount[k] > 0) { width = Math.Max(width, WarningOptions.Name((Warn)k).Length); if (first < 0) first = k; }
        string? main = null;
        for (int k = 0; k < _kindCount.Length; k++)
        {
            int n = _kindCount[k];
            if (n == 0) continue;
            string name = WarningOptions.Name((Warn)k);
            sb.Append($"  {S.Yellow}-W{name}{S.Reset}").Append(' ', width - name.Length + 1).Append($"{n,4}");
            if (_kindHidden[k] is { } l)
            {
                sb.Append(l.Count > 1 ? "  also lines " : "  also line ");
                main ??= MainFile();
                for (int i = 0; i < l.Count; i++)
                {
                    Place p = _map.At(l[i]);
                    sb.Append(i > 0 ? ", " : "").Append(p.File != main ? Path.GetFileName(p.File) + ":" : "").Append(p.Line);
                }
                if (n - ShownPerKind > l.Count) sb.Append(", ...");
            }
            sb.Append('\n');
        }
        sb.Append($"  {S.Dim}(-Wno-<name> turns one off, e.g. -Wno-{WarningOptions.Name((Warn)first)}){S.Reset}\n");
    }

    /// <summary>The first source of the user, whose name need not be repeated.</summary>
    public string MainPath { get; set; } = "";
    private string MainFile() => MainPath;

    private void Summary(StringBuilder sb)
    {
        sb.Append('\n');
        if (Errors > 0) sb.Append(S.Red).Append(Plural(Errors, "error")).Append(S.Reset);
        if (Errors > 0 && WarningCount > 0) sb.Append(", ");
        if (WarningCount > 0) sb.Append(S.Yellow).Append(Plural(WarningCount, "warning")).Append(S.Reset);
        if (_limitHit) sb.Append($"{S.Dim} (error limit reached){S.Reset}");
        if (ProvenSafe > 0 && _signReported > 0)
            sb.Append($"{S.Dim} ({Plural(ProvenSafe, "more signed/unsigned comparison")}{(ProvenSafe == 1 ? " was" : " were")} proven safe and not reported){S.Reset}");
        if (_perfHidden > 0) sb.Append($"{S.Dim} ({Plural(_perfHidden, "more -Wperf warning")} not shown){S.Reset}");
        if (_o.Fix == FixMode.Off && _fixes.Count > 0) sb.Append($"{S.Dim}; {S.Reset}{S.Bold}ftlc --fix{S.Reset}{S.Dim} fixes {_fixes.Count}{S.Reset}");
        sb.Append('\n');
        if (_warningErrors > 0) sb.Append($"{S.Bold}ftlc: {S.Reset}{(_o.Warnings.AllErrors ? "all" : "some")} warnings being treated as errors\n");
    }
}
