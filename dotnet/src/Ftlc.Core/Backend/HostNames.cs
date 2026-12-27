using Ftlc.Front;

namespace Ftlc.Backend;

/// <summary>The names that import_module, import_name and export_name give a function outside of the program: in the host of a
/// WebAssembly module, in a DLL or for GetProcAddress on Windows, in a library or for dlsym on macOS.</summary>
public sealed record HostNames(string? Module = null, string? Name = null, string? Export = null)
{
    public HostNames With(HostNames o) => new(o.Module ?? Module, o.Name ?? Name, o.Export ?? Export);

    /// <summary>Linux has none, so there the attributes mean nothing.</summary>
    public static bool Exist => Target.Current.Os != Os.Linux;

    /// <summary>The library and the name of an import; the library "env" when only its name is given.</summary>
    public static (string Module, string Name)? Import(Func f) =>
        f is { HasBody: false, OuterNames: { } h } && (h.Module ?? h.Name) != null ? (h.Module ?? "env", h.Name ?? f.LinkName) : null;

    /// <summary>What an imported or exported function may look like; null: as it does.</summary>
    public static string? Fault(Func f)
    {
        bool Number(CType t) => !t.IsMemory && t.Size <= 8 && !t.IsHalf;
        CType[] p = f.Ty.Params;
        if (f.HasBody && f.Ty.Variadic || f.Ty.Base!.Kind != TypeKind.Void && !Number(f.Ty.Base) || !Array.TrueForAll(p, Number))
            return $"'{f.Name}' is imported or exported: its parameters and result must be numbers or pointers";
        if (Target.Current.Arch == Arch.Wasm) return null;
        bool a64 = Target.Current.Arch == Arch.A64;
        if (Array.Exists(p, t => t is { Kind: TypeKind.Ptr, Base.Kind: TypeKind.Func }))
            return $"'{f.Name}' is named to the host: a function pointer of FTLC's is no address the host can call: declare the parameter void* and pass the address the system finds for a function with export_name ({(a64 ? "dlsym" : "GetProcAddress")})";
        int ints = 8, floats = 8;
        if (a64) foreach (CType t in p) if ((t.IsFloat ? --floats : --ints) < 0 && t.Size < 8) return $"'{f.Name}' is named to the host: a parameter passed on the stack must have 8 bytes";
        return null;
    }
}
