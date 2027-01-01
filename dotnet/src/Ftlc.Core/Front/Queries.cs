using System.Globalization;
using System.Runtime.InteropServices;

namespace Ftlc.Front;

// What a program can ask the preprocessor (__has_include, __has_attribute ...), and #embed.
public sealed partial class Preprocessor
{
    private static readonly HashSet<string> GnuAttributes =
    [
        "packed", "aligned", "always_inline", "noinline", "unused", "used", "cold", "hot", "pure", "const", "noreturn", "nonnull", "warn_unused_result",
        "deprecated", "visibility", "format", "malloc", "may_alias", "section", "weak", "constructor", "destructor", "cleanup", "fallthrough", "flatten",
        "returns_nonnull", "alloc_size", "vector_size", "mode", "alias", "alloc_align", "artificial", "assume_aligned", "externally_visible", "format_arg",
        "gnu_inline", "leaf", "no_instrument_function", "no_stack_protector", "noclone", "noipa", "nocommon", "nothrow", "sentinel", "target", "tls_model",
        "transparent_union", "ms_struct",
    ];

    private static readonly Dictionary<string, int> StandardAttributes = new()
    {
        ["nodiscard"] = 202003, ["maybe_unused"] = 202106, ["deprecated"] = 201904, ["fallthrough"] = 201910, ["noreturn"] = 202202, ["_Noreturn"] = 202202,
        ["unsequenced"] = 202207, ["reproducible"] = 202207,
    };

    private static readonly Dictionary<string, int> CxxAttributes = new()
    {
        ["nodiscard"] = 201907, ["maybe_unused"] = 201603, ["fallthrough"] = 201603, ["deprecated"] = 201309, ["noreturn"] = 200809, ["carries_dependency"] = 200809,
        ["likely"] = 201803, ["unlikely"] = 201803, ["no_unique_address"] = 201803, ["assume"] = 202207,
    };

    private static readonly HashSet<string> Features = ["c_alignas", "c_alignof", "c_atomic", "c_generic_selections", "c_static_assert", "c_thread_local"];

    private static readonly HashSet<string> CxxFeatures =
    [
        "cxx_access_control_sfinae", "cxx_alias_templates", "cxx_alignas", "cxx_alignof", "cxx_attributes", "cxx_auto_type", "cxx_binary_literals", "cxx_constexpr",
        "cxx_contextual_conversions", "cxx_decltype", "cxx_decltype_auto", "cxx_default_function_template_args", "cxx_defaulted_functions",
        "cxx_delegating_constructors", "cxx_deleted_functions", "cxx_exceptions", "cxx_explicit_conversions", "cxx_generalized_initializers", "cxx_generic_lambdas",
        "cxx_inheriting_constructors", "cxx_init_captures", "cxx_inline_namespaces", "cxx_lambdas", "cxx_local_type_template_args", "cxx_noexcept",
        "cxx_nonstatic_member_init", "cxx_nullptr", "cxx_override_control", "cxx_range_for", "cxx_raw_string_literals", "cxx_reference_qualified_functions",
        "cxx_relaxed_constexpr", "cxx_return_type_deduction", "cxx_rtti", "cxx_rvalue_references", "cxx_static_assert", "cxx_strong_enums", "cxx_thread_local",
        "cxx_trailing_return", "cxx_unicode_literals", "cxx_unrestricted_unions", "cxx_user_literals", "cxx_variable_templates", "cxx_variadic_templates",
        "cxx_aggregate_nsdmi",
    ];

    private static string Plain(string n) => n.Length > 4 && n.StartsWith("__") && n.EndsWith("__") ? n[2..^2] : n;

    private long Query(Special q, ReadOnlySpan<Token> a, int pos)
    {
        if (a.Length == 0) return 0;
        string name = a[^1].Kind == Tok.Ident ? _names.Name(a[^1].Sym) : "";
        switch (q)
        {
            case Special.HasInclude or Special.HasIncludeNext: return HasInclude(a, pos, q == Special.HasIncludeNext) ? 1 : 0;
            case Special.HasBuiltin: return Builtins.IsKnown(name) ? 1 : 0;
            case Special.HasFeature: return (Cxx ? CxxFeatures : Features).Contains(name) ? 1 : 0;
            case Special.HasAttribute: return GnuAttributes.Contains(Plain(name)) ? 1 : 0;
            case Special.HasStdAttribute when a.Length == 1 && Cxx: return CxxAttributes.GetValueOrDefault(Plain(name));
            case Special.HasStdAttribute when a.Length == 1: return StandardAttributes.GetValueOrDefault(Plain(name), name == "_Noreturn" ? 202202 : 0);
            case Special.HasStdAttribute:
                return a is [{ Kind: Tok.Ident } space, { Kind: Tok.ColonColon }, _] && Plain(_names.Name(space.Sym)) is "gnu" or "clang" && GnuAttributes.Contains(Plain(name)) ? 1 : 0;
            default:
                return !ReadEmbed(a, pos, out ReadOnlySpan<byte> data, out _, false) ? 0 : data.IsEmpty ? 2 : 1;
        }
    }

    private bool HasInclude(ReadOnlySpan<Token> a, int pos, bool next)
    {
        if (a[0].Kind is not (Tok.Lt or Tok.Str)) a = ExpandList(a);
        return a.Length > 0 && FileName(ref a, out string name, out bool angled) && (Resolve(name, angled, pos, next, out _) != null || IsBuiltinHeader(name) || (Cxx && CxxNames.Contains(name)));
    }

