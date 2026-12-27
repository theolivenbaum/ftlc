namespace Ftlc.Fuzz;

public sealed record Failure(Tool Tool, string Why);

public sealed record Report(string? Skipped, List<Failure> Failures);

/// <summary>Builds a program with every compiler and compares what it prints.</summary>
public sealed class Checker(IReadOnlyList<Tool> tools, bool cxx = false)
{
    private External
        Gcc = new("gcc", cxx ? "g++" : "gcc", [.. cxx ? Cxx : [], "-w", "-O0", "-ffp-contract=off"]),
        Clang = new("clang", cxx ? "clang++" : "clang", [.. cxx ? Cxx : [], "-w", "-O2", "-ffp-contract=off"]),
        Sanitized = new("ubsan", cxx ? "g++" : "gcc", [.. cxx ? Cxx : [], "-w", "-O1", "-ffp-contract=off", "-fsanitize=undefined,address", "-fno-sanitize=float-cast-overflow", "-fno-sanitize-recover=all"]);

    private static readonly string[] Cxx = ["-std=c++23"];
    private readonly string _ext = cxx ? ".cpp" : ".c";

    /// <summary>The library's headers once and for all, which are most of what the judges read.</summary>
    public async Task PrepareAsync(CancellationToken ct)
    {
        if (!cxx) return;
        string dir = Path.Combine(Path.GetTempPath(), $"ftlc-fuzz-{Environment.ProcessId}-pch"), header = Path.Combine(dir, "pre.hpp");
        Directory.CreateDirectory(header + ".gch");
        await File.WriteAllTextAsync(header, string.Concat(GeneratorCxx.Prelude.Split('\n').Where(l => l.StartsWith("#include", StringComparison.Ordinal)).Select(l => l + "\n")), ct);
        foreach (External t in (External[])[Gcc, Sanitized]) if (await Proc.RunAsync(t.Path, [.. t.Flags, "-x", "c++-header", header, "-o", Path.Combine(header + ".gch", t.Name)], 100, ct) is { Ok: false } o) throw new InvalidOperationException(o.Text);
        if (await Proc.RunAsync(Clang.Path, [.. Clang.Flags, "-x", "c++-header", header, "-o", header + ".pch"], 100, ct) is { Ok: false } c) throw new InvalidOperationException(c.Text);
        (Gcc, Sanitized) = (Gcc with { Flags = [.. Gcc.Flags, "-include", header] }, Sanitized with { Flags = [.. Sanitized.Flags, "-include", header] });
        Clang = Clang with { Flags = [.. Clang.Flags, "-include-pch", header + ".pch"] };
    }

    // For programs whose first line is "// c23".
    private static readonly External
        Gcc23 = new("gcc", "gcc-14", ["-std=gnu2x", .. Gcc.Flags]), Clang23 = new("clang", "clang", ["-std=gnu2x", .. Clang.Flags]), Sanitized23 = new("ubsan", "gcc-14", ["-std=gnu2x", .. Sanitized.Flags]);

    private static bool IsC23(string source) => File.ReadLines(source).First() == "// c23";

    private string Work(int worker)
    {
        string d = Path.Combine(Path.GetTempPath(), $"ftlc-fuzz-{Environment.ProcessId}-{worker}");
        Directory.CreateDirectory(d);
        return d;
    }

    private static async Task<Outcome> TryAsync(Tool t, string source, string work, CancellationToken ct)
    {
        string exe = Path.Combine(work, t.Name);
        Outcome b = await t.BuildAsync(source, exe, ct);
        return b.Ok ? await Proc.RunAsync(exe, [], 10, ct) : b;
    }

    /// <summary>What the program must print; null when the two judges do not agree.</summary>
    public async Task<(string? Expected, string? Why)> JudgeAsync(string source, string work, CancellationToken ct)
    {
        Outcome g = await TryAsync(IsC23(source) ? Gcc23 : Gcc, source, work, ct);
        if (!g.Ok) return (null, "gcc: " + g.Text);
        Outcome c = await TryAsync(IsC23(source) ? Clang23 : Clang, source, work, ct);
        if (!c.Ok) return (null, "clang: " + c.Text);
        return g.Text == c.Text ? (g.Text, null) : (null, "gcc and clang differ: " + Difference(g.Text, c.Text));
    }

    public async Task<Report> CheckAsync(Node program, int worker, CancellationToken ct)
    {
        string work = Work(worker), source = Path.Combine(work, "p" + _ext);
        await File.WriteAllTextAsync(source, program.ToString(), ct);
        // C++ takes the judges seconds: Clang is asked only when GCC and the port differ.
        var (expected, why) = cxx ? await TryAsync(Gcc, source, work, ct) is { Ok: true } g ? (g.Text, null) : (null, "gcc failed") : await JudgeAsync(source, work, ct);
        if (expected == null) return new Report(why, []);
        var l = new List<Failure>();
        foreach (Tool t in tools)
        {
            Outcome o = await TryAsync(t, source, work, ct);
            if (!o.Ok) l.Add(new Failure(t, o.Text.Length > 300 ? o.Text[..300] : o.Text));
            else if (o.Text != expected) l.Add(new Failure(t, Difference(expected, o.Text)));
        }
        if (cxx && l.Count > 0 && await TryAsync(Clang, source, work, ct) is var c && (!c.Ok || c.Text != expected)) return new Report("gcc and clang differ: " + Difference(expected, c.Text), []);
        // Undefined behaviour would be the generator's mistake, not the compiler's.
        if (l.Count > 0 && await TryAsync(IsC23(source) ? Sanitized23 : Sanitized, source, work, ct) is { Ok: false } u) return new Report("undefined: " + u.Text, []);
        return new Report(null, l);
    }

