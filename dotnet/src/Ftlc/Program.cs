using System.Diagnostics;
using Ftlc;
using Ftlc.Support;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("linux")]

const string Usage = """
    usage: ftlc [options] file.c...
      -o FILE            write the program to FILE (default a.out)
      -O0 -O1 -O2 -O3    optimization (default -O2)
      -I DIR  -D N[=V]   include directory, macro
      -g                 keep function names, for objdump and debuggers
      -run [args]        run the program after compiling it; the rest is its arguments
      -j N               threads
      --emit-ir[=NAME]   print the IR before code generation
      --target=NAME      x64-linux (default), a64-linux, a64-macos, x64-windows, wasm64-wasi, wasm32-wasi
      -fwrapv            signed overflow wraps
      -fno-strict-aliasing   accesses through different types may alias
      -march=CPU -m[no-]EXT  the processor (default haswell; native: this one), and its extensions
      -Wl,--max-memory=N limit the memory of a WebAssembly program (after --target)
      --old-c            accept C89: implicit int and functions, parameters without types
      --whole-runtime    include all of the C library, used or not
      --time             print how long it took
      -                  read the source from standard input
    """;

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
try
{
    return await Main(args, cancel.Token);
}
catch (CompileError e)
{
    await Console.Error.WriteLineAsync(e.Message);
    return 1;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    await Console.Error.WriteLineAsync("error: " + e.Message);
    return 1;
}
catch (OperationCanceledException) { return 130; }

static async Task<int> Main(string[] args, CancellationToken ct)
{
    var files = new List<string>();
    var include = new List<string>();
    var defines = new List<string>();
    string? output = null, emit = null;
    string[]? run = null;
    int level = 2, threads = Environment.ProcessorCount;
    long maxMemory = 0;
    bool symbols = false, time = false, whole = false, oldC = false, wrapv = false, anyAlias = false;
    for (int k = 0; k < args.Length; k++)
    {
        string a = args[k];
        string Value(string flag) => a.Length > flag.Length ? a[flag.Length..] : ++k < args.Length ? args[k] : throw new CompileError($"error: {flag} needs a value");
        if (a is "-h" or "--help") { Console.WriteLine(Usage); return 0; }
        if (a == "-run") { run = args[(k + 1)..]; break; }
        if (a is "-O0" or "-O1" or "-O2" or "-O3") level = a[2] - '0';
        else if (a is "-O" or "-Os") level = 2;
        else if (a.StartsWith("-o", StringComparison.Ordinal)) output = Value("-o");
        else if (a.StartsWith("-I", StringComparison.Ordinal)) include.Add(Value("-I"));
        else if (a.StartsWith("-D", StringComparison.Ordinal)) defines.Add(Value("-D"));
        else if (a.StartsWith("-j", StringComparison.Ordinal)) threads = int.TryParse(Value("-j"), out int n) ? n : throw new CompileError("error: -j needs a number");
        else if (a == "-g") symbols = true;
        else if (a == "--whole-runtime") whole = true;
        else if (a == "--old-c") oldC = true;
        else if (a.StartsWith("--target=", StringComparison.Ordinal)) Target.Select(a[9..]);
        else if (Isa.Apply(a)) { }
        else if (a == "--time") time = true;
        else if (a is "-fwrapv" or "-fno-strict-overflow") wrapv = true;
        else if (a == "-fno-strict-aliasing") anyAlias = true;
        else if (a.StartsWith("--emit-ir", StringComparison.Ordinal)) emit = a.Length > 10 ? a[10..] : "";
        else if (a.StartsWith("-Wl,--max-memory=", StringComparison.Ordinal)) maxMemory = MaxMemory(a);
        else if (a.StartsWith("-W", StringComparison.Ordinal) || a.StartsWith("-std=", StringComparison.Ordinal) || a is "-lm" or "-w" or "-static") { }
        else if (a.StartsWith('-') && a != "-") throw new CompileError($"error: unknown option {a}");
        else files.Add(a);
    }
    if (files.Count == 0) { await Console.Error.WriteLineAsync(Usage); return 2; }

    // The runtime's tokens are made while the sources are read.
    Task<RuntimeSource> runtime = Task.Run(() => RuntimeSource.Instance, ct);
    Source[] sources = await Task.WhenAll(files.Select(async f => new Source(f == "-" ? "<stdin>" : f, f == "-" ? await StdinAsync(ct) : await File.ReadAllBytesAsync(f, ct))));
    long start = Stopwatch.GetTimestamp();
    await runtime;
    byte[] image = Compiler.Compile(sources, new CompileOptions
    {
        Level = level, IncludeDirs = include, Defines = defines, Symbols = symbols, Threads = threads, WholeRuntime = whole, OldC = oldC, Wrapv = wrapv, AnyAlias = anyAlias, MaxMemory = maxMemory, OutputName = Path.GetFileName(output ?? "a.out"),
        Dump = emit == null ? null : f => { if (emit.Length == 0 || f.Name == emit) Console.WriteLine(f); },
    });
    if (time) await Console.Error.WriteLineAsync($"{Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms, {image.Length} bytes");

    string path = output ?? (run != null ? Path.Combine(Path.GetTempPath(), $"ftlc-{Environment.ProcessId}") : "a.out");
    // An existing file may be a program that runs: replace it, do not write into it.
    File.Delete(path);
    await using (var o = new FileStream(path, new FileStreamOptions
    {
        Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous,
        UnixCreateMode = (UnixFileMode)Convert.ToInt32("755", 8),
    }))
        await o.WriteAsync(image, ct);
    if (run == null) return 0;
    try
    {
        using Process p = Process.Start(new ProcessStartInfo(path, run))!;
        await p.WaitForExitAsync(ct);
        return p.ExitCode;
    }
    finally { if (output == null) File.Delete(path); }
}

static long MaxMemory(string a)
{
    if (Target.Current.Arch != Arch.Wasm) throw new CompileError($"error: {a}: only a WebAssembly target has a memory limit");
    if (!long.TryParse(a.AsSpan(a.IndexOf('=') + 1), out long n) || n <= 0 || n % 65536 != 0 || (Target.Current.PtrSize == 4 && n > 1L << 32))
        throw new CompileError($"error: {a}: expected a number of bytes that is a multiple of 65536");
    return n;
}

static async Task<byte[]> StdinAsync(CancellationToken ct)
{
    await using Stream s = Console.OpenStandardInput();
    using var m = new MemoryStream();
    await s.CopyToAsync(m, ct);
    return m.ToArray();
}
