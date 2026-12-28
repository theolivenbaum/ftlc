using System.Text;

namespace Ftlc.Plugins;

/// <summary>An addition to the language, built into the compiler: see dotnet/PLUGINS.md. A plugin's functions may run on several
/// threads at once, and report what is wrong by throwing a <see cref="PluginError"/>.</summary>
public abstract class Plugin
{
    private static Plugin[] _all = [];
    public static IReadOnlyList<Plugin> All => _all;

    public abstract string Name { get; }
    /// <summary>The extensions, with their dot, of the files that <see cref="Load"/> reads for <c>__load</c>.</summary>
    public virtual IReadOnlyList<string> Loaders => [];

    /// <summary>The file as a tree of values, which the compiler fits to the type of the variable.</summary>
    public virtual Node Load(PluginFile f) => throw new NotSupportedException();
    /// <summary>For a format without a structure of its own: changes the tree to what the type asks for.</summary>
    public virtual Node Shape(PluginFile f, Node doc, TypeShape type, TypeShape? element) => doc;

    /// <summary>The tree whose kinds of values are the types for <c>auto x = __load(...)</c> in C++, if it is not the file's own.</summary>
    public virtual Node Typed(PluginFile f, Node doc) => doc;

    /// <summary>The names in front of a backtick for which <see cref="Literal(LiteralText, Code)"/> writes the code.</summary>
    public virtual IReadOnlyList<string> Literals => [];
    public virtual HoleStyle Holes => HoleStyle.Dollar;
    /// <summary>Whether a hole may have nothing in it.</summary>
    public virtual bool EmptyHoles => false;
    /// <summary>The expression that a tagged literal stands for.</summary>
    public virtual void Literal(LiteralText text, Code o) => throw new NotSupportedException();

    /// <summary>The extensions, with their dot, of the files that <see cref="Provide"/> reads for <c>__import</c>.</summary>
    public virtual IReadOnlyList<string> Providers => [];
    /// <summary>The declarations that a file stands for.</summary>
    public virtual void Provide(PluginFile f, Code o) => throw new NotSupportedException();

    /// <summary>The attributes <c>[[name::attribute]]</c> whose declarations <c>__collect(name::attribute)</c> lists, each with
    /// the C++ type of an entry, which <see cref="Support"/> declares.</summary>
    public virtual IReadOnlyList<(string Attribute, string Entry)> Collects => [];
    /// <summary>The entries, as the initializers of a constexpr array: once for the program, after all its files were read.</summary>
    public virtual void Collect(ProgramView program, string attribute, Code o) => throw new NotSupportedException();
    internal static string Table(string plugin, string attribute) => $"__ftl_collect_{plugin}_{attribute}";
    /// <summary>Whether a plugin has them at all.</summary>
    internal static bool AnyCollects { get; private set; }

    /// <summary>C++ in front of every source file that uses the plugin, and the headers which that and the plugin's code need.</summary>
    public virtual string Support => "";
    public virtual IReadOnlyList<string> SupportHeaders => [];

    /// <summary>The TextMate scope and the language of VS Code that the literals are in, for --emit-vscode.</summary>
    public virtual string Grammar => "";
    public virtual string Language => "";

    /// <summary>The plugins of this compiler: before it compiles anything.</summary>
    public static void Use(params Plugin[] plugins)
    {
        var names = new HashSet<string>();
        var loaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var providers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var literals = new Dictionary<string, string>();
        foreach (Plugin p in plugins)
        {
            if (p.Name is "std" or "ftlc") throw new ArgumentException($"plugin name '{p.Name}' is reserved");
            if (!names.Add(p.Name)) throw new ArgumentException($"plugin '{p.Name}' is registered twice");
            foreach (string e in p.Loaders)
                if (!loaders.TryAdd(e, p.Name)) throw new ArgumentException($"plugins '{loaders[e]}' and '{p.Name}' both load '{e}'");
            foreach (string e in p.Providers)
                if (!providers.TryAdd(e, p.Name)) throw new ArgumentException($"plugins '{providers[e]}' and '{p.Name}' both provide '{e}'");
            foreach (string t in p.Literals)
            {
                if (t.Length == 0) throw new ArgumentException($"plugin '{p.Name}' claims the untagged literal kind (template strings are the language's)");
                if (!literals.TryAdd(t, p.Name)) throw new ArgumentException($"plugins '{literals[t]}' and '{p.Name}' both provide the literal kind '{t}'");
            }
        }
        AnyCollects = Array.Exists(plugins, p => p.Collects.Count > 0);
        _all = [.. plugins.OrderBy(p => p.Name, StringComparer.Ordinal)];
    }

    /// <summary>--plugins: a line for each.</summary>
    public static string List() => string.Concat(_all.Select(p => $"{p.Name,-8}{string.Concat(p.Literals.Select(t => " literal " + t))}{string.Concat(p.Loaders.Select(e => " loader " + e))}{string.Concat(p.Providers.Select(e => " provider " + e))}{string.Concat(p.Collects.Select(c => " collector " + c.Attribute))}\n"));

    internal static Plugin? Literal(ReadOnlySpan<byte> tag)
    {
        foreach (Plugin p in _all)
            foreach (string t in p.Literals) if (tag.Length == t.Length && Ascii.Equals(tag, t)) return p;
        return null;
    }

    internal static Plugin? Provider(string path)
    {
        string ext = Path.GetExtension(path);
        return Array.Find(_all, p => p.Providers.Contains(ext, StringComparer.OrdinalIgnoreCase));
    }

    internal static Plugin? Loader(string path)
    {
        string ext = Path.GetExtension(path);
        return Array.Find(_all, p => p.Loaders.Contains(ext, StringComparer.OrdinalIgnoreCase));
    }
}

