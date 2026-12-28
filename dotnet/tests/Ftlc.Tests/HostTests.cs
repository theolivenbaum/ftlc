using Ftlc.Fuzz;
using Xunit;

namespace Ftlc.Tests;

/// <summary>Functions that the host provides or finds by name: import_module, import_name, export_name, -Wl,--export and
/// -mexec-model=reactor.</summary>
public sealed class HostTests
{
    private static string Source(string name) => Path.Combine(AppContext.BaseDirectory, "hosts", name);
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static async Task ExpectAsync(string expected, string exe, string program, params string[] args)
    {
        try
        {
            Outcome o = await Proc.RunAsync(program, args, 60, Cancel);
            Assert.True(o.Ok, o.Text);
            Assert.Equal(expected, o.Text);
        }
        finally { File.Delete(exe); }
    }

    [Theory, InlineData("wasm64-wasi", 0), InlineData("wasm32-wasi", 2), InlineData("wasm64-wasi", 3)]
    public async Task WebAssembly(string target, int level)
    {
        Assert.SkipWhen(WasmWindowsTests.Node == null, "node (22 or later) is not installed");
        string[] engine = ["--stack-size=60000", "--no-warnings", "--experimental-wasm-memory64", "--experimental-wasm-exnref", Source("host.mjs")];
        string command = await WasmWindowsTests.CompileAsync(target, Source("wasm.c"), $"-O{level}", "-Wl,--export=plain");
        await ExpectAsync("_start plain total twice memory\nlog hey\n7 11\n", command, WasmWindowsTests.Node!, [.. engine, command]);
        string reactor = await WasmWindowsTests.CompileAsync(target, Source("wasm.c"), $"-O{level}", "-DREACTOR", "-mexec-model=reactor", "-Wl,--export=plain");
        await ExpectAsync("_initialize plain total twice useit memory\nlog hey\nin reactor\n42 17 101 10\n", reactor, WasmWindowsTests.Node!, [.. engine, reactor]);
    }

    [Theory, InlineData(0), InlineData(3)]
    public async Task Windows(int level)
    {
        Assert.SkipWhen(WasmWindowsTests.Wine == null, "wine64 is not installed");
        Directory.CreateDirectory(WasmWindowsTests.WinePrefix);
        string built = await WasmWindowsTests.CompileAsync("x64-windows", Source("windows.c"), $"-O{level}", "-DSELF=\"hosts.exe\"");
        string exe = Path.Combine(Directory.CreateTempSubdirectory("ftlc-test-").FullName, "hosts.exe");
        File.Move(built, exe);
        await ExpectAsync("-3 1 5 9\n12 7 1024 -21\n1 1 1 0\n327710 506\n", exe, "/usr/bin/env", "-i", "PATH=/usr/bin:/bin", "HOME=" + WasmWindowsTests.WinePrefix, "WINEPREFIX=" + WasmWindowsTests.WinePrefix, "WINEDEBUG=-all",
            "/bin/sh", "-c", "\"$0\" \"$1\" > \"$1.txt\" 2> \"$1.err\"; r=$?; cat \"$1.txt\"; [ $r = 0 ] || cat \"$1.err\"; rm \"$1.txt\" \"$1.err\"; exit $r", WasmWindowsTests.Wine!, exe);
        Directory.Delete(Path.GetDirectoryName(exe)!);
    }

    [Theory, InlineData(0), InlineData(3)]
    public async Task MacOS(int level)
    {
        string? loader = await CrossTests.Loader.Value;
        Assert.SkipWhen(loader == null || CrossTests.Qemu == null, "qemu-aarch64 or aarch64-linux-gnu-gcc is not installed");
        string exe = await WasmWindowsTests.CompileAsync("a64-macos", Source("macos.c"), $"-O{level}");
        await ExpectAsync("1 4\n6\n-3 1 5 9\n", exe, CrossTests.Qemu!, loader!, exe);
    }

    /// <summary>What a host cannot call.</summary>
    [Theory]
    [InlineData("a64-macos", "import_name(\"qsort\")", "void q(void *, long, long, int (*)(const void *, const void *));", "dlsym")]
    [InlineData("x64-windows", "import_name(\"qsort\")", "void q(void *, long, long, int (*)(const void *, const void *));", "GetProcAddress")]
    [InlineData("wasm32-wasi", "import_name(\"q\")", "void q(long double _Complex);", "must be numbers or pointers")]
    [InlineData("wasm32-wasi", "export_name(\"q\")", "int q(int a, ...) { return a; }", "must be numbers or pointers")]
    public async Task Rejected(string target, string attribute, string declaration, string why)
    {
        string source = Path.Combine(Path.GetTempPath(), "ftlc-test-" + Guid.NewGuid().ToString("N") + ".c");
        await File.WriteAllTextAsync(source, $"__attribute__(({attribute})) {declaration}\nint main(void) {{ return 0; }}\n", Cancel);
        try
        {
            Outcome o = await Proc.RunAsync(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", [Path.Combine(AppContext.BaseDirectory, "ftlc.dll"), "--target=" + target, source, "-o", source + ".exe"], 60, Cancel);
            Assert.False(o.Ok);
            Assert.Contains(why, o.Text, StringComparison.Ordinal);
        }
        finally { File.Delete(source); }
    }
}
