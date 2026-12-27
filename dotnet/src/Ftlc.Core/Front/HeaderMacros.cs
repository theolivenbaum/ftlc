using Ftlc.Support;

namespace Ftlc.Front;

public sealed partial class Preprocessor
{
    /// <summary>The macros of single headers: "[name name]", then a macro on each line.</summary>
    private static readonly Lazy<Dictionary<string, List<string>>> OwnLines = new(() =>
    {
        var all = new Dictionary<string, List<string>>();
        List<List<string>> to = [];
        foreach (string l in Resource.Lines("hdr/own"))
        {
            if (l[0] != '[') { foreach (List<string> t in to) t.Add(l); continue; }
            to.Clear();
            foreach (string h in l[1..^1].Split(' '))
            {
                if (!all.TryGetValue(h, out List<string>? list)) all.Add(h, list = []);
                to.Add(list);
            }
        }
        return all;
    });

    /// <summary>What must stay an ordinary name unless this very header is included.</summary>
    private void OwnMacros(string header)
    {
        if (header is "complex.h" or "tgmath.h") DefineAll(Resource.Lines("hdr/complex"), keep: true);
        if (header == "tgmath.h") DefineAll(Resource.Lines("hdr/tgmath"));
        if (OwnLines.Value.TryGetValue(header, out List<string>? own)) DefineAll([.. own], keep: true);
    }
}
