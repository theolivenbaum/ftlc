using System.Diagnostics;
using Ftlc.Support;

namespace Ftlc.Cli;

/// <summary>"ftlc run FILE [ARGS]": compiles in memory and runs; "ftlc --diff-opt FILE [ARGS]": runs it at -O0 and optimized and
/// compares (src/driver/run.cpp).</summary>
public static class RunCommand
{
    private const string Self = "ftlc";

    private static string HelpText(bool diff) => diff
        ? $"Usage:  {Self} --diff-opt [options] <file> [args]...     compare -O0 and -O3 runs\n"
        : $"""
        Usage:  {Self} run [options] <file> [args]...          compile and run
                {Self} run [options] <files>... -- [args]...   several source files
                #!/usr/bin/env -S {Self} run                   a script's first line
          --cache=off   compile again even if nothing changed
          <options>     compile options (-O0, -std=..., -D..., -Wall)

        """;

    private static bool IsSource(string f) => Path.GetExtension(f) is ".c" or ".i" or ".cpp" or ".cc" or ".cxx" or ".C" or ".c++" or ".s" or ".S" or ".sx";

    public static async Task<int> RunAsync(List<string> args, bool diff, CancellationToken ct)
    {
        List<string> opts = [];
        string level = "-O3";
        int i = 0;
        for (; i < args.Count; i++)
        {
            string a = args[i];
            if (a is "--help" or "-h") { Console.Out.Write(HelpText(diff)); return 0; }
            if (a == "--") { i++; break; }
            if (a == "--diff-opt") diff = true;
            else if (a.StartsWith("--cache=", StringComparison.Ordinal) && a is not ("--cache=on" or "--cache=off")) throw new UsageError($"'{a}': expected on or off");
            else if (a.StartsWith("-o", StringComparison.Ordinal) || a is "-c" or "-S" or "-E" or "-M" or "-MM" or "-fsyntax-only" or "--emit-ir" or "--version" or "-V" or "--fix" or "--fix-dry-run")
                throw new UsageError($"'{a}' cannot be used with '{(diff ? "--diff-opt" : "ftlc run")}'");
            else if (diff && a.StartsWith("-O", StringComparison.Ordinal)) level = a;
            else if (CommandLine.TakesValue(a) && i + 1 < args.Count) opts.AddRange([a, args[++i]]);
            else if (a.Length > 1 && a[0] == '-') opts.Add(a);
            else break;
        }
        if (i >= args.Count)
            throw new UsageError(diff ? "'--diff-opt' needs a source file: ftlc --diff-opt <file> [args]..." : "'ftlc run' needs a source file: ftlc run <file> [args]...");
        string script = args[i];
        List<string> units = [];
        int k = i + 1;
        for (; k < args.Count && (IsSource(args[k]) || CommandLine.IsObject(args[k])) && File.Exists(args[k]); k++) units.Add(args[k]);
        int after = units.Count;
        if (k < args.Count && args[k] == "--") k++;
        else if (!(diff && k == args.Count)) { units.Clear(); k = i + 1; }
        string[] rest = [.. args.Skip(k)];
        List<string> inputs = [script];
        if (!IsSource(script) && !opts.Exists(x => x.StartsWith("-x", StringComparison.Ordinal))) inputs = units.Count > 0 ? ["-x", "c", script, "-x", "none"] : ["-x", "c", script];
        inputs.AddRange(units);

        string dir = Directory.CreateTempSubdirectory("ftlc-run-").FullName;
        try
        {
            async Task<int> Compile(string[] extra, string exe)
            {
                // "-o program": the cache must not see the name of the directory, which is another each time.
                string[] all = [diff ? "--cache=off" : "--cache=on", .. opts, .. extra, "-o", "program", .. inputs];
                CommandLine o = CommandLine.Parse(all);
                if (o.For.Name != "x64-linux")
                    throw new UsageError($"{(diff ? "--diff-opt" : "run")}: not available for {o.For.Name}: compile with -o and run the {(o.For.Os is Os.MacOS or Os.Linux ? "executable there" : "module with wasmtime")}", 1);
                bool color = Main.UseColor(o.Color, o.Diagnostics.Json);
                Outcome r = await Main.BuildAsync(o, all, color, ct);
                for (int f = 0; f < r.Files.Count; f++) if (r.Files[f].Path == "program") r.Files[f] = r.Files[f] with { Path = exe };
                int s = await Driver.DeliverAsync(r, o.Diagnostics.Json, color, ct);
                if (s == 1 && units.Count == 0 && after > 0 && !o.Diagnostics.Json)
                    await Console.Error.WriteAsync($"ftlc: note: only {script} was compiled; to compile the other source files with it, end them with --: "
                        + $"{Self}{(diff ? " --diff-opt" : " run")} {string.Join(' ', args.Skip(i).Take(after + 1))} --{(i + 1 + after < args.Count ? " [args]..." : "")}\n");
                return s;
            }
            if (diff) return await DiffAsync(dir, Compile, level, rest, opts.Contains("--diagnostics-format=json"), ct);
            string program = dir + "/a.out";
            int failed = await Compile([], program);
            if (failed != 0) return failed;
            using Process p = Process.Start(new ProcessStartInfo(program, rest))!;
            await p.WaitForExitAsync(ct);
            return p.ExitCode;
        }
        finally { Directory.Delete(dir, true); }
    }

