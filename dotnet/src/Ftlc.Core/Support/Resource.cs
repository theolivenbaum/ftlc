namespace Ftlc.Support;

/// <summary>The files built into the assembly: the target runtime and the header macros.</summary>
public static class Resource
{
    public static byte[] Bytes(string name)
    {
        using Stream s = typeof(Resource).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"no resource '{name}'");
        var b = new byte[s.Length];
        s.ReadExactly(b);
        return b;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> Read = new();

    /// <summary>The same array each time: it must not be changed.</summary>
    public static string[] Lines(string name) => Read.GetOrAdd(name, static name =>
        System.Text.Encoding.UTF8.GetString(Bytes(name)).Split('\n', StringSplitOptions.RemoveEmptyEntries));
}
