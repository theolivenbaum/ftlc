using Ftlc.Fuzz;
using Xunit;

namespace Ftlc.Tests;

/// <summary>Programs for other processors, under qemu. A process compiles for one target, so the compiler runs as one.</summary>
public sealed class CrossTests
{
    private static readonly string Corpus = Path.Combine(AppContext.BaseDirectory, "corpus");
    internal static readonly string? Qemu = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':')
        .Select(d => Path.Combine(d, "qemu-aarch64")).FirstOrDefault(File.Exists);

    /// <summary>They print the bits, or the digits, of an 80-bit long double.</summary>
    internal static readonly string[] OnlyX87 = ["bug_long_constants", "float_ops", "float_formats", "long_double_math", "cxx/float_class_functions"];

    /// <summary>They have x86-64 instructions.</summary>
    internal static readonly string[] OnlyX64 = ["inline_asm", "file_scope_asm", "naked_functions", "cxx/intrinsics", "cxx/embed_vectors"];

    /// <summary>They call functions of libSystem that the loader does not have.</summary>
    private static readonly string[] NotInLoader = ["cxx/lib-io", "cxx/lib-misc", "cxx/lib-regressions", "cxx/lib-chrono", "cxx/lib-filesystem", "cxx/lib-iostreams", "cxx/lib-random", "cxx/lib-threads"];

    public static TheoryData<string, int> Programs()
    {
        var d = new TheoryData<string, int>();
        foreach (string f in Directory.EnumerateFiles(Corpus, "*.c").Order(StringComparer.Ordinal))
            if (Path.GetFileNameWithoutExtension(f) is var n && !OnlyX87.Contains(n) && !OnlyX64.Contains(n) && !n.StartsWith("x86_", StringComparison.Ordinal)) for (int o = 0; o <= 3; o++) d.Add(n, o);
        foreach (string n in CompilerTests.CxxPrograms()) if (!OnlyX64.Contains(n) && !OnlyX87.Contains(n)) d.Add(n, 2);
        return d;
    }

    /// <summary>The loader has no uname, and macOS no clone.</summary>
    public static TheoryData<string, int> EndLevels() => [.. Programs().Where(p => p.Data.Item2 is 0 or 3 && p.Data.Item1 is not ("posix_headers" or "clone_without_handlers") || p.Data.Item1.StartsWith("cxx/", StringComparison.Ordinal) && !NotInLoader.Contains(p.Data.Item1))];

    private static async Task RunAsync(string target, string name, int level, string expected, params string[] runner)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string exe = Path.Combine(Path.GetTempPath(), "ftlc-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Outcome c = await Proc.RunAsync(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
                [Path.Combine(AppContext.BaseDirectory, "ftlc.dll"), "--target=" + target, $"-O{level}", .. CompilerTests.Rounds(await File.ReadAllTextAsync(CompilerTests.Files(Path.Combine(Corpus, name))[0], ct)) ? (string[])["-frounding-math"] : [], .. CompilerTests.Files(Path.Combine(Corpus, name)), "-o", exe], 60, ct);
            Assert.True(c.Ok, c.Text);
            Outcome o = await Proc.RunAsync(Qemu!, [.. runner, exe], 60, ct);
            Assert.True(o.Ok, o.Text);
            Assert.Equal(await File.ReadAllTextAsync(Path.Combine(Corpus, expected), System.Text.Encoding.Latin1, ct), o.Text);
        }
        finally { File.Delete(exe); }
    }

    [Theory, MemberData(nameof(Programs))]
    public async Task CorpusOnArm64Linux(string name, int level)
    {
        Assert.SkipWhen(Qemu == null, "qemu-aarch64 (package qemu-user) is not installed");
        // Where char or long double matters, GCC and Clang for this processor have been asked.
        string own = name + ".a64.expected";
        await RunAsync("a64-linux", name, level, File.Exists(Path.Combine(Corpus, own)) ? own : name + ".expected");
    }

    /// <summary>macOS programs run in a small loader (tests/macho.c) that stands in for dyld and libSystem.</summary>
    [Theory, MemberData(nameof(EndLevels))]
    public async Task CorpusOnArm64MacOS(string name, int level)
    {
        Assert.SkipWhen(Qemu == null, "qemu-aarch64 (package qemu-user) is not installed");
        string? loader = await Loader.Value;
        Assert.SkipWhen(loader == null, "aarch64-linux-gnu-gcc (package gcc-aarch64-linux-gnu), which builds the loader, is not installed");
        await RunAsync("a64-macos", name, level, name + (name is "convert" or "bitint_field_layout" or "bitint_wide_alignment" ? ".a64.expected" : ".expected"), loader!);
    }

    internal static readonly Lazy<Task<string?>> Loader = new(async () =>
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "macho-loader");
        try
        {
            Outcome o = await Proc.RunAsync("aarch64-linux-gnu-gcc", ["-O1", "-static", Path.Combine(AppContext.BaseDirectory, "macho.c"), "-o", exe, "-lpthread"], 60, CancellationToken.None);
            Assert.True(o.Ok, o.Text);
            return exe;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    });
}
