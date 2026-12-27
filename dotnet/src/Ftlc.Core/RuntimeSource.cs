using Ftlc.Front;
using Ftlc.Support;

namespace Ftlc;

/// <summary>The embedded runtime as tokens. Preprocessed once per process; every compilation starts from copies of the
/// interner and source map that they refer to.</summary>
public sealed class RuntimeSource
{
    private static readonly Lazy<RuntimeSource> Lazy = new(() => new RuntimeSource());
    public static RuntimeSource Instance => Lazy.Value;

    public Interner Names { get; }
    public SourceMap Map { get; }
    public TokenStore Tokens { get; }
    internal RuntimeIndex? Index { get; }

    internal sealed class Embedded : IFileProvider
    {
        public byte[]? Read(string path) => null;
    }

    /// <summary>The runtime's mark, in a member's declaration, for a packed struct.</summary>
    internal const string Packed = "__ftl_packed=__attribute__((__ftl_pack_struct__))";

    private RuntimeSource()
    {
        if (Prepared.Open("runtime") is { } image)
        {
            Names = new Interner(image);
            Map = new SourceMap(image, Text);
            Tokens = image.Tokens();
            var functions = new LibSpace(image);
            Index = new RuntimeIndex(functions, image.Raw<int>());
            return;
        }
        Names = new Interner();
        Map = new SourceMap();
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
        Tokens = new TokenStore(pp.Run([.. files]));
    }

    internal void Save(ImageWriter w)
    {
        Names.Save(w);
        Map.Save(w);
        w.Tokens(Tokens.All);
        RuntimeIndex index = new Parser(new Interner(Names), new SourceMap(Map), new Program()).IndexRuntime(Tokens.All);
        index.Functions.Save(w);
        w.Raw<int>(index.Others);
    }

    /// <summary>The text of a file that the source map names.</summary>
    internal static byte[] Text(string path) => Resource.Bytes(path.StartsWith("<library>/port/", StringComparison.Ordinal) ? "cxx/" + path[15..]
        : path.StartsWith("<library>/", StringComparison.Ordinal) ? "prelude/" + path[10..] : path[10..]);

    private SourceFile File(string name) => Map.Add("<runtime>/" + name, Resource.Bytes(name));
}
