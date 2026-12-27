using Ftlc.Front;
using Ftlc.Support;

namespace Ftlc;

/// <summary>The embedded runtime as tokens. Preprocessed once per process; every compilation starts from copies of the
/// interner and source map that they refer to.</summary>
public sealed class RuntimeSource
{
    private static readonly Lazy<RuntimeSource> Lazy = new(() => new RuntimeSource());
    public static RuntimeSource Instance => Lazy.Value;

    public Interner Names { get; } = new();
    public SourceMap Map { get; } = new();
    public Token[] Tokens { get; }

    internal sealed class Embedded : IFileProvider
    {
        public byte[]? Read(string path) => null;
    }

    /// <summary>The runtime's mark, in a member's declaration, for a packed struct.</summary>
    internal const string Packed = "__ftl_packed=__attribute__((__ftl_pack_struct__))";

    private RuntimeSource()
    {
        Keywords.Register(Names);
        var pp = new Preprocessor(Names, Map, new Embedded(), []);
        pp.DefineHeaderMacros(generic: false);
        pp.Define(Packed);
        var files = new List<SourceFile> { File(Target.Current.SysHeader) };
        foreach (string f in Resource.Lines("rt/order.txt"))
            if (f.Trim() is { Length: > 0 } n && !n.StartsWith('#')) files.Add(File("rt/" + n));
        files.Add(File("port/port.c"));
        files.Add(File("port/signal.c"));
        foreach (string f in Target.Current.RuntimeFiles) files.Add(File(f));
        Tokens = pp.Run([.. files]);
    }

    private SourceFile File(string name) => Map.Add("<runtime>/" + name, Resource.Bytes(name));
}
