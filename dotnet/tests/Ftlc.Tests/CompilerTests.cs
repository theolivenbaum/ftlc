using Ftlc.Fuzz;
using Ftlc.IR;
using Ftlc.Support;
using Xunit;

namespace Ftlc.Tests;

/// <summary>Compiles C and C++ programs with the port, runs them, and compares with what GCC and Clang agreed on.</summary>
public sealed class CompilerTests
{
    private static readonly string Corpus = Path.Combine(AppContext.BaseDirectory, "corpus");

    static CompilerTests() => Verifier.Enabled = true;

    public static TheoryData<string, int> Programs()
    {
        var d = new TheoryData<string, int>();
        foreach (string f in Directory.EnumerateFiles(Corpus, "*.c").Order(StringComparer.Ordinal))
            for (int o = 0; o <= 3; o++) d.Add(Path.GetFileName(f), o);
        foreach (string n in CxxPrograms())
            for (int o = 0; o <= 2; o += 2) d.Add(n + ".cpp", o);
        return d;
    }

    /// <summary>cxx/NAME, without the further files of a program: a+*.cpp are of the program a.cpp.</summary>
    internal static IEnumerable<string> CxxPrograms() => Directory.EnumerateFiles(Path.Combine(Corpus, "cxx"), "*.cpp").Select(f => "cxx/" + Path.GetFileNameWithoutExtension(f)).Where(n => !n.Contains('+')).Order(StringComparer.Ordinal);

    /// <summary>The files of a program: a path of the corpus, perhaps without its extension.</summary>
    internal static string[] Files(string path)
    {
        if (!Path.HasExtension(path)) path += File.Exists(path + ".cpp") ? ".cpp" : ".c";
        return !path.EndsWith(".cpp", StringComparison.Ordinal) ? [path] : [path, .. Directory.EnumerateFiles(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "+*.c*").Order(StringComparer.Ordinal)];
    }

    private static byte[] Compile(string path, string text, int level, int threads = 2, bool whole = false) =>
        Compiler.Compile([new Source(path, System.Text.Encoding.UTF8.GetBytes(text)) { Unit = Unit(text) }, .. path.Contains('/') ? Files(path)[1..].Select(f => new Source(f, File.ReadAllBytes(f))) : []], new CompileOptions { Level = level, Threads = threads, WholeRuntime = whole, Rounding = Rounds(text) });

    /// <summary>A first line '// flags: -frounding-math'. (The other flags there are for GCC and Clang.)</summary>
    internal static bool Rounds(string text) => text.StartsWith("// flags: -frounding-math", StringComparison.Ordinal);

    /// <summary>A first line '// ftlc: c++26 observe': C++26, with contracts that go on after a violation.</summary>
    private static UnitOptions? Unit(string text) => text.StartsWith("// ftlc: c++26", StringComparison.Ordinal)
        ? new UnitOptions { Cxx = true, StdCxx = 2026, Contracts = text.AsSpan(14).StartsWith(" observe") ? 2 : 3 } : null;

    internal static async Task<Outcome> RunAsync(byte[] image)
    {
        string exe = Path.Combine(Path.GetTempPath(), "ftlc-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            await File.WriteAllBytesAsync(exe, image, TestContext.Current.CancellationToken);
            File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return await Proc.RunAsync(exe, [], 30, TestContext.Current.CancellationToken);
        }
        finally { File.Delete(exe); }
    }

