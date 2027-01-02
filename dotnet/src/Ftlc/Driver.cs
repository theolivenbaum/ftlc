using System.Diagnostics;
using System.Text;
using Ftlc.Support;

namespace Ftlc.Cli;

/// <summary>What a compilation leaves behind: text for the terminal, files, an exit code. Nothing is written before it is complete.</summary>
public sealed class Outcome
{
    public int Exit { get; set; }
    public StringBuilder Err { get; } = new();
    public MemoryStream Out { get; } = new();
    public List<(string Path, byte[] Bytes, bool Executable)> Files { get; } = [];
    /// <summary>Every file that was looked at; for the cache.</summary>
    public List<(string Path, byte[]? Text)> Asked { get; } = [];
}

/// <summary>From a command line to files (src/driver/main.cpp). The compiler core is synchronous; this reads and writes around it.</summary>
public sealed class Driver(CommandLine o, bool color, CancellationToken ct)
{
    private readonly Outcome _r = new();
    private bool Json => o.Diagnostics.Json;

    /// <summary>An error that has no place in a source file. Ends the run with exit code 1.</summary>
    public sealed class Fatal(string message) : Exception(message);

    public async Task<Outcome> RunAsync()
    {
        o.Diagnostics.Color = color;
        o.Diagnostics.Warnings.Resolve(cxx: o.Inputs.Exists(f => LangOf(f) == Lang.Cxx));
        foreach (string w in o.Warnings) _r.Err.Append(Message(false, w));
        try { await CompileAsync(); }
        catch (Fatal e)
        {
            _r.Err.Append(Message(true, e.Message));
            if (!Json) _r.Err.Append(color ? "\n\e[1;31m1 error\e[0m\n" : "\n1 error\n");
            _r.Files.Clear();
            _r.Exit = 1;
        }
        return _r;
    }

    public string Message(bool error, string text) => Format(Json, color, error, text);

