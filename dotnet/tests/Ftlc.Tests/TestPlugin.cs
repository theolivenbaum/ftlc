using System.Text;
using Ftlc.Plugins;

namespace Ftlc.Tests;

/// <summary>What no plugin of dotnet/plugins does: a type for a file, and tables of what has an attribute.</summary>
internal sealed class TestPlugin : Plugin
{
    public override string Name => "cli";
    public override IReadOnlyList<string> Providers => [".typ"];
    public override IReadOnlyList<(string, string)> Collects => [("command", "::cli::command_t"), ("shape", "::cli::shape_t")];
    public override IReadOnlyList<string> SupportHeaders => ["string_view", "vector"];
    public override string Support => """
        namespace cli {
        struct context { int argc; };
        struct command_t { std::string_view name, help; int (*run)(context&); int line; };
        struct shape_t { std::string_view name; std::size_t size; int count; };
        inline int dispatch(std::span<const command_t> all, std::string_view name, context c)
        { for (const command_t& x : all) if (x.name == name) return x.run(c); return -1; }
        }
        """;

    /// <summary>A line for each field: its type and its name.</summary>
    public override void Provide(PluginFile f, Code o)
    {
        o.Type = "record";
        o.Add("struct record {", 0);
        int at = 0;
        foreach (string line in Encoding.UTF8.GetString(f.Bytes).Split('\n'))
        {
            if (line.StartsWith('!')) throw new PluginError(at, "no field starts with '!'", 1);
            if (line.Length > 0) o.Add(line + ";", at);
            at += line.Length + 1;
        }
        o.Add("};", 0);
    }

    public override void Collect(ProgramView program, string attribute, Code o)
    {
        foreach (Decl d in program.Marked("cli", attribute))
        {
            PluginAttribute a = d.Attribute("cli", attribute)!;
            if (attribute == "shape")
            {
                o.Add($"{{\"{d.Qualified}\", sizeof({d.Qualified}), {d.Fields.Count(f => f.Attributes.Count == 0) + d.Enumerators.Count}}},", 0);
                continue;
            }
            if (d.Kind != DeclKind.Function) throw new PluginError(a.Place, $"'{d.Name}' is no function");
            if (d.Parameters is not [{ Type: { Kind: TypeViewKind.Reference, Base.Name: "cli::context" } }]) throw new PluginError(d.Place, $"'{d.Name}' must take a cli::context&");
            if (a.Arguments.Count == 0) o.Warning(a.Place, $"'{d.Name}' has no help");
            o.Add($"{{\"{(a.Arguments.Count > 1 ? a.Arguments[1].String : d.Name)}\",", 0);
            o.String(a.Arguments.Count > 0 ? a.Arguments[0].String : "", 0);
            o.Add($", &{d.Qualified}, {(a.Arguments.Count > 2 ? a.Arguments[2].Int : 0)}}},", 0);
        }
    }
}
