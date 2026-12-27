using Ftlc.Fuzz;
using Xunit;

namespace Ftlc.Tests;

/// <summary>Programs for other processors, under qemu. A process compiles for one target, so the compiler runs as one.</summary>
public sealed class CrossTests
{
    private static readonly string Corpus = Path.Combine(AppContext.BaseDirectory, "corpus");
    private static readonly string? Qemu = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':')
        .Select(d => Path.Combine(d, "qemu-aarch64")).FirstOrDefault(File.Exists);

    /// <summary>They print the bits, or the digits, of an 80-bit long double.</summary>
    private static readonly string[] OnlyX87 = ["bug_long_constants", "float_ops"];

    public static TheoryData<string, int> Programs()
    {
        var d = new TheoryData<string, int>();
        foreach (string f in Directory.EnumerateFiles(Corpus, "*.c").Order(StringComparer.Ordinal))
            if (Path.GetFileNameWithoutExtension(f) is var n && !OnlyX87.Contains(n)) for (int o = 0; o <= 3; o++) d.Add(n, o);
        return d;
    }

    [Theory, MemberData(nameof(Programs))]
    public async Task CorpusOnArm64Linux(string name, int level)
    {
        Assert.SkipWhen(Qemu == null, "qemu-aarch64 (package qemu-user) is not installed");
        CancellationToken ct = TestContext.Current.CancellationToken;
        string source = Path.Combine(Corpus, name + ".c"), exe = Path.Combine(Path.GetTempPath(), "ftlc-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Outcome c = await Proc.RunAsync(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
                [Path.Combine(AppContext.BaseDirectory, "ftlc.dll"), "--target=a64-linux", $"-O{level}", source, "-o", exe], 60, ct);
            Assert.True(c.Ok, c.Text);
            Outcome o = await Proc.RunAsync(Qemu!, [exe], 60, ct);
            Assert.True(o.Ok, o.Text);
            // Where char or long double matters, GCC and Clang for this processor have been asked.
            string own = Path.Combine(Corpus, name + ".a64.expected");
            Assert.Equal(await File.ReadAllTextAsync(File.Exists(own) ? own : Path.ChangeExtension(source, ".expected"), ct), o.Text);
        }
        finally { File.Delete(exe); }
    }
}
