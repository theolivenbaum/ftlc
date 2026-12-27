using System.Text;

namespace Ftlc.Backend;

/// <summary>Expands .macro, .rept, .irp, .set and .if in an assembly text; lines keep their numbers.</summary>
internal sealed class AsmMacros
{
    private sealed class Macro
    {
        public readonly List<string> Params = [], Defaults = [];
        public List<string> Body = [];
        public bool VarArg;
    }

    private const int MaxRepeated = 1 << 22;
    private readonly Dictionary<string, Macro> _macros = [];
    private readonly Dictionary<string, string> _values;
    private readonly HashSet<string> _labels = [];
    private readonly List<int> _conds = [];         // 1: taken, 0: not yet, 2: no more
    private readonly StringBuilder _line = new();
    private int _depth, _calls, _repeated;
    private string _name = "", _param = "";
    private List<string> _body = [], _list = [];
    private long _count;                            // of a .rept; -1: an .irp

    private AsmMacros(Dictionary<string, string> values) => _values = values;

    private static AsmError Fail(string s) => new(s, true);

    /// <summary>The expanded text; <paramref name="values"/> gets what .set defined.</summary>
    public static string Expand(string text, Dictionary<string, string> values)
    {
        var g = new AsmMacros(values);
        var o = new StringBuilder();
        bool first = true;
        foreach (string l in text.Split('\n'))
        {
            if (!first) o.Append('\n');
            first = false;
            bool quote = false;
            for (int k = 0, from = 0; k <= l.Length; k++)
            {
                if (k == l.Length || (!quote && (l[k] == ';' || (l[k] == '#' && (k == 0 || l[k - 1] != '\'')))))
                {
                    g.Statement(l[from..k]);
                    from = k + 1;
                    if (k < l.Length && l[k] == '#') break;
                }
                else if (l[k] == '"' && (k == 0 || l[k - 1] != '\\')) quote = !quote;
                else if (l[k] == '\'' && !quote && k + 1 < l.Length) k += k + 2 < l.Length && l[k + 2] == '\'' ? 2 : 1;
            }
            o.Append(g._line);
            g._line.Clear();
        }
        if (g._depth > 0) throw Fail("a '.macro', '.rept' or '.irp' without its end");
        if (g._conds.Count > 0) throw Fail("an '.if' without '.endif'");
        // What was used before it was set.
        return g.Substitute(o.ToString());
    }

    private static bool WordChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '$';
    private bool Taking => _conds.TrueForAll(c => c == 1);

    private string Substitute(string s)
    {
        if (_values.Count == 0) return s;
        var r = new StringBuilder();
        for (int k = 0; k < s.Length;)
        {
            int e = k;
            if (s[k] == '"')
            {
                for (e++; e < s.Length && s[e] != '"'; e++) if (s[e] == '\\') e++;
                e = Math.Min(e + 1, s.Length);
            }
            else if (s[k] == '\'' && k + 1 < s.Length)
            {
                e = Math.Min(k + (s[k + 1] == '\\' && k + 2 < s.Length ? 3 : 2), s.Length);
                if (e < s.Length && s[e] == '\'') e++;
            }
            else
            {
                while (e < s.Length && WordChar(s[e]) && s[e] != '$') e++;
                if (e == k) e++;
                else if ((k == 0 || s[k - 1] != '%') && !char.IsAsciiDigit(s[k]) && _values.TryGetValue(s[k..e], out string? v)) { r.Append(v); k = e; continue; }
            }
            r.Append(s, k, e - k);
            k = e;
        }
        return r.ToString();
    }

    private long Value(string s, string directive) =>
        AsmExpr.Evaluate(Substitute(s), out long v) ? v : throw new AsmError($"'{s}' in '{directive}'");

