using System.Security.Cryptography;
using Ftlc.Front;
using Ftlc.Support;

namespace Ftlc.Cli;

/// <summary>Headers from disk, each read once. It remembers what was asked for: an object file and the cache need that.</summary>
public sealed class SourceFiles : IFileProvider
{
    private readonly Dictionary<string, byte[]?> _files = [];
    private readonly List<string> _order = [];

    /// <summary>What was asked for, in order; null for what is not there.</summary>
    public IEnumerable<(string Path, byte[]? Text)> Asked => _order.Select(p => (p, _files[p]));

    public byte[]? Read(string path)
    {
        if (_files.TryGetValue(path, out byte[]? b)) return b;
        try { b = Glob.Read(path) ?? (File.Exists(path) ? File.ReadAllBytes(path) : null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { b = null; }
        _files[path] = b;
        _order.Add(path);
        return b;
    }
}

/// <summary>The files that an object file holds.</summary>
public sealed class StoredFiles(Dictionary<string, byte[]> files) : IFileProvider
{
    public byte[]? Read(string path) => files.GetValueOrDefault(path);
}

public static class Digest
{
    public static string Of(ReadOnlySpan<byte> b)
    {
        Span<byte> h = stackalloc byte[32];
        SHA256.HashData(b, h);
        return Convert.ToHexStringLower(h[..16]);
    }
}
