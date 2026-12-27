namespace Ftlc.Support;

/// <summary>Path patterns of <c>__load</c>: * and ? within a name, ** for any directories. A file provider is asked for the list as for
/// a file named <see cref="Prefix"/> + pattern, so that objects and the cache treat it as one.</summary>
public static class Glob
{
    public const string Prefix = "glob:";

    /// <summary>The contents of such a file: the paths in order, by line. Null for another file.</summary>
    public static byte[]? Read(string path) => path.StartsWith(Prefix, StringComparison.Ordinal)
        ? System.Text.Encoding.UTF8.GetBytes(string.Join('\n', Files(path[Prefix.Length..]))) : null;

    private static SortedSet<string> Files(string pattern)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        Walk(pattern.StartsWith('/') ? "/" : "", pattern.Split('/', StringSplitOptions.RemoveEmptyEntries), found);
        return found;
    }

    private static void Walk(string dir, ReadOnlySpan<string> parts, SortedSet<string> found)
    {
        if (parts.IsEmpty) return;
        string part = parts[0];
        bool last = parts.Length == 1, deep = part == "**";
        if (deep && last) return;
        if (deep) Walk(dir, parts[1..], found);
        else if (part.AsSpan().IndexOfAny('*', '?') < 0)
        {
            if (!last) Walk(dir + part + "/", parts[1..], found);
            else if (File.Exists(dir + part)) found.Add(dir + part);
            return;
        }
        var d = new DirectoryInfo(dir.Length == 0 ? "." : dir);
        if (!d.Exists) return;
        try
        {
            foreach (FileSystemInfo f in d.EnumerateFileSystemInfos())
            {
                bool isDir = f is DirectoryInfo;
                if (f.Name[0] == '.' && (deep || part[0] != '.')) continue;
                if (deep) { if (isDir && f.LinkTarget == null) Walk(dir + f.Name + "/", parts, found); }
                else if (!Matches(part, f.Name)) continue;
                else if (!last) { if (isDir) Walk(dir + f.Name + "/", parts[1..], found); }
                else if (!isDir && File.Exists(dir + f.Name)) found.Add(dir + f.Name);
            }
        }
        catch (UnauthorizedAccessException) { }
    }

    public static bool Matches(ReadOnlySpan<char> pattern, ReadOnlySpan<char> name)
    {
        int p = 0, n = 0, star = -1, mark = 0;
        while (n < name.Length)
        {
            if (p < pattern.Length && pattern[p] == '*') (star, mark, p) = (p, n, p + 1);
            else if (p < pattern.Length && pattern[p] == '?') { p++; n += char.IsHighSurrogate(name[n]) && n + 1 < name.Length ? 2 : 1; }
            else if (p < pattern.Length && pattern[p] == name[n]) (p, n) = (p + 1, n + 1);
            else if (star >= 0) (p, n) = (star + 1, ++mark);
            else return false;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }
}
