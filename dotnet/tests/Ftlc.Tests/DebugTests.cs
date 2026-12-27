using System.Text;
using System.Text.RegularExpressions;
using Ftlc.Fuzz;
using Ftlc.Support;
using Xunit;

namespace Ftlc.Tests;

/// <summary>-g, as gdb sees it. The expected sessions were compared by hand with those of the original's programs.</summary>
public sealed partial class DebugTests
{
    private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "debug");
    private static readonly string? Gdb = Array.Find(["/usr/bin/gdb", "/usr/local/bin/gdb"], File.Exists);

    [GeneratedRegex("0x[0-9a-f]+")] private static partial Regex Address();

    private static byte[] Compile(string name, int level, bool debug, bool symbols = false) =>
        Compiler.Compile([new Source(name + Extension(name), File.ReadAllBytes(Path.Combine(Dir, name + Extension(name))))],
            new CompileOptions { Level = level, Debug = debug, Symbols = symbols, IncludeDirs = [Dir] });

    private static string Extension(string name) => File.Exists(Path.Combine(Dir, name + ".c")) ? ".c" : ".cpp";

    private static async Task<string> SessionAsync(byte[] image, string script)
    {
        string exe = Path.Combine(Path.GetTempPath(), "ftlc-debug-" + Guid.NewGuid().ToString("N"));
        try
        {
            await File.WriteAllBytesAsync(exe, image, TestContext.Current.CancellationToken);
            File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Outcome o = await Proc.RunAsync(Gdb!, ["-q", "-nx", "-batch", "-ex", "set pagination off", "-ex", "set debuginfod enabled off", "-ex", "set width 0",
                "-cd", Dir, "-x", script, exe], 100, TestContext.Current.CancellationToken);
            Assert.True(o.Ok, o.Text);
            return Address().Replace(o.Text.Replace(Dir + "/", ""), "0x?");
        }
        finally { File.Delete(exe); }
    }

    [Theory, InlineData("list"), InlineData("frames"), InlineData("objects")]
    public async Task GdbShowsLinesTypesAndVariables(string name)
    {
        if (Gdb == null) Assert.Skip("no gdb");
        string got = await SessionAsync(Compile(name, 0, true), Path.Combine(Dir, name + ".gdb"));
        if (Environment.GetEnvironmentVariable("FTLC_UPDATE") is { Length: > 0 } to) await File.WriteAllTextAsync(Path.Combine(to, name + ".expected"), got, TestContext.Current.CancellationToken);
        Assert.Equal(await File.ReadAllTextAsync(Path.Combine(Dir, name + ".expected"), TestContext.Current.CancellationToken), got);
    }

    [Theory, InlineData("frames", 0), InlineData("frames", 2), InlineData("list", 3), InlineData("objects", 0), InlineData("objects", 2)]
    public async Task TheStackUnwindsAtEveryInstruction(string name, int level)
    {
        if (Gdb == null) Assert.Skip("no gdb");
        string got = await SessionAsync(Compile(name, level, true), Path.Combine(Dir, "unwind.py"));
        Assert.EndsWith("unwound\n", got);
        Assert.DoesNotContain("lost", got);
    }

    /// <summary>-g changes nothing in optimized code.</summary>
    [Theory, InlineData("frames"), InlineData("list"), InlineData("objects")]
    public void DebugInformationDoesNotChangeCode(string name)
    {
        byte[] plain = Compile(name, 2, false), debug = Compile(name, 2, true);
        // The header says where the sections are.
        Assert.True(plain.AsSpan(64).SequenceEqual(debug.AsSpan(64, plain.Length - 64)));
        Assert.True(debug.AsSpan().IndexOf(Encoding.ASCII.GetBytes(".debug_line")) > 0);
    }
}
