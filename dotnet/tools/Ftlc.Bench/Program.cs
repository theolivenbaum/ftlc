using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Ftlc;

const string Usage = """
    usage: ftlc-bench [compile|code|all] [--aot PATH] [--ref PATH]
      compile   time to compile: this process cold and warmed up, and the NativeAOT and C++ binaries when given
      code      speed of the generated code, against GCC, Clang and the C++ FTLC
    """;
string what = "all";
string? aot = null, reference = null;
for (int k = 0; k < args.Length; k++)
    switch (args[k])
    {
        case "compile" or "code" or "all": what = args[k]; break;
        case "--aot": aot = args[++k]; break;
        case "--ref": reference = args[++k]; break;
        default: Console.WriteLine(Usage); return args[k] is "--help" or "-h" ? 0 : 2;
    }

string dir = Directory.CreateTempSubdirectory("ftlc-bench").FullName;
try
{
    string kernels = Path.Combine(dir, "kernels.c");
    await using (Stream s = typeof(Program).Assembly.GetManifestResourceStream("kernels.c")!)
    await using (FileStream f = File.Create(kernels)) await s.CopyToAsync(f);
    if (what != "code") await CompileTimeAsync(kernels);
    if (what != "compile") await CodeSpeedAsync(kernels);
    return 0;
}
finally { Directory.Delete(dir, true); }

async Task CompileTimeAsync(string kernels)
{
    byte[] hello = Encoding.UTF8.GetBytes("#include <stdio.h>\nint main(void) { puts(\"hello\"); return 0; }\n"), text = await File.ReadAllBytesAsync(kernels);
    string h = Path.Combine(dir, "hello.c");
    await File.WriteAllBytesAsync(h, hello);
    Console.WriteLine("Compile time in ms (user program plus the parts of the runtime it uses)");
    Console.WriteLine($"{"",-34}{"first",9}{"median",9}{"best",9}{"MB/run",9}");
    foreach (var (name, source, whole, level) in new[] { ("hello -O0", hello, false, 0), ("hello -O2", hello, false, 2), ("kernels -O0", text, false, 0), ("kernels -O2", text, false, 2), ("whole runtime -O2", hello, true, 2) })
    {
        var o = new CompileOptions { Level = level, WholeRuntime = whole };
        double Once() { long t = Stopwatch.GetTimestamp(); Compiler.Compile([new Source("p.c", source)], o); return Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
        double first = Once();
        // Warm up until tiered compilation has settled: the time no longer falls.
        double last = double.MaxValue;
        for (int round = 0; round < 12; round++)
        {
            var clock = Stopwatch.StartNew();
            double best = double.MaxValue;
            while (clock.ElapsedMilliseconds < 600) best = Math.Min(best, Once());
            if (round > 2 && best > last * 0.98) break;
            last = Math.Min(last, best);
        }
        long a = GC.GetTotalAllocatedBytes();
        double[] t = [.. Enumerable.Range(0, 25).Select(_ => Once()).Order()];
        Console.WriteLine($"{name + " in process",-34}{first,9:F1}{t[12],9:F1}{t[0],9:F1}{(GC.GetTotalAllocatedBytes() - a) / 25e6,9:F1}");
    }
    foreach (var (name, path, extra) in new[] { ("NativeAOT", aot, Array.Empty<string>()), ("C++ FTLC", reference, ["-w"]), ("gcc", "gcc", ["-w"]), ("clang", "clang", ["-w"]) })
        if (path != null)
            foreach (var (n, f, l) in new[] { ("hello -O0", h, "-O0"), ("hello -O2", h, "-O2"), ("kernels -O0", kernels, "-O0"), ("kernels -O2", kernels, "-O2") })
            {
                var t = new List<double>();
                for (int k = 0; k < 15; k++)
                {
                    long s = Stopwatch.GetTimestamp();
                    await RunAsync(path, [.. extra, l, f, "-o", Path.Combine(dir, "x"), .. MathLibrary(path)]);
                    t.Add(Stopwatch.GetElapsedTime(s).TotalMilliseconds);
                }
                double first = t[0];
                t.Sort();
                Console.WriteLine($"{n + " " + name + " process",-34}{first,9:F1}{t[7],9:F1}{t[0],9:F1}");
            }
}

async Task CodeSpeedAsync(string kernels)
{
    var programs = new List<(string Name, string Exe)>();
    for (int l = 0; l <= 3; l++)
    {
        if (l == 1) continue;
        string exe = Path.Combine(dir, "port" + l);
        await File.WriteAllBytesAsync(exe, Compiler.Compile([new Source("kernels.c", await File.ReadAllBytesAsync(kernels))], new CompileOptions { Level = l }));
        File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        programs.Add(("port-O" + l, exe));
    }
    foreach (var (name, cc, flags) in new (string, string?, string[])[] { ("ftlc-O2", reference, ["-w", "-O2"]), ("ftlc-O3", reference, ["-w", "-O3"]), ("gcc-O2", "gcc", ["-w", "-O2", "-march=x86-64-v3"]), ("gcc-O2-novec", "gcc", ["-w", "-O2", "-march=x86-64-v3", "-fno-tree-vectorize"]), ("clang-O2", "clang", ["-w", "-O2", "-march=x86-64-v3"]) })
    {
        if (cc == null) continue;
        string exe = Path.Combine(dir, name);
        await RunAsync(cc, [.. flags, kernels, "-o", exe, .. MathLibrary(cc)]);
        programs.Add((name, exe));
    }
    // One at a time: they must not compete for the processor.
    var rows = new Dictionary<string, List<(double Ns, string Sum)>>();
    foreach (var (_, exe) in programs)
        foreach (string line in (await RunAsync(exe, [])).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            if (line.Split(' ') is [var n, var ns, var sum]) (CollectionsAdd(rows, n)).Add((double.Parse(ns), sum));
    Console.WriteLine("Generated code: microseconds per run, best of 15 batches after warm-up");
    Console.WriteLine($"{"",-10}{string.Concat(programs.Select(p => $"{p.Name,13}"))}");
    foreach (var (n, l) in rows) Console.WriteLine($"{n,-10}{string.Concat(l.Select(x => $"{x.Ns / 1000,13:F2}"))}{(l.Select(x => x.Sum).Distinct().Count() > 1 ? "   CHECKSUMS DIFFER" : "")}");
    int g = programs.FindIndex(p => p.Name == "gcc-O2");
    Console.WriteLine($"{"vs gcc-O2",-10}{string.Concat(programs.Select((_, k) => $"{Math.Exp(rows.Values.Average(l => Math.Log(l[k].Ns / l[g].Ns))),12:F2}x"))}   (geometric mean)");
}

static string[] MathLibrary(string cc) => cc is "gcc" or "clang" ? ["-lm"] : [];

static List<(double, string)> CollectionsAdd(Dictionary<string, List<(double, string)>> d, string k) =>
    System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(d, k, out _) ??= [];

static async Task<string> RunAsync(string path, string[] arguments, [CallerArgumentExpression(nameof(path))] string? what = null)
{
    using Process p = Process.Start(new ProcessStartInfo(path, arguments) { RedirectStandardOutput = true })!;
    string s = await p.StandardOutput.ReadToEndAsync();
    await p.WaitForExitAsync();
    return p.ExitCode == 0 ? s : throw new InvalidOperationException($"{what} {path} failed with {p.ExitCode}");
}
