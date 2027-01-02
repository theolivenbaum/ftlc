using Ftlc.Support;

namespace Ftlc.Front;

public sealed partial class Preprocessor
{
    /// <summary>The macros of single headers: "[name name]", then a macro on each line.</summary>
    private static readonly Lazy<Dictionary<string, string[]>> OwnLines = new(() =>
    {
        var all = new Dictionary<string, List<string>>();
        List<List<string>> to = [];
        foreach (string l in Resource.Lines("hdr/own"))
        {
            if (l[0] != '[') { foreach (List<string> t in to) t.Add(l); continue; }
            to.Clear();
            string[] headers = l[1..^1].Split(' ');
            if (headers[0] == "@macos" && Target.Current.Os != Os.MacOS) continue;
            foreach (string h in headers)
            {
                if (!all.TryGetValue(h, out List<string>? list)) all.Add(h, list = []);
                to.Add(list);
            }
        }
        return all.ToDictionary(h => h.Key, h => h.Value.ToArray());
    });

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> SmallLines = new();

    /// <summary>The headers of programs without a C library define what the standard says and nothing else: such programs have
    /// their own EOF or EINVAL. Any other header brings the macros of all.</summary>
    private bool SmallHeader(string header)
    {
        Func<string, bool>? own = header switch
        {
            "stdarg.h" => n => n.StartsWith("va_"),
            "stddef.h" => n => n is "NULL" or "offsetof",
            "string.h" => n => n == "NULL",
            "assert.h" => n => n == "assert",
            "stdbool.h" => n => n == "__bool_true_false_are_defined",
            "limits.h" => n => (n.EndsWith("_MIN") || n.EndsWith("_MAX") || n.EndsWith("_WIDTH") || n.EndsWith("_BIT"))
                && !StdintName(n) && !FloatName(n) && n[0] != '_' && n is not ("FILENAME_MAX" or "RAND_MAX" or "FOPEN_MAX" or "TMP_MAX" or "MQ_PRIO_MAX" or "RLIM_SAVED_MAX"),
            "stdint.h" => StdintName,
            "float.h" => FloatName,
            "iso646.h" or "stdalign.h" or "stdnoreturn.h" => _ => false,
            _ => null,
        };
        if (own == null || _headerMacros) return false;
        if (header == "limits.h" && !Target.Current.CharSigned) DefineAll(["CHAR_MIN 0", "CHAR_MAX 255"], keep: true);
        DefineAll(SmallLines.GetOrAdd(header, static (_, own) => [.. TargetMacros.Headers.Where(l => own(l[..Math.Max(1, l.AsSpan().IndexOfAny(" ("))]))], own), keep: true);
        return true;

        static bool FloatName(string n) => n.StartsWith("FLT") || n.StartsWith("DBL_") || n.StartsWith("LDBL_") || n is "DECIMAL_DIG" or "INFINITY" or "NAN";
        static bool StdintName(string n) => n.StartsWith("PTRDIFF_") || n.StartsWith("SIG_ATOMIC_") || n.StartsWith("SIZE_") || n.StartsWith("WCHAR_") || n.StartsWith("WINT_")
            || (n.StartsWith("INT") || n.StartsWith("UINT")) && n is not ("INT_MAX" or "INT_MIN" or "INT_WIDTH" or "UINT_MAX" or "UINT_WIDTH");
    }

    /// <summary>What must stay an ordinary name unless this very header is included.</summary>
    internal void OwnMacros(string header)
    {
        if (header is "complex.h" or "tgmath.h") DefineAll(Resource.Lines("hdr/complex"), keep: true);
        // Before C23 made keywords of them: true is an int.
        if (header == "stdbool.h" && StdC < 202311) DefineAll(["bool _Bool", "true 1", "false 0"], keep: true);
        if (header == "tgmath.h") DefineAll(Resource.Lines("hdr/tgmath"));
        if (OwnLines.Value.TryGetValue(header, out string[]? own)) DefineAll(own, keep: true);
    }
}