    /// <summary>Whether a smaller program still shows a failure of the same kind.</summary>
    public async Task<bool> StillFailsAsync(Node program, Tool t, bool wrongOutput, int worker, CancellationToken ct, bool quick = false)
    {
        string work = Work(worker), source = Path.Combine(work, "r" + _ext);
        await File.WriteAllTextAsync(source, program.ToString(), ct);
        Outcome o = await TryAsync(t, source, work, ct);
        if (wrongOutput != (o.Ok || !o.Text.StartsWith("compile:", StringComparison.Ordinal))) return false;
        // Most smaller programs do not fail: the port without optimization says so sooner than two compilers.
        if (o.Ok && t is Port { Level: > 0 } && await TryAsync(new Port(0), source, work, ct) is { Ok: true } p)
        {
            if (p.Text == o.Text) return false;
            if (quick) return true;
        }
        if (await JudgeAsync(source, work, ct) is not { Expected: { } e } || (o.Ok && o.Text == e)) return false;
        return await TryAsync(IsC23(source) ? Sanitized23 : Sanitized, source, work, ct) is { Ok: true } s && s.Text == e;
    }

    private static string Difference(string a, string b)
    {
        string[] x = a.Split('\n'), y = b.Split('\n');
        for (int k = 0; k < Math.Min(x.Length, y.Length); k++) if (x[k] != y[k]) return $"'{x[k]}' is '{y[k]}'";
        return $"{x.Length} lines are {y.Length}";
    }
}

/// <summary>Makes a failing program small: removes statements, replaces expressions by simpler ones, while it fails.</summary>
public sealed class Reducer(Checker checker, Tool tool, int worker)
{
    /// <summary>First with the port's own unoptimized code as the judge, which is fast; when the others do not confirm what
    /// comes out, again with them.</summary>
    public async Task<Node> RunAsync(Node program, CancellationToken ct)
    {
        var whole = program.All().Select(n => (Node: n, n.Parts)).ToList();
        _quick = true;
        await ReduceAsync(program, ct);
        if (await checker.StillFailsAsync(program, tool, _wrong, worker, ct)) return program;
        foreach (var (n, parts) in whole) n.Parts = parts;
        _quick = false;
        return await ReduceAsync(program, ct);
    }

    private bool _quick, _wrong;

    private async Task<Node> ReduceAsync(Node program, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(_quick ? 60 : 120));
        try
        {
            bool wrong = (await checker.CheckAsync(program, worker, ct)).Failures.Find(f => f.Tool == tool) is { } f0 && !f0.Why.StartsWith("compile:", StringComparison.Ordinal);
            _wrong = wrong;
            for (bool changed = true; changed;)
            {
                changed = false;
                // Statements first, the last ones first: they use what the others declare.
                foreach (NodeKind kind in (NodeKind[])[NodeKind.Statement, NodeKind.Int, NodeKind.Float])
                {
                    var l = program.All().Where(n => n.Kind == kind).Reverse().ToList();
                    if (kind != NodeKind.Statement) l.Reverse();
                    if (kind == NodeKind.Statement) changed |= await ManyAsync(program, l, wrong, limit.Token);
                    var live = program.All().ToHashSet();
                    foreach (Node n in l)
                    {
                        if (!live.Contains(n) || n.Parts.Length == 0) continue;
                        foreach (object[] smaller in n.Smaller().ToList())
                        {
                            object[] old = n.Parts;
                            n.Parts = smaller;
                            bool keep = false;
                            try { keep = await checker.StillFailsAsync(program, tool, wrong, worker, limit.Token, _quick); }
                            finally { if (!keep) n.Parts = old; }
                            if (!keep) continue;
                            changed = true;
                            live = program.All().ToHashSet();
                            break;
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException) { ct.ThrowIfCancellationRequested(); }
        return program;
    }

    /// <summary>Runs of statements at once, halving.</summary>
    private async Task<bool> ManyAsync(Node program, List<Node> all, bool wrong, CancellationToken ct)
    {
        bool any = false;
        for (int size = all.Count / 2; size > 1; size /= 2)
            for (int at = 0; at < all.Count; at += size)
            {
                var chunk = all.Skip(at).Take(size).Where(n => n.Parts.Length > 0).ToList();
                if (chunk.Count == 0) continue;
                var old = chunk.Select(n => n.Parts).ToList();
                foreach (Node n in chunk) n.Parts = [];
                bool keep = false;
                try { keep = await checker.StillFailsAsync(program, tool, wrong, worker, ct, _quick); }
                finally { if (!keep) for (int k = 0; k < chunk.Count; k++) chunk[k].Parts = old[k]; }
                any |= keep;
            }
        return any;
    }
}
