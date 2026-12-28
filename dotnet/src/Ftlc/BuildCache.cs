using System.Globalization;
using System.Text;

namespace Ftlc.Cli;

/// <summary>Results of compilations by what they depend on (src/driver/cache.cpp): m/KEY lists, for a command, the files each
/// result looked at and their digests; r/KEY holds what it wrote. A result is used when every such file is as it was.</summary>
public sealed class BuildCache
{
    private const string Magic = "ftlc-cs-cache 1";
    private const int MaxCandidates = 8;
    private readonly string _dir, _key;
    private readonly long _max;

    private BuildCache(string dir, long max, string key) => (_dir, _max, _key) = (dir, max, key);

    public static string? DirectoryFor(Func<string, string?> env)
    {
        if (env("FTLC_CACHE_DIR") is { Length: > 0 } d) return d;
        if (env("XDG_CACHE_HOME") is { Length: > 0 } x) return x + "/ftlc-cs";
        return env("HOME") is { Length: > 0 } h ? h + "/.cache/ftlc-cs" : null;
    }

    /// <summary>FTLC_CACHE_SIZE: bytes, or with k, m or g; 2 GiB when it is not given or wrong.</summary>
    public static long MaxBytes(string? s)
    {
        const long Default = 2L << 30;
        if (string.IsNullOrEmpty(s)) return Default;
        int shift = char.ToLowerInvariant(s[^1]) switch { 'k' => 10, 'm' => 20, 'g' => 30, _ => 0 };
        return long.TryParse(shift > 0 ? s[..^1] : s, NumberStyles.None, CultureInfo.InvariantCulture, out long v) && v > 0 ? v > long.MaxValue >> shift ? long.MaxValue : v << shift : Default;
    }

