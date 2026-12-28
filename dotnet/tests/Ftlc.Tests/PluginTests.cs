using System.Text;
using Ftlc.Front;
using Ftlc.Fuzz;
using Ftlc.Plugins;
using Xunit;

namespace Ftlc.Tests;

/// <summary><c>__load</c> with the plugins of dotnet/plugins. The messages were compared with the original's, built with its plugins.</summary>
public sealed class PluginTests
{
    private sealed class Files(Dictionary<string, string> f) : IFileProvider
    {
        public byte[]? Read(string path) => f.TryGetValue(path, out string? t) ? Encoding.UTF8.GetBytes(t) : null;
    }

    // Once: the plugins are those of the process.
    static PluginTests() => Plugin.Use(new Data.Toml(), new Data.Csv(), new Data.Json(), new Data.Re(), new Data.Sql(), new TestPlugin());

    internal static void Register() { }

    private static CompileResult Build(string source, string file, string text) => Compiler.Build([new Source("p.c", Encoding.UTF8.GetBytes(source))],
        new CompileOptions { Level = 1, Files = new Files(new() { [file] = text }) });

    private static async Task<string> RunAsync(string source, string file, string text)
    {
        CompileResult r = Build(source, file, text);
        Assert.True(r.Image != null, r.Diagnostics);
        string exe = Path.Combine(Path.GetTempPath(), "ftlc-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            await File.WriteAllBytesAsync(exe, r.Image!, TestContext.Current.CancellationToken);
            File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Fuzz.Outcome o = await Proc.RunAsync(exe, [], 30, TestContext.Current.CancellationToken);
            Assert.True(o.Ok, o.Text);
            return Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(o.Text));
        }
        finally { File.Delete(exe); }
    }

    private const string Types = """
        #include <stdio.h>
        enum color { RED, DARK_GREEN = 5 };
        struct s { enum color c; int n; unsigned b : 3; _Bool f; const char *z; float q; char t[4]; short a[2]; struct { long x; } in; } v
        """;
    private const string Show = """
        int main(void) { printf("%d %d %d %d %s %g %s %d %d %ld\n", v.c, v.n, v.b, v.f, v.z ? v.z : "null", v.q, v.t, v.a[0], v.a[1], v.in.x); return 0; }
        """;

    [Fact]
    public async Task JsonFillsAStruct() => Assert.Equal("5 5 7 1 é\"😀 1000 abc 1 -2 9007199254740993\n",
        await RunAsync(Types + " = __load(\"d.json\");\n" + Show, "d.json",
            """{"c": "dark-green", "n": "DARK_GREEN", "b": 7, "f": true, "z": "\u00e9\"\ud83d\ude00", "Q": 1e3, "t": "abc", "a": [1, -2], "in": {"x": 9007199254740993}}"""));

    [Fact]
    public async Task TomlFillsAStruct() => Assert.Equal("0 31 1 0 two\nlines 0.5 x 3 4 -7\n",
        await RunAsync(Types + " = __load(\"d.toml\");\n" + Show, "d.toml",
            "c = 'red' # a comment\nn = 0x1F\nb = 1\nf = false\nz = \"\"\"\ntwo\nlines\"\"\"\nq = 0.5\nt = \"x\"\na = [3,\n 4]\n\n[in]\nx = -7\n"));

    [Fact]
    public async Task CsvFillsRows() => Assert.Equal("2 Tea, green 12 4.5|Coffee 0 7.25\n", await RunAsync("""
        #include <stdio.h>
        struct p { double price; const char *title; int stock; };
        int main(void)
        {
            struct p v[] = __load_lax("d.csv");
            printf("%zu %s %d %g|%s %d %g\n", sizeof v / sizeof *v, v[0].title, v[0].stock, v[0].price, v[1].title, v[1].stock, v[1].price);
            return 0;
        }
        """, "d.csv", "sku,Title,price,stock\r\nA1,\"Tea, green\",4.5,12\r\nB2,Coffee,7.25,\r\n"));

    [Fact]
    public async Task AutoTakesTheTypeOfTheFile() => Assert.Equal("EUR 1.08 3 1\n", await RunAsync("""
        #include <stdio.h>
        static auto m = __load("d.json");
        int main(void) { printf("%s %g %zu %d\n", m.currency, m.rates[1].v, sizeof m.rates / sizeof *m.rates, _Generic(m.int_, long: 1, default: 0)); return 0; }
        """, "d.json", """{"currency": "EUR", "rates": [{"v": 1}, {"v": 1.08}, {"v": 0.86}], "int": 3}"""));

    // More bits than a double has, and a larger range.
    [Fact]
    public async Task ALongDoubleHasAllItsBits() => Assert.Equal("1 1 1 1 1 1.1e+4000\n", await RunAsync("""
        #include <stdio.h>
        static struct { long double a, b, c, d, e, f; } v = __load("d.toml");
        int main(void) { printf("%d %d %d %d %d %Lg\n", v.a == 0.1L, v.b == -2.7e-3L, v.c == 9223372036854775807, v.d == -v.e, v.e > 1e4000L, v.f); return 0; }
        """, "d.toml", "a = 0.1\nb = -2.7e-3\nc = 9_223_372_036_854_775_807\nd = -inf\ne = +inf\nf = 1.1e4_000\n"));

    [Theory]
    [InlineData("d.json", """{"c": "gren"}""", "d.json:1:7: error: in v.c: 'gren' is not an enumerator; did you mean 'RED'?")]
    [InlineData("d.json", """{"c": 0, "n": 1, "b": 7}""", "d.json:1:1: error: in v.f: missing key 'f'")]
    [InlineData("d.json", """{"b": 8, "c": 0, "n": 1.5}""", "d.json:1:23: error: in v.n: 1.5 is not an integer (target 'int')")]
    [InlineData("d.json", """{"c": 0, "n": 0, "b": 8, "f": true, "z": "", "q": 1, "t": "", "a": [1, 2], "in": {"x": 1}}""", "d.json:1:23: error: in v.b: 8 is out of the range of a 3-bit 'unsigned int' bit-field (0 .. 7)")]
    [InlineData("d.json", """{"zz": 0}""", "d.json:1:2: error: in v: no field 'zz' in 'struct s'")]
    [InlineData("d.json", "[1,]", "d.json:1:3: error: in v: a trailing comma is not JSON")]
    [InlineData("d.toml", "a = 1\na.b = 2", "d.toml:2:1: error: in v: 'a' is already a value, not a table")]
    [InlineData("d.toml", "[t]\n[t]", "d.toml:2:2: error: in v: table 't' is defined twice")]
    [InlineData("d.toml", "z = 2024-02-30", "d.toml:1:5: error: in v: invalid date-time '2024-02-30'")]
    [InlineData("d.csv", "c\n1", "p.c:3:134: error: a CSV file loads into an array of rows (Row[], std::array<Row, N> or std::span<const Row>), not 'struct s'")]
    public void Mistakes(string file, string text, string error) =>
        Assert.Equal(error, Build(Types + $" = __load(\"{file}\");\n" + Show, file, text).Diagnostics.Split('\n')[0]);

    [Theory]
    [InlineData("a,b\n1,2\n3", "d.csv:3:1: error: in v[1]: row has 1 cells, expected 2")]
    [InlineData("a,c\n1,2", "d.csv:1:3: error: in v: header cell 'c' names no field of 'struct r' (its fields: a, b)")]
    [InlineData("a,b\n1,\"x", "d.csv:2:3: error: in v[0].b (column 'b'): unterminated quoted cell")]
    [InlineData("a,b\n1,x", "d.csv:2:3: error: in v[0].b (column 'b'): 'x' is not an enumerator")]
    public void MistakesInRows(string text, string error) =>
        Assert.Equal(error, Build("struct r { int a, b; } v[] = __load(\"d.csv\"); int main(void) { return 0; }", "d.csv", text).Diagnostics.Split('\n')[0]);

    [Fact]
    public void NamesMustDiffer() => Assert.Throws<ArgumentException>(() => Plugin.Use(new Data.Json(), new Data.Json()));
}
