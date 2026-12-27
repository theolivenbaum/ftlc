namespace Ftlc.Plugins;

public enum DeclKind : byte { Class, Enum, Function, Variable }

public enum ValueKind : byte { Int, Float, Bool, String }

/// <summary>An argument of an attribute, computed.</summary>
public sealed record AttributeValue(ValueKind Kind, long Int, double Float, string String, SourcePlace Place)
{
    public bool Bool => Int != 0;
}

/// <summary><c>[[plugin::name(arguments)]]</c>.</summary>
public sealed record PluginAttribute(string Plugin, string Name, IReadOnlyList<AttributeValue> Arguments, SourcePlace Place);

public enum TypeViewKind : byte { Void, Bool, Char, Int, Float, Enum, Pointer, Reference, Array, Function, Class, Nullptr, Other }

/// <summary>A type of the program. <paramref name="Name"/> is C++ that names it at namespace scope.</summary>
public sealed record TypeView(TypeViewKind Kind, string Name, long Size, long Align)
{
    public bool IsConst { get; init; }
    public bool IsUnsigned { get; init; }
    /// <summary>Of a pointer, reference or array: to what; of a function: its result; of an enumeration: the type under it.</summary>
    public TypeView? Base { get; init; }
    public long Count { get; init; } = -1;
}

public sealed record ParameterView(string Name, TypeView Type);
public sealed record FieldView(string Name, TypeView Type, long Offset, int BitWidth, IReadOnlyList<PluginAttribute> Attributes);
public sealed record EnumeratorView(string Name, long Value);

/// <summary>A declaration of the program that has an attribute of a plugin.</summary>
public sealed class Decl
{
    public required DeclKind Kind { get; init; }
    public required string Name { get; init; }
    /// <summary>With its namespaces and classes, as code can name it.</summary>
    public required string Qualified { get; init; }
    public required SourcePlace Place { get; init; }
    public List<PluginAttribute> Attributes { get; } = [];
    /// <summary>Of a function: its result; else the type itself.</summary>
    public required TypeView Type { get; init; }
    public IReadOnlyList<ParameterView> Parameters { get; init; } = [];
    public IReadOnlyList<FieldView> Fields { get; init; } = [];
    public IReadOnlyList<TypeView> Bases { get; init; } = [];
    public IReadOnlyList<EnumeratorView> Enumerators { get; init; } = [];
    public bool IsMethod { get; init; }
    public bool IsStatic { get; init; }
    public bool IsConst { get; init; }
    public bool IsVirtual { get; init; }
    public bool IsConstexpr { get; init; }
    public bool IsNoexcept { get; init; }
    public bool HasBody { get; init; }

    public PluginAttribute? Attribute(string plugin, string name) => Attributes.Find(a => a.Plugin == plugin && a.Name == name);
}

/// <summary>What <see cref="Plugin.Collect"/> sees of the whole program: the marked declarations, by file and in their order.</summary>
public sealed class ProgramView
{
    public List<Decl> Decls { get; } = [];
    public IEnumerable<Decl> Marked(string plugin, string name) => Decls.Where(d => d.Attribute(plugin, name) != null);
}