    /// <summary>The cache for a command; null when it is off or the command's result is not one to keep.</summary>
    public static BuildCache? For(CommandLine o, IReadOnlyList<string> args, bool color)
    {
        if (o.Cache != true || o.EmitIr || o.SyntaxOnly || o.Preprocess || o.Assembly || o.Time || o.TimeJson || o.Facts != null || o.Profile != IR.ProfileUse.None
            || o.Diagnostics.Fix != Support.FixMode.Off || o.Inputs.Exists(f => f.Path == "-") || DirectoryFor(Environment.GetEnvironmentVariable) is not { } dir) return null;
        if (o.CompileOnly && o.Inputs.Count(f => !CommandLine.IsObject(f.Path)) != 1) return null;
        string? exe = Environment.ProcessPath;
        if (exe == null) return null;
        // Compiled ahead of time it is one file; else the code is next to the program that starts it.
        string code = Path.Combine(AppContext.BaseDirectory, "ftlc.dll");
        var self = new FileInfo(File.Exists(code) ? code : exe);
        var core = new FileInfo(Path.Combine(AppContext.BaseDirectory, "Ftlc.Core.dll"));
        var k = new StringBuilder(Magic);
        void Add(string s) => k.Append('\0').Append(s.Length).Append(' ').Append(s);
        Add($"{self.FullName} {self.Length} {self.LastWriteTimeUtc.Ticks} {(core.Exists ? core.LastWriteTimeUtc.Ticks : 0)}");
        Add(Ftlc.Target.Current.Name);
        Add(Directory.GetCurrentDirectory());
        Add(color ? "color" : "plain");
        Add(Environment.GetEnvironmentVariable("SOURCE_DATE_EPOCH") ?? "");
        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            if (a.StartsWith("--cache", StringComparison.Ordinal)) continue;
            if (a == "-j") { i++; continue; }
            if (a.StartsWith("-j", StringComparison.Ordinal)) continue;
            Add(a);
            // Its words count, not its name.
            if (a.StartsWith('@') && File.Exists(a[1..])) Add(File.ReadAllText(a[1..]));
            if (a == "-march=native") Add(((ulong)o.Machine.Bits).ToString(CultureInfo.InvariantCulture));
        }
        return new BuildCache(dir, MaxBytes(Environment.GetEnvironmentVariable("FTLC_CACHE_SIZE")), Digest.Of(Encoding.UTF8.GetBytes(k.ToString())));
    }

    private string Entry(char kind, string key) => $"{_dir}/{kind}/{key[..2]}/{key[2..]}";

    private static string Observe(string path)
    {
        try { return Support.Glob.Read(path) is { } l ? Digest.Of(l) : File.Exists(path) ? Digest.Of(File.ReadAllBytes(path)) : "-"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "-"; }
    }

    private sealed record Candidate(string Result, List<(string Digest, string Path)> Files);

    private List<Candidate> Manifest()
    {
        var l = new List<Candidate>();
        string path = Entry('m', _key);
        if (!File.Exists(path)) return l;
        foreach (string line in File.ReadAllLines(path))
        {
            if (line.StartsWith("result ", StringComparison.Ordinal)) l.Add(new Candidate(line[7..], []));
            else if (l.Count > 0 && line.IndexOf(' ') is var sp and > 0) l[^1].Files.Add((line[..sp], line[(sp + 1)..]));
        }
        return l;
    }

    public Outcome? Lookup()
    {
        try
        {
            var now = new Dictionary<string, string>();
            foreach (Candidate c in Manifest())
            {
                if (!c.Files.TrueForAll(f => (now.TryGetValue(f.Path, out string? d) ? d : now[f.Path] = Observe(f.Path)) == f.Digest)) continue;
                string path = Entry('r', c.Result);
                if (!File.Exists(path) || Decode(File.ReadAllBytes(path), c.Result) is not { } r) continue;
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                Count('h');
                return r;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    public void Store(Outcome r)
    {
        try
        {
            Mark();
            byte[] b = Encode(r);
            string result = Digest.Of(b);
            Put(Entry('r', result), b);
            var files = r.Asked.Where(a => !a.Path.Contains('\n')).DistinctBy(a => a.Path).Select(a => (a.Text == null ? "-" : Digest.Of(a.Text), a.Path)).ToList();
            var m = new StringBuilder();
            foreach (Candidate c in (IEnumerable<Candidate>)[new Candidate(result, files), .. Manifest().Where(c => c.Result != result).Take(MaxCandidates - 1)])
            {
                m.Append("result ").Append(c.Result).Append('\n');
                foreach (var (d, p) in c.Files) m.Append(d).Append(' ').Append(p).Append('\n');
            }
            Put(Entry('m', _key), Encoding.UTF8.GetBytes(m.ToString()));
            Count('m');
            if ((result[0] & 7) == 0 || _max < 1 << 20) Evict();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }      // a cache that cannot be written is no error
    }

    private static byte[] Encode(Outcome r)
    {
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        w.Write(Magic);
        w.Write(r.Err.ToString());
        w.Write((int)r.Out.Length);
        w.Write(r.Out.ToArray());
        w.Write(r.Files.Count);
        foreach (var (p, b, x) in r.Files) { w.Write(p); w.Write(x); w.Write(b.Length); w.Write(b); }
        w.Flush();
        return m.ToArray();
    }

    private static Outcome? Decode(byte[] b, string digest)
    {
        if (Digest.Of(b) != digest) return null;
        using var i = new BinaryReader(new MemoryStream(b));
        if (i.ReadString() != Magic) return null;
        var r = new Outcome();
        r.Err.Append(i.ReadString());
        r.Out.Write(i.ReadBytes(i.ReadInt32()));
        for (int n = i.ReadInt32(); n > 0; n--)
        {
            string p = i.ReadString();
            bool x = i.ReadBoolean();
            r.Files.Add((p, i.ReadBytes(i.ReadInt32()), x));
        }
        return r;
    }

    private void Mark()
    {
        Directory.CreateDirectory(_dir);
        if (File.Exists(Tag(_dir)) || Directory.EnumerateFileSystemEntries(_dir).Any()) return;
        Put(Tag(_dir), "Signature: 8a477f597d28d172789f06886806bc55\n# A cache directory made by ftlc.\n"u8.ToArray());
    }

    private static string Tag(string dir) => dir + "/CACHEDIR.TAG";

    private static void Put(string path, byte[] b)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string t = $"{Path.GetDirectoryName(path)}/.{Environment.ProcessId}-{Path.GetFileName(path)}";
        File.WriteAllBytes(t, b);
        File.Move(t, path, true);
    }

    private void Count(char what)
    {
        try { File.AppendAllText(_dir + "/stats", what.ToString()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static List<FileInfo> Entries(string dir)
    {
        var l = new List<FileInfo>();
        foreach (string k in (string[])["m", "r"])
            if (Directory.Exists($"{dir}/{k}")) l.AddRange(new DirectoryInfo($"{dir}/{k}").EnumerateFiles("*", SearchOption.AllDirectories));
        return l;
    }

    /// <summary>Down to 80% of the limit, the longest unused first.</summary>
    private void Evict()
    {
        if (!File.Exists(Tag(_dir))) return;
        List<FileInfo> l = Entries(_dir);
        long total = l.Sum(f => f.Length);
        if (total <= _max) return;
        foreach (FileInfo f in l.OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.FullName, StringComparer.Ordinal))
        {
            if (total <= _max / 10 * 8) break;
            total -= f.Length;
            f.Delete();
        }
    }

    /// <summary>--cache=stats and --cache=clear.</summary>
    public static int Command(CommandLine o)
    {
        if (DirectoryFor(Environment.GetEnvironmentVariable) is not { } dir)
        {
            Console.Error.Write("ftlc: error: no cache directory: set FTLC_CACHE_DIR, XDG_CACHE_HOME or HOME\n");
            return 1;
        }
        if (o.CacheCommand == "clear")
        {
            if (Directory.Exists(dir) && !File.Exists(Tag(dir)))
            {
                Console.Error.Write($"ftlc: error: {dir} has no CACHEDIR.TAG: not a cache directory ftlc made; nothing removed\n");
                return 1;
            }
            foreach (string k in (string[])["m", "r", "run"]) if (Directory.Exists($"{dir}/{k}")) Directory.Delete($"{dir}/{k}", true);
            File.Delete(dir + "/stats");
            Console.Out.Write($"cache cleared: {dir}\n");
            return 0;
        }
        List<FileInfo> l = Directory.Exists(dir) ? Entries(dir) : [];
        string stats = File.Exists(dir + "/stats") ? File.ReadAllText(dir + "/stats") : "";
        static string Size(long b) => b < 1000000 ? FormattableString.Invariant($"{b / 1e3:F1} KB") : FormattableString.Invariant($"{b / 1e6:F1} MB");
        int hits = stats.Count(c => c == 'h'), looked = stats.Length, results = l.Count(f => f.FullName.StartsWith(Path.GetFullPath(dir) + "/r/", StringComparison.Ordinal));
        bool on = o.Cache ?? Environment.GetEnvironmentVariable("FTLC_CACHE") is "1" or "on";
        Console.Out.Write(FormattableString.Invariant($"""
            cache directory  {dir} ({(on ? "on" : "off: --cache=on or FTLC_CACHE=1")})
            results          {results} ({l.Count - results} distinct commands)
            size             {Size(l.Sum(f => f.Length))} of {Size(MaxBytes(Environment.GetEnvironmentVariable("FTLC_CACHE_SIZE")))}
            hits             {hits} of {looked} lookups ({(looked > 0 ? 100.0 * hits / looked : 0):F1}%)

            """));
        return 0;
    }
}
