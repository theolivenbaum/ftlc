namespace Ftlc.Front;

// What a debugger calls things of C++.
public sealed partial class Parser
{
    /// <summary>The name with its scope and the template's arguments: n::S::f&lt;int&gt;.</summary>
    public string DebugName(Func f)
    {
        if (f.X is not { } x || x.CLinkage || x.Scope == null || (f.Name == "main" && x.Cls == null)) return f.Name;
        string scope = x.Cls != null ? TypeText(x.Cls.Unq) + "::" : ScopeText(x.Scope);
        return Debuggable(scope + (x.Name < (int)Kw.CxxCount && !x.Dtor && !x.Conv ? f.Name : OwnName(f)) + (x.Tmpl != null && x.Args is { Length: > 0 } a && !x.Conv ? ArgsText(a) : ""));
    }

    /// <summary>As gdb can read it.</summary>
    private static string Debuggable(string s) => s.Replace("{anonymous}", "(anonymous namespace)").Replace("<lambda>", "__lambda").Replace("<unnamed struct>", "__unnamed");

    public static string DebugName(CType t) => Debuggable(TypeText(t));

    /// <summary>What a class's object holds besides its fields: its bases, but not the virtual ones, whose place varies.</summary>
    public static IEnumerable<(CType Ty, long Offset)> DebugBases(CType t) =>
        t.Struct?.X is { } x ? x.Bases.Where(b => !b.Virtual && !b.Dependent).Select(b => (b.Ty, b.Offset)) : [];
}
