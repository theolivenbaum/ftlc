using System.Text;
using Ftlc.Front;
using Ftlc.Support;

namespace Ftlc;

/// <summary>Functions and types that the original keeps in the prelude files of its C++ library, for the headers named in
/// their "//@section-c" lines. Only programs that include one of these headers parse them.</summary>
public sealed record HeaderPart(string[] Headers, string File, string Text)
{
    private static readonly Lazy<HeaderPart[]> All = new(() =>
        [.. In("prelude/posix.hpp"), .. Target.Current.Os == Os.MacOS ? In("prelude/apple.hpp") : []]);

    private static readonly Lazy<HashSet<string>> Named = new(() => [.. All.Value.SelectMany(p => p.Headers)]);

    private static IEnumerable<HeaderPart> In(string file)
    {
        const string mark = "//@section";
        foreach (string s in Encoding.UTF8.GetString(Resource.Bytes(file)).Split(mark).Skip(1))
            if (s.StartsWith("-c", StringComparison.Ordinal) && s.IndexOf('\n') is var e)
                yield return new HeaderPart(s[..e].Split(' ')[1..], file, s[e..]);
    }

    public static IEnumerable<HeaderPart> Of(IReadOnlySet<string> included) => included.Any(MayHave) ? All.Value.Where(p => p.Headers.Any(included.Contains)) : [];

    /// <summary>Most programs include none: they need not read the files.</summary>
    private static bool MayHave(string h) => h is not ("stdio.h" or "stdlib.h" or "string.h" or "math.h" or "stdint.h" or "stddef.h" or "stdbool.h" or "assert.h"
        or "errno.h" or "limits.h" or "ctype.h" or "stdarg.h" or "inttypes.h" or "time.h" or "signal.h" or "pthread.h" or "stdatomic.h") && Named.Value.Contains(h);

    public Token[] Tokens(Interner names, SourceMap map)
    {
        var pp = new Preprocessor(names, map, new RuntimeSource.Embedded(), []);
        pp.DefineHeaderMacros(generic: false);
        pp.Define(RuntimeSource.Packed);
        foreach (string h in Headers) pp.OwnMacros(h);
        string system = Target.Current.SysHeader;
        pp.Run([map.Add("<runtime>/" + system, Resource.Bytes(system))]);       // for its macros
        return pp.Run([map.Add("<runtime>/" + File, Encoding.UTF8.GetBytes(Text))]);
    }
}