    private static List<string> Arguments(string s) => s.Contains(',')
        ? [.. s.Split(',').Select(a => a.Trim())]
        : [.. s.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries)];

    private static int LabelEnd(string s)
    {
        int c = 0;
        while (c < s.Length && WordChar(s[c])) c++;
        return c > 0 && c < s.Length && s[c] == ':' ? c : -1;
    }

    private void Statement(string s)
    {
        s = s.Trim();
        int sp = s.AsSpan().IndexOfAny(' ', '\t');
        string d = sp < 0 ? s : s[..sp], arg = sp < 0 ? "" : s[sp..].Trim();
        if (_depth > 0)
        {
            bool m = _name.Length > 0;
            if (m ? d == ".macro" : d is ".rept" or ".irp") _depth++;
            if (d == (m ? ".endm" : ".endr") && --_depth == 0) EndBody();
            else _body.Add(s);
            return;
        }
        switch (d)
        {
            case ".if" or ".ifne" or ".ifeq" or ".ifdef" or ".ifndef" or ".ifb" or ".ifnb":
            {
                bool yes = d switch
                {
                    ".ifb" => arg.Length == 0,
                    ".ifnb" => arg.Length > 0,
                    ".ifdef" or ".ifndef" => (_values.ContainsKey(arg) || _macros.ContainsKey(arg) || _labels.Contains(arg)) == (d == ".ifdef"),
                    _ => Taking && Value(arg, d) != 0 == (d != ".ifeq"),
                };
                _conds.Add(!Taking ? 2 : yes ? 1 : 0);
                return;
            }
            case ".else" or ".elseif" or ".endif":
                if (_conds.Count == 0) throw Fail($"'{d}' without '.if'");
                if (d == ".endif") _conds.RemoveAt(_conds.Count - 1);
                else _conds[^1] = _conds[^1] == 0 ? d == ".else" || Value(arg, d) != 0 ? 1 : 0 : 2;
                return;
        }
        if (!Taking || s.Length == 0) return;
        int label = LabelEnd(s);
        if (label > 0)
        {
            _labels.Add(s[..label]);
            if (label + 1 < s.Length)
            {
                Put(s[..(label + 1)]);
                Statement(s[(label + 1)..]);
                return;
            }
        }
        switch (d)
        {
            case ".macro":
            {
                List<string> a = Arguments(arg);
                if (a.Count > 0 && a[0].AsSpan().IndexOfAny(' ', '\t') is > 0 and var k) { a.Insert(1, a[0][k..].Trim()); a[0] = a[0][..k]; }
                if (a.Count == 0) throw Fail("'.macro' without a name");
                var m = new Macro();
                if (!_macros.TryAdd(a[0], m)) throw Fail($"macro '{a[0]}' is already defined");
                (_name, _depth, _body) = (a[0], 1, []);
                foreach (string p in a.Skip(1))
                {
                    m.Params.Add(p[..(p.AsSpan().IndexOfAny('=', ':') is >= 0 and var e ? e : p.Length)]);
                    m.Defaults.Add(p.IndexOf('=') is >= 0 and var q ? p[(q + 1)..] : "");
                    m.VarArg = p.EndsWith(":vararg");
                }
                return;
            }
            case ".purgem":
                if (!_macros.Remove(arg)) throw Fail($"'.purgem' of no macro '{arg}'");
                return;
            case ".rept" or ".irp":
                (_depth, _body, _name, _list, _count) = (1, [], "", [], -1);
                if (d == ".rept") { _count = Value(arg, d); if (_count < 0) throw Fail("'.rept' with a negative count"); return; }
                _list = Arguments(arg);
                _param = _list.Count > 0 ? _list[0] : "";
                if (_list.Count > 0) _list.RemoveAt(0);
                return;
        }
        bool assign = arg.StartsWith('=') && !arg.StartsWith("==");
        if (assign || d is ".set" or ".equ" or ".equiv")
        {
            int comma = arg.IndexOf(',');
            string to = assign ? d : comma < 0 ? arg : arg[..comma].Trim(), v = Substitute(assign ? arg[1..].Trim() : comma < 0 ? "" : arg[(comma + 1)..].Trim());
            if (HereAt(v) is >= 0 and var dot)
            {
                // '.' is here, not where the name is used.
                string here = ".Lftl_set" + _dots++;
                Put(here + ":");
                v = v[..dot] + here + v[(dot + 1)..];
            }
            _values[to] = AsmExpr.Evaluate(v, out long n) ? n.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : v.AsSpan().IndexOfAny("+-*/") >= 0 ? $"({v})" : v;
            return;
        }
        if (_macros.TryGetValue(d, out Macro? mac))
        {
            if (++_calls > 100000) throw Fail($"macro '{d}' expands without end");
            List<string> a = Arguments(arg);
            var with = new Dictionary<string, string> { ["@"] = (_calls - 1).ToString(System.Globalization.CultureInfo.InvariantCulture), ["()"] = "" };
            for (int k = 0; k < mac.Params.Count; k++) with[mac.Params[k]] = k < a.Count && a[k].Length > 0 ? a[k] : mac.Defaults[k];
            for (int k = mac.Params.Count; mac.VarArg && k > 0 && k < a.Count; k++) with[mac.Params[^1]] += ", " + a[k];
            foreach (string l in mac.Body) Statement(WithArguments(l, with));
            return;
        }
        Put(Substitute(s));
    }

    private int _dots;

    private static int HereAt(string s)
    {
        for (int k = 0; k < s.Length; k++)
            if (s[k] == '.' && (k == 0 || !WordChar(s[k - 1])) && (k + 1 == s.Length || !WordChar(s[k + 1]))) return k;
        return -1;
    }

    private void Put(string s)
    {
        if (_line.Length > 0) _line.Append("; ");
        _line.Append(s);
    }

    private static string WithArguments(string l, Dictionary<string, string> with)
    {
        if (!l.Contains('\\')) return l;
        var r = new StringBuilder();
        for (int k = 0; k < l.Length; k++)
        {
            if (l[k] == '\\')
            {
                int e = k + 1;
                while (e < l.Length && (char.IsAsciiLetterOrDigit(l[e]) || l[e] == '_')) e++;
                if (e == k + 1) e = l.AsSpan(e).StartsWith("@") ? e + 1 : l.AsSpan(e).StartsWith("()") ? e + 2 : e;
                if (with.TryGetValue(l[(k + 1)..e], out string? v)) { r.Append(v); k = e - 1; continue; }
            }
            r.Append(l[k]);
        }
        return r.ToString();
    }

    private void EndBody()
    {
        List<string> body = _body, list = _list;
        string param = _param;
        if (_name.Length > 0)
        {
            _macros[_name].Body = body;
            _name = "";
            return;
        }
        long times = _count >= 0 ? _count : list.Count;
        bool rept = _count >= 0;
        for (long k = 0; k < times; k++)
        {
            if ((_repeated += body.Count + 1) > MaxRepeated) throw Fail("a repetition that is too long");
            foreach (string l in body) Statement(rept ? l : WithArguments(l, new() { [param] = list[(int)k] }));
        }
    }
}
