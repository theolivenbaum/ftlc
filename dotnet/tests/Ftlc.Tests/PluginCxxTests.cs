using System.Text;
using Ftlc.Front;
using Ftlc.Fuzz;
using Ftlc.Support;
using Xunit;

namespace Ftlc.Tests;

/// <summary>Plugins in C++: tagged literals (re), __import (sql). The messages were compared with the original's, built with its plugins.</summary>
public sealed class PluginCxxTests
{
    private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "plugins");

    private sealed class Files(Dictionary<string, string> f) : IFileProvider
    {
        public byte[]? Read(string path) => f.TryGetValue(path, out string? t) ? Encoding.UTF8.GetBytes(t) : null;
    }

    static PluginCxxTests() => PluginTests.Register();

    private static CompileResult Build(string source, params ReadOnlySpan<(string Path, string Text)> files)
    {
        var all = new Dictionary<string, string>();
        foreach (var (path, text) in files) all.Add(path, text);
        return Compiler.Build([new Source("p.cpp", Encoding.UTF8.GetBytes(source)), .. all.Where(f => f.Key.EndsWith(".cpp", StringComparison.Ordinal)).Select(f => new Source(f.Key, Encoding.UTF8.GetBytes(f.Value)))], new CompileOptions { Level = 1, Files = new Files(all) });
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("other", true)]
    [InlineData("cli", false)]
    public void WarningsOfOnePlugin(string? off, bool shown)
    {
        var w = new WarningOptions();
        if (off != null) Assert.True(w.Set("plugin-" + off, false));
        var o = new CompileOptions { Level = 1, Diagnostics = new DiagnosticOptions { Warnings = w } };
        CompileResult r = Compiler.Build([new Source("p.cpp", "[[cli::command]] int a(cli::context&) { return 0; }\nint main() { return (int)__collect(cli::command).size() - 1; }\n"u8.ToArray())], o);
        Assert.NotNull(r.Image);
        Assert.Equal(shown, r.Diagnostics.Contains("warning: 'a' has no help [-Wplugin-cli]"));
    }

    private static async Task<string> RunAsync(CompileResult r)
    {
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

    [Fact]
    public async Task PatternsMatchAsInTheOriginal() => Assert.Equal(await File.ReadAllTextAsync(Path.Combine(Dir, "regex.expected"), TestContext.Current.CancellationToken),
        await RunAsync(Build(await File.ReadAllTextAsync(Path.Combine(Dir, "regex.cpp"), TestContext.Current.CancellationToken))));

    [Fact]
    public async Task AnEmptyTextStartsAndEnds() => Assert.Equal("1 1 1 0\n", await RunAsync(Build("""
        #include <cstdio>
        int main() { std::printf("%d %d %d %d\n", re`$^`.match(""), re`$^`.search("").found, re`^$`.match(""), re`$^`.match("a")); }
        """)));

    /// <summary>What -E prints of literals compiles, without macros and plugins, to the same program.</summary>
    [Fact]
    public async Task PreprocessedLiteralsCompile()
    {
        CompileResult r = Compiler.Build([new Source("p.cpp", """
            #include <cstdio>
            #define T "ab"
            int main() { int n = 3; std::printf("%d %s\n", re`a+b`.match(T), `x${n + sizeof(T)}y`.c_str()); }
            """u8.ToArray())], new CompileOptions(), Stage.Preprocess);
        Assert.DoesNotContain("`", r.Text);
        Assert.Equal("1 x6y\n", await RunAsync(Build(r.Text!)));
    }

    [Fact]
    public async Task AFileDeclaresStructs() => Assert.Equal("2 Tea none 1.5 1\nsn 7 1\n", await RunAsync(Build("""
        #include <cstdio>
        __import("a.sql");
        __import("a.sql");
        namespace z { __import("d/*.sql"); }
        using T = __import_type("n.typ");
        int main() {
            item x{.id = 2, .name = "Tea", .note = {}, .price = 1.5, .raw = {1}};
            std::printf("%lld %s %s %g %zu\n", x.id, x.name.c_str(), x.note ? x.note->c_str() : "none", x.price, x.raw.size());
            T t{7};
            z::sn s{t.a}; __import_type("n.typ") u = t;
            std::printf("%s %lld %d\n", z::sn::sql_table, *s.a, __is_same(T, decltype(u)));
        }
        """, ("a.sql", "CREATE TABLE item (id INTEGER PRIMARY KEY, name TEXT NOT NULL, note TEXT, price REAL NOT NULL, raw BLOB NOT NULL); CREATE INDEX i ON item(name);"),
             ("d/n.sql", "create table sn (a int);"), ("n.typ", "long long a\nchar b[3]"), ("glob:d/*.sql", "d/n.sql"))));

    private const string Header = """
        #pragma once
        namespace app { struct [[cli::shape]] point { int x, y; [[cli::shape]] int hidden; }; enum class [[cli::shape]] color { red, green, blue }; }
        [[cli::command("From a header")]] int shared(cli::context& c);
        """;

    [Fact]
    public async Task ATableOfWhatIsMarkedInAllFiles() => Assert.Equal("""
        shared|From a header|0
        hello|Says hello|7
        twice|Two|0
        run-it|Runs|0
        other|Its own type|0
        app::point 12 2|app::color 4 3|
        103 6 -1 9 11

        """, await RunAsync(Build("""
        #include <cstdio>
        #include "h.h"
        constexpr int seven = 7;
        [[cli::command("Says " "hello", "hello", seven)]] int hello(cli::context& c) { return c.argc + 100; }
        static const auto& before = __collect(cli::command);
        namespace app { template <class T> int none(T); [[cli::command("Two"), nodiscard]] int twice(cli::context& c) noexcept { return 2 * c.argc; } }
        int main() {
            for (const auto& c : __collect(cli::command)) std::printf("%.*s|%.*s|%d\n", (int)c.name.size(), c.name.data(), (int)c.help.size(), c.help.data(), c.line);
            for (auto& s : __collect(cli::shape)) std::printf("%.*s %zu %d|", (int)s.name.size(), s.name.data(), s.size, s.count);
            std::printf("\n");
            for (auto n : {"hello", "twice", "zz", "run-it", "other"}) std::printf(n[0] == 'o' ? "%d\n" : "%d ", cli::dispatch(before, n, {3}));
        }
        """,
        ("h.h", Header), ("b.cpp", """
        #include "h.h"
        int shared(cli::context& c) { return 1; }
        namespace deep::er { inline namespace v1 { struct tool { [[cli::command("Runs", "run-it")]] static int run(cli::context& c) { return c.argc * 3; } }; } }
        extern "C" { [[cli::command("Its own type")]] int other(cli::context&) { return 11; } }
        """))));

    [Fact]
    public async Task FilesFillWhatCxxHas() => Assert.Equal("Tea x 5 1.5 2:y 1 7|1 0 Coffee 0 7.25|2 2 -0 0|3 1 abc 4\n", await RunAsync(Build("""
        #include <array>
        #include <cstdio>
        #include <optional>
        #include <span>
        #include <string_view>
        using sv = std::string_view;
        enum class level { red, dark_green = 5 };
        struct server { sv host; unsigned char port; std::optional<int> weight; };
        struct config { sv name; const char* c; level lvl; std::array<double, 2> r; std::span<const server> servers; std::optional<server> none; int d = 7; };
        constexpr config c = __load("a.json");
        static_assert(c.servers[1].port == 2 && !c.servers[0].weight && c.servers[1].weight == 1 && !c.none);
        struct item { sv title; double price; std::optional<int> stock; };
        constexpr item items[] = __load("i.csv");
        constexpr auto rows = __load("i.csv");
        static_assert(__is_same(decltype(rows[0].stock), std::optional<long>) && sizeof items / sizeof *items == rows.size());
        template <class T> T get() { static constexpr T t = __load("n.toml"); return t; }
        struct ints { int x, y; };
        struct floats { double x; float y; };
        constexpr unsigned char bytes[] = __load("b.bin");
        constexpr sv text = __load("b.bin");
        static_assert(bytes[1] == 'b' && text.size() == sizeof bytes);
        int main() {
            const auto local = __load("a.json");
            std::printf("%.*s %s %d %g %zu:%.*s %d %d|", (int)c.name.size(), c.name.data(), c.c, (int)c.lvl, c.r[0], c.servers.size(), (int)c.servers[1].host.size(), c.servers[1].host.data(), *c.servers[1].weight, c.d);
            std::printf("%d %d %.*s %d %g|", items[0].stock.has_value(), items[1].stock.has_value(), (int)rows[1].title.size(), rows[1].title.data(), rows[1].stock.has_value(), rows[1].price);
            std::printf("%d %g %g %d|", get<ints>().x, get<floats>().x, -get<floats>().y, get<ints>().y);
            std::printf("%zu %ld %.*s %zu\n", local.name.size(), local.servers[0].port, 3, text.data(), text.size());
        }
        """,
        ("a.json", """{"name": "Tea", "c": "x", "lvl": "dark-green", "r": [1.5, -0.0], "servers": [{"host": "x", "port": 1}, {"host": "y", "port": 2, "weight": 1}]}"""),
        ("i.csv", "title,price,stock\nTea,4.5,12\nCoffee,7.25,\n"), ("n.toml", "x = 2\ny = 0\n"), ("b.bin", "abc\n"))));

    [Fact]
    public async Task ALoadInAHeaderIsOneVariable() => Assert.Equal("1 2 2\n", await RunAsync(Build("""
        #include "h.h"
        extern "C" int printf(const char*, ...);
        const s* other();
        int main() { printf("%d %d %ld\n", other() == &a, a.v[1], b.v[1]); }
        """,
        ("h.h", "#include <array>\n#include <span>\nstruct s { std::span<const int> v; };\ninline constexpr s a = __load(\"s.json\");\ninline constexpr auto b = __load(\"s.json\");\n"),
        ("s.json", """{"v": [1, 2, 3]}"""), ("q.cpp", "#include \"h.h\"\nconst s* other() { return &a; }\n"))));

    [Theory]
    [InlineData("struct a { short port; const char* lvl; } v = __load(\"p.json\");", "p.json:1:10: error: in v.port: 70000 is out of the range of 'short int' (-32768 .. 32767)")]
    [InlineData("struct a { int port; enum class e { red } lvl; } v = __load(\"p.json\");", "p.json:1:24: error: in v.lvl: 'gren' is not an enumerator of 'a::e'")]
    [InlineData("struct a { int port; }; const a& v = __load(\"p.json\");", "p.cpp:1:38: error: a reference cannot be loaded ('const a&')")]
    [InlineData("struct a { a(); int port; } v = __load(\"p.json\");", "p.cpp:1:33: error: 'a' has user-declared constructors (not an aggregate)")]
    [InlineData("class a { int port; } v = __load(\"p.json\");", "p.cpp:1:27: error: 'a' has private or protected members (not an aggregate)")]
    [InlineData("struct a { int port, lvl, q; } v = __load(\"p.json\");", "p.json:1:24: error: in v.lvl: expected an integer, got a string")]
    [InlineData("int f(int); int x = f(__load(\"p.json\"));", "p.cpp:1:23: error: '__load' can only initialize a variable (as the whole initializer)")]
    [InlineData("auto x = __load(\"zz.json\");", "p.cpp:1:17: error: 'zz.json' file not found")]
    public void MistakesOfLoads(string source, string error) => Assert.StartsWith(error, Build(source + "\n", ("p.json", """{"port": 70000, "lvl": "gren"}""")).Diagnostics);

    [Theory]
    [InlineData("auto& t = __collect(cli::zz);", "p.cpp:1:11: error: plugin 'cli' does not collect 'zz' (it collects 'command', 'shape')")]
    [InlineData("auto& t = __collect(re::zz);", "p.cpp:1:11: error: plugin 're' does not collect 'zz' (it has no collector)")]
    [InlineData("auto& t = __collect(zz::a);", "p.cpp:1:11: error: no plugin named 'zz' (for '__collect(zz::a)')")]
    [InlineData("auto& t = __collect(3);", "p.cpp:1:11: error: '__collect' takes one plugin attribute that a plugin collects, written in place: '__collect(plugin::attr)'")]
    [InlineData("[[cli::command]] int v; int main() {}", "p.cpp:1:3: error: 'v' is no function")]
    [InlineData("[[cli::command]] int f(int); int main() {}", "p.cpp:1:22: error: 'f' must take a cli::context&")]
    [InlineData("[[cli::command(f)]] int f(cli::context&); int main() {}", "p.cpp:1:16: error: the argument of plugin attribute 'cli::command' is not a constant expression")]
    [InlineData("[[cli::command(\"\")]] static int f(cli::context&) { return 0; } int main() {}", "p.cpp:1:3: error: '[[cli::command]]' on 'f', which has internal linkage")]
    [InlineData("[[cli::command]] int f(cli::context&); int main() {}", "p.cpp:1:3: warning: 'f' has no help [-Wplugin-cli]")]
    [InlineData("__import(\"a.typ\"); int main() {}", "a.typ:2:1: error: no field starts with '!'")]
    public void MistakesOfTables(string source, string error) => Assert.StartsWith(error, Build(source + "\n", ("a.typ", "int a\n!")).Diagnostics);

    [Theory]
    [InlineData("auto m = re`(a`;", "p.cpp:1:13: error: missing ')'")]
    [InlineData("auto m = re`a${1}`;", "p.cpp:1:")]
    [InlineData("auto m = rx`a`;", "p.cpp:1:10: error: no plugin provides the literal kind 'rx' (available: 're', template strings (untagged))")]
    [InlineData("__import(\"zz.sql\");", "p.cpp:1:10: error: 'zz.sql' file not found")]
    [InlineData("__import(\"zz/*.sql\");", "p.cpp:1:10: error: 'zz/*.sql' matches no file")]
    [InlineData("__import(\"x.txt\");", "p.cpp:1:10: error: no plugin provides declarations for 'x.txt' (providers: .typ, .sql)")]
    [InlineData("__import(\"x.sql\")", "p.cpp:1:18: error: expected ';'")]
    [InlineData("__import(3);", "p.cpp:1:1: error: '__import' takes one string literal: the file's path")]
    [InlineData("int f() { __import(\"x.sql\"); }", "p.cpp:1:11: error: '__import' can only appear at namespace scope")]
    [InlineData("struct s { __import(\"x.sql\"); };", "p.cpp:1:12: error: '__import' can only appear at namespace scope")]
    [InlineData("__import_type(\"x.sql\") v;", "p.cpp:1:15: error: plugin sql names no type for 'x.sql'")]
    [InlineData("__import_type(\"*.sql\") v;", "p.cpp:1:15: error: '__import_type' names one file: '*.sql' is a path pattern")]
    [InlineData("__import(\"y.sql\");", "y.sql:1:23: error: expected ',' or a column constraint (PRIMARY KEY, NOT NULL, DEFAULT, ...), found '3'")]
    public void Mistakes(string source, string error) => Assert.StartsWith(error, Build(source + "\n",
        ("x.sql", "create table t (a int);"), ("x.txt", ""), ("y.sql", "create table t (a int 3);")).Diagnostics);
}