    public static string Format(bool json, bool color, bool error, string text) =>
        json || !color ? DiagnosticEngine.Message(json, error, text)
            : $"\e[1mftlc:\e[0m {(error ? "\e[1;31merror:" : "\e[1;33mwarning:")}\e[0m \e[1m{text}\e[0m\n";

    private void Warn(string text) { if (!o.Diagnostics.Warnings.None) _r.Err.Append(Message(false, text)); }

    private Lang LangOf(Input f)
    {
        if (f.Lang != Lang.ByExtension) return f.Lang;
        string e = Path.GetExtension(f.Path);
        return e switch
        {
            ".cpp" or ".cc" or ".cxx" or ".c++" or ".C" or ".cp" or ".CPP" or ".ii" or ".hpp" or ".hh" or ".hxx" => Lang.Cxx, ".s" => Lang.Asm, ".S" or ".sx" => Lang.AsmCpp, _ => Lang.C,
        };
    }

    private void CheckLanguage(Input f)
    {
        Lang l = LangOf(f);
        if (l >= Lang.Asm && o.For.Arch != Arch.X64)
            throw new Fatal($"'{f.Path}': assembly source files are supported on x86-64 only (this ftlc targets {o.For.Name})");
    }

    /// <summary>The text of an input as C or C++; null after errors.</summary>
    private async Task<byte[]?> TextAsync(Input f, SourceFiles files)
    {
        byte[] b = await ReadAsync(f.Path);
        if (LangOf(f) < Lang.Asm) return b;
        if (LangOf(f) == Lang.Asm) return AssemblyFile.AsC(b);
        return await PreprocessedAsync(f, b, files, markers: true) is { } t
            ? AssemblyFile.AsC(Encoding.Latin1.GetBytes(AssemblyFile.WithoutMarkers(t, f.Path))) : null;
    }

    /// <summary>A .S file after the preprocessor; null after errors.</summary>
    private async Task<string?> PreprocessedAsync(Input f, byte[] text, SourceFiles files, bool markers)
    {
        UnitOptions u = UnitFor(files, f) with { Files = new AssemblyIncludes(files), Defines = [.. o.Defines, "__ASSEMBLER__"] };
        CompileResult r = await BuildAsync([new Source(f.Path, AssemblyFile.ForPreprocessor(text)) { Unit = u }], Core(o.Level) with { NoLineMarkers = !markers }, Stage.Preprocess);
        return r.Errors > 0 ? null : AssemblyFile.Restore(r.Text!);
    }

    private async Task<byte[]> ReadAsync(string path)
    {
        if (path == "-") return await StdinAsync(ct);
        try
        {
            if (Directory.Exists(path)) throw new Fatal($"'{path}' is a directory");
            byte[] b = await File.ReadAllBytesAsync(path, ct);
            _r.Asked.Add((path, b));
            return b;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new Fatal($"cannot open '{path}': {Reason(e)}");
        }
    }

    public static string Reason(Exception e) => e switch
    {
        FileNotFoundException or DirectoryNotFoundException => "No such file or directory", UnauthorizedAccessException => "Permission denied", _ => e.Message,
    };

    private static async Task<byte[]> StdinAsync(CancellationToken ct)
    {
        await using Stream s = Console.OpenStandardInput();
        using var m = new MemoryStream();
        await s.CopyToAsync(m, ct);
        return m.ToArray();
    }

    /// <summary>Deep recursion on big expressions needs more stack than a thread has by default.</summary>
    private static Task<T> OnBigStack<T>(Func<T> f)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try { done.SetResult(f()); }
            catch (Exception e) { done.SetException(e); }
        }, 256 << 20) { IsBackground = true }.Start();
        return done.Task;
    }

    private UnitOptions UnitFor(SourceFiles files, Input f) => new()
    {
        Cxx = LangOf(f) == Lang.Cxx, StdCxx = o.StdCxx, Contracts = o.Contracts,
        IncludeDirs = o.IncludeDirs, QuoteCount = o.QuoteCount, SystemFrom = o.SystemFrom, Defines = o.Defines, Forced = o.Forced, OldC = o.OldC,
        StdC = o.StdC, Gnu89Inline = o.Gnu89Inline, Common = o.Common, PrefixMap = o.PrefixMap, Files = files,
    };

    private CompileOptions Core(int level) => new()
    {
        Level = level, Debug = o.Debug && Ftlc.Target.Current == Ftlc.Target.X64Linux, Symbols = o.Debug, MaxMemory = o.MaxMemory, Reactor = o.Reactor, Exports = o.Exports, WindowsGui = o.WindowsGui, ForSize = o.ForSize, OutputName = Path.GetFileName(o.Output ?? o.DefaultOutput), Checks = new CheckOptions(o.Sanitize, o.SanitizeAborts, o.SanitizeTraps), StackProtector = o.StackProtector, Hardened = o.Hardened,
        Wrapv = o.Wrapv, AnyAlias = !o.StrictAliasing, Rounding = o.RoundingMath,
        FramePointer = o.FramePointer, Threads = o.Jobs, WholeRuntime = o.WholeRuntime, PluginTrace = o.PluginTrace ? s => _r.Err.Append(s).Append('\n') : null, Diagnostics = o.Diagnostics, NoLineMarkers = o.NoLineMarkers,
    };

    private async Task CompileAsync()
    {
        if (o.Assembly && !o.Preprocess && !o.CompileOnly && !o.SyntaxOnly && o.For.Name is not ("x64-linux" or "a64-linux"))
        {
            throw new Fatal($"-S: no listing for target {o.For.Name} yet ({(o.For.Arch != Arch.Wasm ? $"objdump -d shows an executable's code{(o.For.Os == Os.MacOS ? "; -g adds a symbol table" : "")}" : "wasm2wat prints the module ftlc writes")})");
        }
        CheckMachine();
        if (o.Preprocess) { await PreprocessAsync(); return; }
        if (o.CompileOnly || o.SyntaxOnly) { await ObjectsAsync(); return; }
        await LinkAsync();
    }

    private void CheckMachine()
    {
        const IsaBits Needed = IsaBits.Avx2 | IsaBits.Bmi2 | IsaBits.Fma | IsaBits.Bmi | IsaBits.Lzcnt | IsaBits.Popcnt;
        if (Ftlc.Target.Current.Arch == Arch.X64 && (o.Machine.Bits & Needed) != Needed)
            throw new Fatal("FTLC does not support CPUs without AVX2, BMI2 and FMA (x86-64-v3) yet (C# port)");
        Isa.Select(o.Machine);
    }

    /// <summary>The compiler, on sources that were read; what it says goes to the outcome.</summary>
    private async Task<CompileResult> BuildAsync(IReadOnlyList<Source> sources, CompileOptions c, Stage stage)
    {
        CompileResult r = await OnBigStack(() => Compiler.Build(sources, c, stage));
        _r.Err.Append(r.Diagnostics);
        if (r.Errors > 0) _r.Exit = 1;
        return r;
    }

    // ---- -E and dependencies ----

    private async Task PreprocessAsync()
    {
        if (o.Output != null && o.Inputs.Count > 1) throw new UsageError("cannot specify '-o' with '-E' and several files");
        foreach (Input f in o.Inputs)
        {
            if (CommandLine.IsObject(f.Path)) throw new UsageError($"-E: not a source file: {f.Path}");
            CheckLanguage(f);
            var files = new SourceFiles();
            if (LangOf(f) >= Lang.Asm)
            {
                byte[] b = await ReadAsync(f.Path);
                if (LangOf(f) == Lang.AsmCpp)
                {
                    string? t = await PreprocessedAsync(f, b, files, !o.NoLineMarkers);
                    _r.Asked.AddRange(files.Asked);
                    if (t == null) continue;
                    b = Encoding.Latin1.GetBytes(t);
                }
                Put(o.Output, b);
                continue;
            }
            var s = new Source(f.Path == "-" ? "<stdin>" : f.Path, await ReadAsync(f.Path)) { Unit = UnitFor(files, f) };
            CompileResult r = await BuildAsync([s], Core(o.Level), o.DumpMacros ? Stage.Macros : Stage.Preprocess);
            _r.Asked.AddRange(files.Asked);
            if (r.Errors > 0) continue;
            if (o.Deps) WriteDeps(f, r.Headers, null);
            if (!o.DepsOnly) Put(o.Output, Encoding.UTF8.GetBytes(r.Text!));
        }
    }

    private void Put(string? path, byte[] bytes)
    {
        if (path is null or "-") _r.Out.Write(bytes);
        else _r.Files.Add((path, bytes, false));
    }

    private static string Stem(string p) => Path.GetFileNameWithoutExtension(p) is { Length: > 0 } s ? s : Path.GetFileName(p);

    /// <summary>A make rule: what the output depends on.</summary>
    private void WriteDeps(Input f, IEnumerable<(string Path, bool System)> headers, string? output)
    {
        string source = f.Path == "-" ? "" : f.Path;
        string target = o.DepTarget.Length > 0 ? o.DepTarget
            : CommandLine.MakeQuote(o.SourceDepTarget || o.DepsOnly || output == null ? Stem(f.Path) + ".o" : output);
        var d = new StringBuilder(target).Append(": ").Append(CommandLine.MakeQuote(source));
        var phony = new StringBuilder();
        var seen = new HashSet<string>();
        foreach (var (p, system) in headers)
        {
            if ((system && o.UserDeps) || !seen.Add(p)) continue;
            string q = CommandLine.MakeQuote(p);
            d.Append(" \\\n ").Append(q);
            if (o.PhonyDeps) phony.Append('\n').Append(q).Append(":\n");
        }
        d.Append('\n').Append(phony);
        string? to = o.DepFile.Length > 0 ? o.DepFile : o.DepsOnly ? o.Output : Path.ChangeExtension(output ?? Stem(f.Path), null) + ".d";
        Put(to, Encoding.UTF8.GetBytes(d.ToString()));
    }

    // ---- -c and -fsyntax-only ----

    private async Task ObjectsAsync()
    {
        if (o.Facts != null && o.CompileOnly) Warn("--facts is written by the link: an object leaves optimization to it");
        var sources = new List<Input>();
        foreach (Input f in o.Inputs)
            if (CommandLine.IsObject(f.Path)) Warn(f.Path + ": linker input file unused because linking not done");
            else sources.Add(f);
        if (o.Output != null && sources.Count > 1 && !o.SyntaxOnly) throw new UsageError("cannot specify '-o' with '-c' and several files");
        foreach (Input f in sources)
        {
            CheckLanguage(f);
            var files = new SourceFiles();
            if (await TextAsync(f, files) is not { } text) { _r.Asked.AddRange(files.Asked); continue; }
            string name = f.Path == "-" ? "<stdin>" : f.Path, output = o.Output ?? Stem(f.Path) + ".o";
            CompileResult r = await BuildAsync([new Source(name, text) { Unit = UnitFor(files, f) }], Core(o.Level), Stage.Check);
            _r.Asked.AddRange(files.Asked);
            await FixAsync(r);
            if (r.Errors > 0) continue;
            if (o.Deps) WriteDeps(f, r.Headers, output);
            if (o.SyntaxOnly || o.Diagnostics.Fix != FixMode.Off) continue;
            _r.Files.Add((output, ObjectFile.Write(NewUnit(name, text, files, r, LangOf(f) == Lang.Cxx)), false));
        }
    }

    private Unit NewUnit(string name, byte[] text, SourceFiles files, CompileResult r, bool cxx) => new()
    {
        Cxx = cxx, StdCxx = o.StdCxx, Contracts = o.Contracts,
        Path = name, Text = text, Files = files.Asked.Where(a => a.Text != null).ToDictionary(a => a.Path, a => a.Text!), IncludeDirs = o.IncludeDirs,
        QuoteCount = o.QuoteCount, SystemFrom = o.SystemFrom, Defines = o.Defines, Forced = o.Forced, Level = o.Level, ForSize = o.ForSize, OldC = o.OldC, StdC = o.StdC,
        Defined = r.Defined, Undefined = r.Undefined, Flags = o.CodeFlags,
    };

    // ---- the program ----

    private static readonly HashSet<string> RuntimeLibraries = [.. "m c pthread dl rt util crypt resolv nsl anl atomic gcc gcc_s gcc_eh stdc++ supc++ stdc++fs stdc++exp quadmath c++ c++abi ssp ssp_nonshared mvec".Split(' ')];

    private async Task LinkAsync()
    {
        var sources = new List<(Input? From, Source S, Unit? U, bool Member)>();
        var seen = new HashSet<string>();
        var recorded = new List<SourceFiles>();
        var texts = new TextPool();
        async Task Objects(string path)
        {
            if (path.EndsWith(".a", StringComparison.Ordinal) && !seen.Add(Path.GetFullPath(path))) return;
            byte[] b = await ReadAsync(path);
            if (ObjectFile.Members(b) is { } members)
            {
                foreach (var (name, data) in members)
                {
                    if (ObjectFile.Read(data, texts) is not { } m) throw new Fatal($"'{path}({name})' is not an object file produced by ftlc -c for {Ftlc.Target.Current.Name} (FTLC does not link prebuilt objects or libraries: compile their sources with it)");
                    sources.Add((null, m.Source, CheckTarget(m, path), true));
                }
                return;
            }
            if (ObjectFile.Read(b, texts) is not { } u) throw new Fatal($"'{path}' is not an object file produced by ftlc -c for {Ftlc.Target.Current.Name} (FTLC does not link prebuilt objects or libraries: compile their sources with it)");
            sources.Add((null, u.Source, CheckTarget(u, path), false));
        }
        for (int k = 0; k <= o.Inputs.Count; k++)
        {
            foreach (var (at, name) in o.Libs)
            {
                if (at != k || o.Assembly) continue;
                string file = name.StartsWith(':') ? name[1..] : $"lib{name}.a";
                string? path = o.LibDirs.Select(d => Path.Combine(d, file)).FirstOrDefault(File.Exists);
                if (path != null && !(RuntimeLibraries.Contains(name) && ObjectFile.Members(await ReadAsync(path)) is { } m && m.Exists(x => ObjectFile.Read(x.Data, texts) == null))) await Objects(path);
                else if (!RuntimeLibraries.Contains(name))
                    throw new Fatal($"-l{name}: FTLC does not link prebuilt libraries (it builds a program and its dependencies from source): add the library's sources to the command");
            }
            if (k == o.Inputs.Count) break;
            Input f = o.Inputs[k];
            if (CommandLine.IsObject(f.Path)) { await Objects(f.Path); continue; }
            CheckLanguage(f);
            var files = new SourceFiles(texts);
            recorded.Add(files);
            if (await TextAsync(f, files) is not { } text) continue;
            sources.Add((f, new Source(f.Path == "-" ? "<stdin>" : f.Path, text) { Unit = UnitFor(files, f) }, null, false));
        }
        if (_r.Exit != 0) return;       // a .S file has errors
        await SelectMembersAsync(sources);
        int level = o.Level;
        if (!o.LevelGiven && sources.Exists(s => s.U != null)) level = sources.Where(s => s.U != null).Max(s => s.U!.Level);
        foreach (var s in sources) if (s.U != null) o.Adopt(s.U.Options);
        CheckChar(sources);
        CompileOptions c = Core(level);
        if (!o.LevelGiven && sources.Exists(s => s.U != null)) c = c with { ForSize = sources.TrueForAll(s => s.U is not { ForSize: false }) };
        if (!sources.Exists(s => s.From != null)) o.Diagnostics.Warnings.None = true;     // they were reported at -c
        else c = c with { QuietSources = [.. sources.Where(s => s.U != null).Select(s => s.S.Path)] };
        if (o.Assembly) c = c with { Listing = true };
        string? facts = null;
        if (o.Facts != null) c = c with { Facts = t => facts = t };
        string profile = o.ProfilePath.Length > 0 ? o.ProfilePath : (o.Output ?? o.DefaultOutput) + ".ftlprof";
        if (o.Profile != IR.ProfileUse.None) c = c with { Profile = o.Profile, ProfilePath = Path.GetFullPath(profile), ProfileData = o.Profile == IR.ProfileUse.Use && File.Exists(profile) ? await File.ReadAllBytesAsync(profile, ct) : [] };
        var ir = new StringBuilder();
        if (o.EmitIr) c = c with { Dump = f => { if (o.EmitIrOf == null || f.Name == o.EmitIrOf) ir.Append(f).Append('\n'); } };
        long start = Stopwatch.GetTimestamp();
        CompileResult r = await BuildAsync([.. sources.Select(s => s.S)], c, o.Diagnostics.Fix != FixMode.Off ? Stage.Check : Stage.Link);
        foreach (SourceFiles f in recorded) _r.Asked.AddRange(f.Asked);
        await FixAsync(r);
        if (o.Profile == IR.ProfileUse.Use && r.Errors == 0 && Environment.GetEnvironmentVariable("FTLC_PGO_DEBUG") != null)
            _r.Err.Append($"ftlc: profile {c.ProfilePath}: {(r.ProfileUsed ? "used" : c.ProfileData.Length == 0 ? "absent" : "ignored (not this program's)")}\n");
        if (o.Profile == IR.ProfileUse.Use && r is { Errors: 0, ProfileUsed: false })
            Warn($"-fprofile-use: {profile}: " + (c.ProfileData.Length == 0 ? "no profile: the result is the plain build" : "the profile does not match this program (its source or the compiler changed since it was recorded): ignored; record it again with -fprofile-generate"));
        if (o.EmitIr) _r.Out.Write(Encoding.UTF8.GetBytes(ir.ToString()));
        if (r.Errors > 0 || o.Diagnostics.Fix != FixMode.Off) return;
        if (facts != null && r.Image != null) Put(o.Facts, Encoding.UTF8.GetBytes(facts));
        if (o.Assembly) { await ListAsync(r, level); return; }
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (o.Time) _r.Err.Append(FormattableString.Invariant($"ftlc: {ms:F1} ms, {r.Image!.Length} bytes\n"));
        if (o.TimeJson) _r.Err.Append(FormattableString.Invariant($"{{\"total\": {ms / 1000:F6}, \"bytes\": {r.Image!.Length}}}\n"));
        string output = o.Output ?? o.DefaultOutput;
        if (o.Deps && o.Inputs.Find(f => !CommandLine.IsObject(f.Path)) is { } first) WriteDeps(first, r.Headers, output);
        _r.Files.Add((output, r.Image!, true));
    }

    private async Task ListAsync(CompileResult r, int level)
    {
        Input first = o.Inputs[0];
        string header = $"# {first.Path}: FTLC {Help.PublicVersion} -O{(o.ForSize ? "s" : level)}, the machine code of the program's functions (decoded by objdump; not meant to be re-assembled)\n";
        Put(o.Output ?? Stem(first.Path) + ".s", Encoding.UTF8.GetBytes(await new AsmListing().MakeAsync(r.Image!, r.Functions, header, ct)));
        if (o.Deps) WriteDeps(first, r.Headers, o.Output is null or "-" ? null : o.Output);
    }

    private void CheckChar(List<(Input? From, Source S, Unit? U, bool Member)> l)
    {
        bool Unsigned(int k) => l[k].U is { Options: { CharGiven: true } u } ? u.UnsignedChar : l[k].U == null && o.CharGiven ? o.UnsignedChar : !Ftlc.Target.Of(Ftlc.Target.Current.Name).CharSigned;
        for (int k = 1; k < l.Count; k++)
            if (Unsigned(k) != Unsigned(0))
                throw new Fatal($"'{l[Unsigned(k) ? k : 0].S.Path}' was compiled with -funsigned-char, '{l[Unsigned(k) ? 0 : k].S.Path}' without: FTLC links all units with one char signedness");
        if (l.Count > 0) Ftlc.Target.SelectChar(!Unsigned(0));
    }

    private static Unit CheckTarget(Unit u, string path) => u.Target == Ftlc.Target.Current.Name ? u
        : throw new Fatal($"'{path}' was compiled for {u.Target}, not for {Ftlc.Target.Current.Name}");

    /// <summary>Of the archives only the members that define what is missing, as a linker takes them.</summary>
    private async Task SelectMembersAsync(List<(Input? From, Source S, Unit? U, bool Member)> l)
    {
        if (!l.Exists(s => s.Member)) return;
        var by = new Dictionary<string, int>();
        var have = new HashSet<string>();
        for (int k = 0; k < l.Count; k++)
            foreach (string d in l[k].U?.Defined ?? [])
                if (l[k].Member) by.TryAdd(d, k); else have.Add(d);
        var taken = new bool[l.Count];
        var todo = new Queue<string>(["main"]);
        foreach (var s in l)
        {
            if (s.Member) continue;
            // What a source uses is known once it is parsed. After an error the link fails anyway, with its message.
            CompileResult? r = s.U == null ? await OnBigStack(() => Compiler.Build([s.S], Core(o.Level), Stage.Check)) : null;
            foreach (string n in r?.Undefined ?? s.U!.Undefined) todo.Enqueue(n);
        }
        while (todo.TryDequeue(out string? n))
        {
            if (have.Contains(n) || !by.TryGetValue(n, out int k) || taken[k]) continue;
            taken[k] = true;
            have.UnionWith(l[k].U!.Defined);
            foreach (string u in l[k].U!.Undefined) todo.Enqueue(u);
        }
        for (int k = l.Count - 1; k >= 0; k--) if (l[k].Member && !taken[k]) l.RemoveAt(k);
    }

    // ---- --fix ----

    private async Task FixAsync(CompileResult r)
    {
        if (o.Diagnostics.Fix == FixMode.Off) return;
        string here = Directory.GetCurrentDirectory() + "/";
        var applier = new FixApplier(r.Fixes, p => o.Inputs.Exists(f => f.Path == p) || Path.GetFullPath(p).StartsWith(here, StringComparison.Ordinal),
            p => { try { return File.ReadAllBytes(p); } catch (IOException) { return null; } });
        applier.Run();
        int n = applier.Files.SelectMany(f => f.Fixes).Distinct().Count();
        static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : what.EndsWith('x') ? "es" : "s")}";
        string done;
        _r.Err.Append('\n');
        foreach (var (at, what, why) in applier.Refused) _r.Err.Append($"not fixed: {at.File}:{at.Line}:{at.Col}: {what} ({why})\n");
        if (o.Diagnostics.Fix == FixMode.DryRun)
        {
            foreach (FixApplier.Changed f in applier.Files) _r.Out.Write(Encoding.UTF8.GetBytes(FixApplier.Diff(f.Path, f.Before, f.After)));
            done = $"ftlc --fix-dry-run: {(n == 0 ? "no fixes to apply" : $"{Count(n, "fix")} to apply in {Count(applier.Files.Count, "file")}")}\n";
        }
        else
        {
            foreach (FixApplier.Changed f in applier.Files)
            {
                foreach (int k in f.Fixes)
                    if (r.Fixes[k].Edits[0] is var e && e.File == f.Path) _r.Err.Append($"fixed: {e.File}:{e.Line}: {r.Fixes[k].What}\n");
                await File.WriteAllBytesAsync(f.Path, f.After, ct);
            }
            done = $"ftlc --fix: {(n == 0 ? "no fixes to apply" : $"{Count(n, "fix")} applied in {Count(applier.Files.Count, "file")}")}\n";
        }
        _r.Err.Append(done);
        if (r.Errors <= r.Fixes.Count && n == r.Fixes.Count) _r.Exit = 0;
    }

    // ---- writing ----

    /// <summary>Puts an outcome where it belongs; the exit code.</summary>
    public static async Task<int> DeliverAsync(Outcome r, bool json, bool color, CancellationToken ct)
    {
        if (r.Err.Length > 0) await Console.Error.WriteAsync(r.Err, ct);
        if (r.Out.Length > 0)
        {
            await using Stream s = Console.OpenStandardOutput();
            r.Out.Position = 0;
            await r.Out.CopyToAsync(s, ct);
        }
        foreach (var (path, bytes, executable) in r.Files)
        {
            try { await WriteAsync(path, bytes, executable, ct); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                await Console.Error.WriteAsync(Format(json, color, true, $"cannot open output file '{path}': {Reason(e)}"));
                return 1;
            }
        }
        return r.Exit;
    }

    public static async Task WriteAsync(string path, byte[] bytes, bool executable, CancellationToken ct)
    {
        // An existing file may be a program that runs: replace it, do not write into it. A device or a pipe is written to.
        var info = new FileInfo(path);
        bool special = info.Exists && (info.Attributes & (FileAttributes.Device | FileAttributes.ReparsePoint)) != 0 || path.StartsWith("/dev/", StringComparison.Ordinal);
        if (!special) File.Delete(path);
        var how = new FileStreamOptions { Mode = special ? FileMode.Open : FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
        if (!special && executable) how.UnixCreateMode = (UnixFileMode)Convert.ToInt32("777", 8);
        await using var s = new FileStream(path, how);
        await s.WriteAsync(bytes, ct);
    }
}
