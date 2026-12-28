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

    public static string[] Lines(string name) =>
        System.Text.Encoding.UTF8.GetString(Bytes(name)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
}
