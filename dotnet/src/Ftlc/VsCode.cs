using System.Text.Encodings.Web;
using System.Text.Json;
using Ftlc.Support;

namespace Ftlc.Cli;

/// <summary>--emit-vscode: an extension for VS Code with grammars for FTLC's template strings and tagged literals in C++. The port's plugins
/// have no literals, so this is what the original writes without plugins.</summary>
public static class VsCode
{
    private const string Ours = "\"name\": \"ftlc-plugins-syntax\"";
    private static readonly int[] Fences = [1, 4, 3, 2];

    public static async Task EmitAsync(string dir, CancellationToken ct)
    {
        dir = dir.Length > 1 ? dir.TrimEnd('/') : dir;
        if (dir.Length == 0) throw new UsageError("--emit-vscode=: no directory", 1);
        string package = dir + "/package.json";
        try
        {
            if (File.Exists(package) && !(await File.ReadAllTextAsync(package, ct)).Contains(Ours, StringComparison.Ordinal))
                throw new UsageError($"--emit-vscode=: '{package}' belongs to another project; name a new directory", 1);
            Directory.CreateDirectory(dir + "/syntaxes");
            Task Put(string name, byte[] json) => File.WriteAllBytesAsync($"{dir}/syntaxes/ftlc-{name}.tmLanguage.json", json, ct);
            await File.WriteAllBytesAsync(package, Package(), ct);
            await Put("literals", Literals());
            await Put("holes-dollar", Holes("dollar", @"\$\{"));
            await Put("holes-brace", Holes("brace", @"\{(?!\{)"));
            for (int n = 2; n <= 4; n++) await Put($"holes-fence{n}", Holes($"fence{n}", string.Concat(Enumerable.Repeat(@"\$", n)) + @"\{"));
            await Put("escapes-brace", Escapes());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UsageError($"cannot write to '{dir}': {e.Message}", 1); }
    }

    private static byte[] Json(int indent, Action<Utf8JsonWriter> body)
    {
        using var m = new MemoryStream();
        using (var w = new Utf8JsonWriter(m, new JsonWriterOptions { Indented = true, IndentSize = indent, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, NewLine = "\n" }))
        {
            w.WriteStartObject();
            body(w);
            w.WriteEndObject();
        }
        m.WriteByte((byte)'\n');
        return m.ToArray();
    }

    /// <summary>"key": {"name": scope}</summary>
    private static void Named(Utf8JsonWriter w, string key, string scope)
    {
        w.WriteStartObject(key);
        w.WriteString("name", scope);
        w.WriteEndObject();
    }