/// <summary>What a plugin reads. With <paramref name="Lax"/> (<c>__load_lax</c>) what is missing or not known is no error.</summary>
public sealed record PluginFile(string Path, byte[] Bytes, bool Lax);

/// <summary>An error at a byte of the file; at <see cref="AtCall"/>: at the <c>__load</c>.</summary>
public class PluginError(int at, string text, int length = 0) : Exception(text)
{
    public const int AtCall = -1;
    /// <summary>An error at a declaration or an attribute of the program.</summary>
    public PluginError(SourcePlace place, string text) : this(AtCall, text) => Place = place;
    public SourcePlace? Place { get; }
    public int At => at;
    public int Length => length;
    /// <summary>Where it is in the loaded variable, if the plugin knows: an element, a field, the label of a column.</summary>
    public int Index { get; init; } = -1;
    public string? Field { get; init; }
    public string? Label { get; init; }
}

public enum NodeKind : byte
{
    Null, Bool, Int, UInt, Float, Str,
    /// <summary>Text without a type, as a CSV cell: the variable's type says how to read it.</summary>
    Raw,
    Arr, Obj,
}

/// <summary>A value of a data file.</summary>
public class Node(NodeKind kind, int pos, int len = 0)
{
    public NodeKind Kind => kind;
    /// <summary>Where it is in the file, in bytes.</summary>
    public int Pos { get; set; } = pos;
    public int Len { get; set; } = len;
    /// <summary>Of a Bool (0, 1), Int or UInt.</summary>
    public ulong Bits { get; init; }
    /// <summary>Of a Str or Raw; of a Float its digits.</summary>
    public ReadOnlyMemory<byte> Text { get; init; }
    /// <summary>Where a string is not UTF-8; -1: it is.</summary>
    public int Bad { get; init; } = -1;
    /// <summary>In an Obj: the member's name, and where that is.</summary>
    public ReadOnlyMemory<byte> Key { get; set; }
    public int KeyPos { get; set; }
    public List<Node> Items { get; init; } = [];
    /// <summary>For auto, of an Arr that may be empty: what an item would be like.</summary>
    public Node? Item { get; init; }
    /// <summary>Of a cell: the name of its column, for messages.</summary>
    public string? Label { get; set; }
    /// <summary>An error of the file that counts only if this value is used: before its items are, or after.</summary>
    public PluginError? Before { get; set; }
    public PluginError? After { get; set; }
    /// <summary>The message for a field that this object does not have; <c>{field}</c> stands for its name.</summary>
    public string? Missing { get; set; }
    /// <summary>How a value like this is called in messages, when it cannot fill a type.</summary>
    public string Noun { get; init; } = "an untyped value";
}

public enum ShapeKind : byte { Other, String, CharArray, Array, Record }

/// <summary>What a plugin gets to know of a type.</summary>
public sealed record TypeShape(ShapeKind Kind, string Shown, long Count, IReadOnlyList<string> Fields)
{
    /// <summary>The field that a key means: of its name, or of the name that it becomes as an identifier. -1: none; -2: the key has no letters.</summary>
    public int Field(ReadOnlySpan<byte> key) => Names.Bind(Fields, Encoding.UTF8.GetString(key));
}

/// <summary>Keys as identifiers of C (src/plugin/load.cpp).</summary>
public static class Names
{
    private static readonly HashSet<string> Keywords = [.. """
        _Alignas _Alignof _Atomic _BitInt _Bool _Complex _Decimal128 _Decimal32 _Decimal64 _Generic _Imaginary _Noreturn _Static_assert _Thread_local
        alignas alignof and and_eq asm auto bitand bitor bool break case catch char char16_t char32_t char8_t class co_await co_return co_yield compl
        concept const const_cast consteval constexpr constinit continue decltype default delete do double dynamic_cast else enum explicit export extern
        false float for friend goto if inline int long mutable namespace new noexcept not not_eq nullptr operator or or_eq private protected public
        register reinterpret_cast requires restrict return short signed sizeof static static_assert static_cast struct switch template this thread_local
        throw true try typedef typeid typename typeof typeof_unqual union unsigned using virtual void volatile wchar_t while xor xor_eq
        """.Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>Of C or C++.</summary>
    public static bool IsKeyword(string name) => Keywords.Contains(name);

    /// <summary>In lower case, with _ for what an identifier cannot have; "" if nothing is left.</summary>
    public static string Project(string name)
    {
        var r = new StringBuilder();
        bool gap = false;
        foreach (char ch in name)
        {
            char c = char.IsAsciiLetterUpper(ch) ? (char)(ch | 0x20) : ch;
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_')) { gap = true; continue; }
            if (gap && r.Length > 0) r.Append('_');
            gap = false;
            r.Append(c);
        }
        string s = r.ToString().Trim('_');
        if (s.Length == 0) return s;
        if (char.IsAsciiDigit(s[0])) s = "_" + s;
        return Keywords.Contains(s) ? s + "_" : s;
    }

    /// <summary>The name of the field that a key makes in a type that is inferred.</summary>
    public static string Field(string key) =>
        key.Length > 0 && !char.IsAsciiDigit(key[0]) && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') && !Keywords.Contains(key) ? key : Project(key);

    internal static int Bind(IReadOnlyList<string> fields, string key)
    {
        for (int k = 0; k < fields.Count; k++) if (fields[k].Length > 0 && fields[k] == key) return k;
        string p = Project(key);
        if (p.Length == 0) return -2;
        for (int k = 0; k < fields.Count; k++) if (fields[k] == p) return k;
        return -1;
    }
}