    /// <summary>"name" or &lt;name&gt;, and what follows it.</summary>
    private bool FileName(ref ReadOnlySpan<Token> t, out string name, out bool angled)
    {
        name = "";
        angled = t.Length > 0 && t[0].Kind == Tok.Lt;
        if (t.Length == 0 || (!angled && t[0].Kind != Tok.Str)) return false;
        int close = 0;
        if (angled)
        {
            for (close = 1; close < t.Length && t[close].Kind != Tok.Gt; close++) { }
            if (close == t.Length) return false;
            name = Spell(t[1..close]);
            // The first token's spelling has no space before it.
            for (int k = 2; k < close; k++) if (t[k].Space) { name = name.Replace(" ", ""); break; }
        }
        else name = _names.Name(t[0].Sym).Trim('"');
        t = t[(close + 1)..];
        return true;
    }

    private struct EmbedParts { public Token[]? Prefix, Suffix, IfEmpty; }

    /// <summary>The bytes that #embed's operands name. When it only <paramref name="must"/>n't fail: false if there is no such file or parameter.</summary>
    private bool ReadEmbed(ReadOnlySpan<Token> t, int pos, out ReadOnlySpan<byte> data, out EmbedParts parts, bool must)
    {
        data = default;
        parts = default;
        if (t.Length > 0 && t[0].Kind is not (Tok.Lt or Tok.Str)) t = ExpandList(t);
        if (!FileName(ref t, out string name, out bool angled)) throw _map.Error(pos, "#embed expects \"FILENAME\"");
        long limit = long.MaxValue, offset = 0;
        while (t.Length > 0)
        {
            string p = "";
            int n = 0;
            if (t[0].Kind == Tok.Ident) (p, n) = (Plain(_names.Name(t[0].Sym)), 1);
            if (n == 1 && t.Length > 2 && t[1].Kind == Tok.ColonColon && t[2].Kind == Tok.Ident) (p, n) = (p + "::" + Plain(_names.Name(t[2].Sym)), 3);
            int open = n, close = n;
            for (int depth = 0; close < t.Length; close++)
            {
                if (t[close].Kind == Tok.LParen) depth++;
                else if (t[close].Kind == Tok.RParen && --depth == 0) break;
                else if (depth == 0) break;
            }
            bool arg = open < t.Length && t[open].Kind == Tok.LParen && close < t.Length;
            if (!arg || p is not ("limit" or "gnu::offset" or "prefix" or "suffix" or "if_empty"))
                return must ? throw _map.Error(t[0].Pos, $"unknown #embed parameter '{(n == 0 ? Spell(t[..1]) : p)}'") : false;
            ReadOnlySpan<Token> inside = t[(open + 1)..close];
            switch (p)
            {
                case "prefix": parts.Prefix = inside.ToArray(); break;
                case "suffix": parts.Suffix = inside.ToArray(); break;
                case "if_empty": parts.IfEmpty = inside.ToArray(); break;
                default:
                    long v = Evaluate(inside, pos);
                    if (v < 0) throw _map.Error(pos, $"#embed {p}() is negative");
                    if (p == "limit") limit = v; else offset = v;
                    break;
            }
            t = t[(close + 1)..];
        }
        string? path = Resolve(name, angled, pos, false, out _);
        if (path != null && path.StartsWith("/dev/", StringComparison.Ordinal)) throw _map.Error(pos, $"FTLC does not support #embed of the device '{path}'");
        if (path == null || _files.Read(path) is not { } bytes) return must ? throw _map.Error(pos, $"'{name}' file not found") : false;
        NoteHeader(path, false);
        data = bytes.AsSpan((int)Math.Min(offset, bytes.Length));
        data = data[..(int)Math.Min(limit, data.Length)];
        return true;
    }

    private void Embed(ReadOnlySpan<Token> t, int pos)
    {
        if (_collecting) throw _map.Error(pos, "FTLC does not support #embed among a macro's arguments");
        ReadEmbed(t, pos, out ReadOnlySpan<byte> data, out EmbedParts parts, true);
        var o = new List<Token>();
        if (data.IsEmpty) o.AddRange(parts.IfEmpty ?? []);
        else
        {
            o.AddRange(parts.Prefix ?? []);
            // The bytes between the first and the last of many are one token, which the parser takes whole for an array.
            const int Few = 64;
            Token Number(byte b) => new() { Kind = Tok.Num, Flags = TokFlags.Space, Pos = pos, Sym = _names.Intern(b.ToString(CultureInfo.InvariantCulture)) };
            var comma = new Token { Kind = Tok.Comma, Pos = pos };
            for (int k = 0; k < data.Length; k++)
            {
                if (k > 0) o.Add(comma);
                if (k == 1 && data.Length > Few)
                {
                    o.Add(new Token { Kind = Tok.EmbedData, Flags = TokFlags.Space, Pos = pos, Sym = _names.Intern(data[1..^1]) });
                    k = data.Length - 2;
                }
                else o.Add(Number(data[k]));
            }
            o.AddRange(parts.Suffix ?? []);
        }
        if (o.Count > 0) o.Ref(0).Flags |= TokFlags.LineStart;
        Push(new Source { Tokens = [.. o], End = o.Count });
    }

    /// <summary>1, 2, 3: the numbers that a token of embedded bytes stands for.</summary>
    private static byte[] EmbedText(ReadOnlySpan<byte> data)
    {
        var o = new List<byte>(data.Length * 4);
        Span<byte> digits = stackalloc byte[3];
        foreach (byte b in data)
        {
            if (o.Count > 0) o.Add((byte)',');
            b.TryFormat(digits, out int n, default, CultureInfo.InvariantCulture);
            foreach (byte d in digits[..n]) o.Add(d);
        }
        return [.. o];
    }
}

internal static class ListRef
{
    public static ref T Ref<T>(this List<T> l, int k) => ref CollectionsMarshal.AsSpan(l)[k];
}