    private static void Includes(Utf8JsonWriter w, params ReadOnlySpan<string> what)
    {
        w.WriteStartArray("patterns");
        foreach (string s in what)
        {
            w.WriteStartObject();
            w.WriteString("include", s);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static byte[] Package() => Json(2, w =>
    {
        w.WriteString("name", "ftlc-plugins-syntax");
        w.WriteString("displayName", "FTLC tagged literals");
        w.WriteString("version", "0.1.0");
        w.WriteString("publisher", "ftlc");
        w.WriteString("description", "Highlights FTLC template strings and tagged literals (sql`...`, re`...`) in C++ using VS Code's own grammars.");
        w.WriteStartObject("engines");
        w.WriteString("vscode", "^1.80.0");
        w.WriteEndObject();
        w.WriteStartArray("categories");
        w.WriteStringValue("Programming Languages");
        w.WriteEndArray();
        w.WriteStartObject("contributes");
        w.WriteStartArray("grammars");
        foreach (string s in (string[])["literals", "holes.dollar", "holes.brace", "escapes.brace", "holes.fence4", "holes.fence3", "holes.fence2"])
        {
            w.WriteStartObject();
            w.WriteString("scopeName", $"ftlc.{s}.injection");
            w.WriteString("path", $"./syntaxes/ftlc-{s.Replace('.', '-')}.tmLanguage.json");
            w.WriteStartArray("injectTo");
            w.WriteStringValue("source.cpp");
            w.WriteEndArray();
            if (s == "literals")
            {
                w.WriteStartObject("embeddedLanguages");
                w.WriteString("meta.embedded.line.ftlc.hole", "cpp");
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    });

    private static byte[] Literals() => Json(1, w =>
    {
        w.WriteString("scopeName", "ftlc.literals.injection");
        w.WriteString("injectionSelector", "L:source.cpp -comment -string -meta.ftlc.foreign");
        Includes(w, "#literals");
        w.WriteStartObject("repository");
        w.WriteStartObject("literals");
        w.WriteStartArray("patterns");
        w.WriteStartObject();
        w.WriteString("match", @"(\s*)\b(__load_lax|__load|__import_type|__import|__collect|__has_ftlc_plugin)\b");
        w.WriteStartObject("captures");
        Named(w, "2", "support.function.builtin.ftlc");
        w.WriteEndObject();
        w.WriteEndObject();
        foreach (bool tagged in (bool[])[true, false])
            foreach (int n in Fences)
            {
                string ticks = n == 1 ? "`" : $"`{{{n}}}";
                w.WriteStartObject();
                w.WriteString("begin", $@"{(tagged ? @"\b([A-Za-z_]\w*)" : @"(?<![\w$])")}({ticks})(?!`)");
                w.WriteStartObject("beginCaptures");
                if (tagged) Named(w, "1", "entity.name.function.macro.ftlc.tag");
                Named(w, tagged ? "2" : "1", "punctuation.definition.string.begin.ftlc");
                w.WriteEndObject();
                w.WriteString("end", n == 1 ? @"(?:^[ \t]*)?`" : $@"(?:^[ \t]*)?(?<!`){ticks}(?!`)");
                w.WriteStartObject("endCaptures");
                Named(w, "0", "punctuation.definition.string.end.ftlc");
                w.WriteEndObject();
                w.WriteString("name", "string.quoted.other.template.ftlc");
                w.WriteString("contentName", n == 1 ? "meta.ftlc.dollar-holes" : $"meta.ftlc.fence{n}-holes");
                if (n == 1) Includes(w, "#escape");
                w.WriteEndObject();
            }
        w.WriteEndArray();
        w.WriteEndObject();
        w.WriteStartObject("escape");
        w.WriteString("match", @"\\[\\`]");
        w.WriteString("name", "constant.character.escape.ftlc");
        w.WriteEndObject();
        w.WriteEndObject();
    });

    private static byte[] Holes(string style, string opener) => Json(1, w =>
    {
        w.WriteString("scopeName", $"ftlc.holes.{style}.injection");
        w.WriteString("injectionSelector", $"L:meta.ftlc.{style}-holes");
        Includes(w, "#hole");
        w.WriteStartObject("repository");
        w.WriteStartObject("hole");
        w.WriteString("begin", opener);
        w.WriteString("end", @"\}");
        w.WriteStartObject("beginCaptures");
        Named(w, "0", "punctuation.definition.template-expression.begin.ftlc");
        w.WriteEndObject();
        w.WriteStartObject("endCaptures");
        Named(w, "0", "punctuation.definition.template-expression.end.ftlc");
        w.WriteEndObject();
        w.WriteString("name", "meta.template.expression.ftlc meta.embedded.line.ftlc.hole");
        w.WriteString("contentName", "source.cpp");
        Includes(w, "ftlc.literals.injection#literals", "#braces", "source.cpp");
        w.WriteEndObject();
        w.WriteStartObject("braces");
        w.WriteString("begin", @"\{");
        w.WriteString("end", @"\}");
        Includes(w, "#braces", "source.cpp");
        w.WriteEndObject();
        w.WriteEndObject();
    });

    private static byte[] Escapes() => Json(1, w =>
    {
        w.WriteString("scopeName", "ftlc.escapes.brace.injection");
        w.WriteString("injectionSelector", "L:meta.ftlc.brace-holes -meta.embedded.line.ftlc.hole");
        w.WriteStartArray("patterns");
        w.WriteStartObject();
        w.WriteString("match", @"\{\{|\}\}");
        w.WriteString("name", "constant.character.escape.ftlc");
        w.WriteEndObject();
        w.WriteEndArray();
    });
}
