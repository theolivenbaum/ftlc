using Ftlc.Fuzz;
using Xunit;

namespace Ftlc.Tests;

/// <summary>The corpus as WebAssembly under node, and as Windows programs under wine. A process compiles for one target, so
/// the compiler runs as one.</summary>
public sealed class WasmWindowsTests
{
    private static readonly string Corpus = Path.Combine(AppContext.BaseDirectory, "corpus");
    internal static readonly string? Node = Find("node");
    internal static readonly string? Wine = Find("wine64") ?? (File.Exists("/usr/lib/wine/wine64") ? "/usr/lib/wine/wine64" : null);
    internal static readonly string WinePrefix = Path.Combine(Path.GetTempPath(), "ftlc-test-wine");

    /// <summary>Threads and system calls that WASI has not; the digits of an 80-bit long double; the low byte of a function's
    /// address, which is an index there; rounding modes.</summary>
    private static readonly string[] NotWasi = ["threads", "tls_arrays", "bug_atomic_objects", "bug_signal_info_handler", "bug_torture", "atomic_wide_objects", "atomic_long_double", "rint_rounding_mode", "clear_cache", "header_sockets", "clone_without_handlers", .. CrossTests.OnlyX87, .. CrossTests.OnlyX64,
        "cxx/lib-io", "cxx/lib-misc", "cxx/lib-filesystem", "cxx/lib-threads", "cxx/thread-local-objects", "cxx/units_inline"];

    // Of the original too, Windows programs run handlers on the stack in use: bug_signal_info_handler. Wine makes no symbolic links
    // that lib-filesystem can read. There is no passing of files over sockets, and no clone.

    /// <summary>These print the size of a pointer.</summary>
    private static readonly string[] Pointer8 = ["initializers", "pointers_alias", "cxx/lookup_in_templates", "cxx/lib-ranges"];

    public static TheoryData<string, string, int> WasiPrograms() => Programs(("wasm64-wasi", [0, 3], NotWasi), ("wasm32-wasi", [2], [.. NotWasi, .. Pointer8]));
    public static TheoryData<string, string, int> WindowsPrograms() => Programs(("x64-windows", [0, 3], ["bug_signal_info_handler", "cxx/lib-filesystem", "header_sockets", "clone_without_handlers"]));

    private static TheoryData<string, string, int> Programs(params (string Target, int[] Levels, string[] Not)[] sets)
    {
        var d = new TheoryData<string, string, int>();
        foreach (var (target, levels, not) in sets)
            foreach (string f in Directory.EnumerateFiles(Corpus, "*.c").Order(StringComparer.Ordinal))
                if (Path.GetFileNameWithoutExtension(f) is var n && !not.Contains(n) && (target.StartsWith("x64", StringComparison.Ordinal) || !n.StartsWith("x86_", StringComparison.Ordinal))) foreach (int o in levels) d.Add(target, n, o);
        foreach (var (target, _, not) in sets) foreach (string n in CompilerTests.CxxPrograms()) if (!not.Contains(n)) d.Add(target, n, 2);
        return d;
    }

    private static string? Find(string program) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Select(d => Path.Combine(d, program)).FirstOrDefault(File.Exists);

    internal static async Task<string> CompileAsync(string target, string source, params string[] options)
    {
        string[] sources = CompilerTests.Files(source);
        string exe = Path.Combine(Path.GetTempPath(), "ftlc-test-" + Guid.NewGuid().ToString("N") + ".exe");
        Outcome c = await Proc.RunAsync(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            [Path.Combine(AppContext.BaseDirectory, "ftlc.dll"), "--target=" + target, .. options, .. CompilerTests.Rounds(await File.ReadAllTextAsync(sources[0], TestContext.Current.CancellationToken)) ? (string[])["-frounding-math"] : [], .. sources, "-o", exe], 60, TestContext.Current.CancellationToken);
        if (!c.Ok) File.Delete(exe);
        Assert.True(c.Ok, c.Text);
        return exe;
    }

    private static async Task RunAsync(string exe, string expected, string runner, params string[] args)
    {
        try
        {
            Outcome o = await Proc.RunAsync(runner, [.. args, exe], 60, TestContext.Current.CancellationToken);
            Assert.True(o.Ok, o.Text);
            Assert.Equal(await File.ReadAllTextAsync(expected, System.Text.Encoding.Latin1, TestContext.Current.CancellationToken), o.Text);
        }
        finally { File.Delete(exe); }
    }

    [Theory, MemberData(nameof(WasiPrograms))]
    public async Task CorpusOnWasi(string target, string name, int level)
    {
        Assert.SkipWhen(Node == null, "node (22 or later) is not installed");
        string path = Path.Combine(Corpus, name);
        // convert.wasm.expected: what GCC and Clang say when double replaces long double in the source.
        await RunAsync(await CompileAsync(target, path, $"-O{level}"), File.Exists(path + ".wasm.expected") ? path + ".wasm.expected" : path + ".expected",
            // Node 22's fast fd_write may collect garbage inside V8's fast call, which crashes node itself now and then.
            Node!, "--no-turbo-fast-api-calls", "--stack-size=60000", "--no-warnings", "--experimental-wasm-memory64", "--experimental-wasm-exnref", Path.Combine(AppContext.BaseDirectory, "wasi.mjs"));
    }

    [Theory, MemberData(nameof(WindowsPrograms))]
    public async Task CorpusOnWindows(string target, string name, int level)
    {
        Assert.SkipWhen(Wine == null, "wine64 is not installed");
        Directory.CreateDirectory(WinePrefix);
        string path = Path.Combine(Corpus, name);
        await RunAsync(await CompileAsync(target, path, $"-O{level}"), path + ".expected",
            "/usr/bin/env", "-i", "PATH=/usr/bin:/bin", "HOME=" + WinePrefix, "WINEPREFIX=" + WinePrefix, "WINEDEBUG=-all",
            // Wine's server outlives the program and would hold a pipe open. Its helpers write errors of their own to stderr,
            // which counts only when the program fails; a fault in the program is an exit code.
            "/bin/sh", "-c", "\"$0\" \"$1\" > \"$1.txt\" 2> \"$1.err\"; r=$?; cat \"$1.txt\"; [ $r = 0 ] || cat \"$1.err\"; rm \"$1.txt\" \"$1.err\"; exit $r", Wine!);
    }

    [Theory, InlineData("wasm64-wasi"), InlineData("wasm32-wasi"), InlineData("x64-windows")]
    public async Task WholeRuntimeCompiles(string target) =>
        File.Delete(await CompileAsync(target, Path.Combine(Corpus, "irreducible.c"), "-O2", "--whole-runtime"));

    [Theory, InlineData("wasm32-wasi"), InlineData("x64-windows")]
    public async Task OutputDoesNotDependOnThreads(string target)
    {
        string source = Path.Combine(Corpus, "irreducible.c"), one = await CompileAsync(target, source, "-O3", "-j1"), four = await CompileAsync(target, source, "-O3", "-j4");
        Assert.Equal(await File.ReadAllBytesAsync(one, TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(four, TestContext.Current.CancellationToken));
        File.Delete(one);
        File.Delete(four);
    }
}
