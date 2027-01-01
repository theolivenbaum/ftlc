using System.Collections.Frozen;
using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>The built-in macros of the current target: those of x64-linux with the changes that <c>targets.txt</c> lists. A
/// section applies when each of its tags does: a target's name, architecture or system, <c>x87</c>, or <c>!</c> and one of
/// these. <c>-A B</c> removes macros; any other line defines one. <c>headers</c> marks what an include brings.</summary>
public static class TargetMacros
{
    public static string[] Predefined { get; } = Apply(Resource.Lines("hdr/predefined"), false);
    /// <summary>Every macro of the C standard headers, defined by the first <c>#include</c> of one.</summary>
    public static string[] Headers { get; } = Apply([.. Resource.Lines("hdr/ints"), .. Resource.Lines("hdr/macros")], true);

    /// <summary>Those that are a number: the text by name.</summary>
    public static FrozenDictionary<string, string> Values { get; } = Headers.Where(l => l.IndexOfAny(['(', ' ']) is > 0 and var k && l[k] == ' ').DistinctBy(l => l[..l.IndexOf(' ')]).ToFrozenDictionary(l => l[..l.IndexOf(' ')], l => l[(l.IndexOf(' ') + 1)..]);

    private static string[] Apply(string[] lines, bool headers)
    {
        Target t = Target.Current;
        if (t == Target.X64Linux) return lines;
        bool Is(string tag) => tag == t.Name || tag == "x87" && t.X87 || tag.Equals(t.Arch.ToString(), StringComparison.OrdinalIgnoreCase)
            || tag.Equals(t.Os.ToString(), StringComparison.OrdinalIgnoreCase);
        var gone = new HashSet<string>();
        var added = new Dictionary<string, string>();
        bool on = false;
        foreach (string l in Resource.Lines("hdr/targets"))
        {
            if (l[0] == '[')
            {
                string[] tags = l.Trim('[', ']').Split(' ');
                on = tags.Contains("headers") == headers && Array.TrueForAll(tags, x => x == "headers" || (x[0] == '!' ? !Is(x[1..]) : Is(x)));
            }
            else if (on && l[0] == '-') foreach (string n in l[1..].Split(' ')) { gone.Add(n); added.Remove(n); }
            else if (on) added[l.Split(' ', 2)[0]] = l;
        }
        return [.. lines.Where(l => l.Split(' ', 2)[0] is var n && !gone.Contains(n) && !added.ContainsKey(n)), .. added.Values];
    }
}
