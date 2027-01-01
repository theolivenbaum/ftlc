using Ftlc.Cli;
using Ftlc.Fuzz;
using Ftlc.Support;
using Xunit;

namespace Ftlc.Tests;

/// <summary>The command line: sessions of the shell against what they should print (compared by hand with the original's
/// output, for which <c>tests/driver/run.sh SCRIPT ORIGINAL</c>), and the parsing of options.</summary>
public sealed class DriverTests
{
    private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "driver");

    [Theory, InlineData("options"), InlineData("units"), InlineData("flags"), InlineData("protect"), InlineData("ubsan"), InlineData("diagnostics"), InlineData("reports"), InlineData("load"), InlineData("targets"), InlineData("profile"), InlineData("literals"), InlineData("cxx"), InlineData("cxx-warnings"), InlineData("assert"), InlineData("assembly")]
    public async Task Session(string name)
    {
        Fuzz.Outcome o = await Proc.RunAsync("/bin/sh", [Path.Combine(Dir, "run.sh"), Path.Combine(Dir, name + ".sh"), "dotnet", Path.Combine(AppContext.BaseDirectory, "ftlc.dll")],
            100, TestContext.Current.CancellationToken);
        string got = System.Text.Encoding.UTF8.GetString(System.Text.Encoding.Latin1.GetBytes(o.Text));
        if (Environment.GetEnvironmentVariable("FTLC_UPDATE") is { Length: > 0 } to) await File.WriteAllTextAsync(Path.Combine(to, name + ".expected"), got, TestContext.Current.CancellationToken);
        Assert.Equal(await File.ReadAllTextAsync(Path.Combine(Dir, name + ".expected"), TestContext.Current.CancellationToken), got);
    }

    private static CommandLine Parse(string line) => CommandLine.Parse(line.Split(' '));

    [Theory, InlineData("a.c", 3), InlineData("-O a.c", 3), InlineData("-O0 a.c", 0), InlineData("-O1 a.c", 1), InlineData("-O9 a.c", 3), InlineData("-O2 -O0 a.c", 0), InlineData("-Os a.c", 2)]
    public void Levels(string line, int level) => Assert.Equal(level, Parse(line).Level);

    [Theory, InlineData("-std=c99", 199901, true), InlineData("-std=gnu11", 201112, false), InlineData("-std=c17", 201710, true), InlineData("-ansi", 0, true), InlineData("-std=gnu23", 202311, false)]
    public void Standards(string option, int version, bool strict)
    {
        CommandLine o = Parse(option + " a.c");
        Assert.Equal((version, strict), (o.StdC, o.StrictC));
    }

    [Fact]
    public void Directories()
    {
        CommandLine o = Parse("-isystem s -Ione -iquote q -I two -c a.c b.c -o x");
        Assert.Equal(["q", "one", "two", "s"], o.IncludeDirs);
        Assert.Equal((1, 3), (o.QuoteCount, o.SystemFrom));
        Assert.Equal(["a.c", "b.c"], o.Inputs.Select(i => i.Path));
    }

    [Fact]
    public void MacrosKeepTheirOrder() => Assert.Equal(["A", "B=2", "-A"], Parse("-DA -D B=2 -UA a.c").Defines);

    [Theory, InlineData("-fsanitize=undefined", true, false), InlineData("-fsanitize=undefined -fno-sanitize-recover=all", true, true),
     InlineData("-fsanitize=undefined -fno-sanitize=undefined", false, false), InlineData("-ftrapv", true, true)]
    public void Checks_(string line, bool on, bool abort)
    {
        CommandLine o = Parse(line + " a.c");
        Assert.Equal((on, abort), ((o.Sanitize & Checks.SignedOverflow) != 0, (o.SanitizeAborts & Checks.SignedOverflow) != 0));
    }

    [Theory, InlineData("-fstack-protector", 1), InlineData("-fhardened", 2), InlineData("-fhardened -fno-stack-protector", 0), InlineData("-fstack-protector-all -fhardened", 3)]
    public void StackProtector(string line, int level) => Assert.Equal(level, Parse(line + " a.c").StackProtector);

    [Theory, InlineData("-o"), InlineData("-O2 --no-such"), InlineData("-fno-such a.c"), InlineData("-std=c98 a.c"), InlineData("-x ada a.c")]
    public void Mistakes(string line) => Assert.Throws<UsageError>(() => Parse(line));

    [Fact]
    public void ResponseFilesQuoteLikeAShell()
    {
        string f = Path.GetTempFileName();
        try
        {
            File.WriteAllText(f, "-DA=\"x y\" 'b c.c'\n -O1\\ z");
            Assert.Equal(["-c", "-DA=x y", "b c.c", "-O1 z"], ResponseFiles.Expand(["-c", "@" + f], CommandLine.TakesValue));
        }
        finally { File.Delete(f); }
    }
}