    [Theory, MemberData(nameof(Programs))]
    public async Task CorpusMatchesGccAndClang(string name, int level)
    {
        string path = Path.Combine(Corpus, name);
        Outcome o = await RunAsync(Compile(path, await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken), level));
        Assert.True(o.Ok, o.Text);
        Assert.Equal(await File.ReadAllTextAsync(Path.ChangeExtension(path, ".expected"), System.Text.Encoding.Latin1, TestContext.Current.CancellationToken), o.Text);
    }

    /// <summary>Programs of C that are C++ as well: the header of the intrinsics, GNU vectors.</summary>
    [Theory, InlineData("x86_intrinsics"), InlineData("x86_memory"), InlineData("x86_gnu_vectors"), InlineData("vec_reductions")]
    public async Task CorpusOfCIsTheSameInCxx(string name)
    {
        string path = Path.Combine(Corpus, name);
        Outcome o = await RunAsync(Compile(path + ".cpp", await File.ReadAllTextAsync(path + ".c", TestContext.Current.CancellationToken), 2));
        Assert.True(o.Ok, o.Text);
        Assert.Equal(await File.ReadAllTextAsync(path + ".expected", TestContext.Current.CancellationToken), o.Text);
    }

    /// <summary>Random programs print the same at every level. (The fuzzer itself also asks GCC and Clang.)</summary>
    [Theory, InlineData(1), InlineData(2), InlineData(3), InlineData(4), InlineData(5), InlineData(6), InlineData(7), InlineData(8), InlineData(100227)]
    public async Task RandomProgramsAgreeAcrossLevels(int seed)
    {
        string text = new Generator(seed).Generate().ToString();
        Outcome first = await RunAsync(Compile("p.c", text, 0));
        Assert.True(first.Ok, first.Text);
        for (int o = 1; o <= 3; o++) Assert.Equal(first.Text, (await RunAsync(Compile("p.c", text, o))).Text);
    }

    [Fact]
    public void OutputDoesNotDependOnThreads()
    {
        string text = new Generator(11).Generate().ToString();
        byte[] one = Compile("p.c", text, 3, 1);
        for (int n = 2; n <= 9; n += 3) Assert.True(one.AsSpan().SequenceEqual(Compile("p.c", text, 3, n)));
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2), InlineData(3)]
    public void WholeRuntimeCompiles(int level) => Assert.NotEmpty(Compile("p.c", "int main(void) { return 0; }", level, 4, whole: true));

    [Theory]
    [InlineData("int main(void) { return x; }")]
    [InlineData("int main(void) { int a = ; }")]
    [InlineData("int f(int); int main(void) { return f(1, 2); }")]
    [InlineData("int main(void) { switch (1) { case 1: case 1: ; } }")]
    [InlineData("#error stop\nint main(void) { return 0; }")]
    [InlineData("#include <no_such_file.h>\nint main(void) { return 0; }")]
    [InlineData("struct S; struct S s; int main(void) { return sizeof(struct S); }")]
    [InlineData("int undefined(void); int main(void) { return undefined(); }")]
    // Not ported: an error, never wrong code.
    [InlineData("int main(void) { _BitInt(200) z = 1; return (int)z; }")]
    [InlineData("int main(void) { _Decimal64 z = 1; return (int)z; }")]
    [InlineData("int main(void) { int k = 1; int f(int a) { return a + k; } return f(1); }")]
    [InlineData("int main(void) { int x; asm(\"frobnicate %0\" : \"=r\"(x)); return x; }")]
    public void BadProgramsGiveOneError(string text)
    {
        var e = Assert.Throws<CompileError>(() => Compile("p.c", text, 2));
        Assert.False(string.IsNullOrWhiteSpace(e.Message));
    }

    [Theory]
    [InlineData("\"{:d}\", \"x\"", "invalid format spec '{:d}' for argument 1")]
    [InlineData("\"{:.3}\", 5", "invalid format spec '{:.3}' for argument 1")]
    [InlineData("\"{} {}\", 1", "argument index out of range")]
    [InlineData("\"{:{}}\", 1", "argument index out of range")]
    [InlineData("\"{0} {}\", 1, 2", "cannot switch between manual and automatic")]
    [InlineData("\"{\"", "unmatched '{'")]
    [InlineData("\"}\"", "unmatched '}'")]
    public void BadFormatIsAnError(string arguments, string message)
    {
        var e = Assert.Throws<CompileError>(() => Compile("p.cpp", $"#include <print>\nint main() {{ std::println({arguments}); }}", 0));
        Assert.Contains(message, e.Message);
    }
}