    private sealed record Ran(string Status, string Out, string Err, bool TimedOut);

    private static async Task<int> DiffAsync(string dir, Func<string[], string, Task<int>> compile, string level, string[] args, bool json, CancellationToken ct)
    {
        string e0 = dir + "/O0", e1 = dir + "/opt";
        if (await compile(["-O0"], e0) is var a and not 0) return a;
        if (await compile([level, "-w"], e1) is var b and not 0) return b;
        byte[] input = [];
        if (Console.IsInputRedirected)
        {
            using var m = new MemoryStream();
            await using Stream s = Console.OpenStandardInput();
            await s.CopyToAsync(m, ct);
            input = m.ToArray();
        }
        int limit = int.TryParse(Environment.GetEnvironmentVariable("FTLC_DIFF_TIMEOUT"), out int t) && t > 0 ? t : 10;
        async Task<Ran> Run(string exe)
        {
            using Process p = Process.Start(new ProcessStartInfo(exe, args) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stop.CancelAfter(TimeSpan.FromSeconds(limit));
            Task<string> o = p.StandardOutput.ReadToEndAsync(ct), e = p.StandardError.ReadToEndAsync(ct);
            try
            {
                try { await p.StandardInput.BaseStream.WriteAsync(input, stop.Token); p.StandardInput.Close(); }
                catch (IOException) { }     // the program does not read it
                await p.WaitForExitAsync(stop.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                p.Kill();
                return new Ran("timed out", await o, await e, true);
            }
            return new Ran(p.ExitCode > 128 ? $"signal {p.ExitCode - 128}" : $"exit {p.ExitCode}", await o, await e, false);
        }
        Ran x = await Run(e0), y = await Run(e1);
        if (x.TimedOut || y.TimedOut)
        {
            await Console.Error.WriteAsync(Driver.Format(json, false, true, $"diff-opt: timed out after {limit} s (FTLC_DIFF_TIMEOUT): not compared"));
            return 2;
        }
        string report = "";
        if (x.Status != y.Status) report += $"  exit status differs: -O0: {x.Status}, {level}: {y.Status}\n";
        if (x.Out != y.Out) report += FirstDifference("standard output", x.Out, y.Out, "-O0", level);
        if (x.Err != y.Err) report += FirstDifference("standard error", x.Err, y.Err, "-O0", level);
        if (report.Length == 0)
        {
            if (!json) await Console.Error.WriteAsync($"diff-opt: -O0 and {level} agree ({x.Out.Length + x.Err.Length} bytes of output, {x.Status})\n");
            return 0;
        }
        string head = $"diff-opt: -O0 and {level} differ (usually undefined behavior in the program):\n{report}";
        await Console.Error.WriteAsync(json ? DiagnosticEngine.Message(true, true, head) : head);
        return 1;
    }

    public static string FirstDifference(string what, string a, string b, string la, string lb)
    {
        int n = a.AsSpan().CommonPrefixLength(b), start = n == 0 ? 0 : a.LastIndexOf('\n', n - 1) + 1, line = a.AsSpan(0, n).Count('\n') + 1;
        string At(string s)
        {
            if (start >= s.Length) return "<end of output>";
            int e = s.IndexOf('\n', start);
            string l = e < 0 ? s[start..] : s[start..e];
            return l.Length > 200 ? l[..200] + "..." : l;
        }
        return $"  {what} differs at line {line} ({a.Length} vs {b.Length} bytes):\n    {la}: {At(a)}\n    {lb}: {At(b)}\n";
    }
}
