using Ftlc.Support;

namespace Ftlc.Front;

// What C++ adds to the lexer and the preprocessor: raw strings, literal suffixes, headers and macros.

public static partial class Lexer
{
    /// <summary>The length of the encoding prefix before the R of a raw string, or -1.</summary>
    private static int RawPrefix(ReadOnlySpan<byte> p) =>
        p[^1] != 'R' ? -1 : p.Length == 1 || IsPrefix(p[..^1]) ? p.Length - 1 : -1;

    /// <summary>A raw string as the ordinary string that means the same.</summary>
    private static byte[] Raw(ReadOnlySpan<byte> s, int start, int prefix, ref int i, SourceFile file, SourceMap map)
    {
        int open = s[(i + 1)..].IndexOf((byte)'(');
        if (open is < 0 or > 16) throw map.Error(file.Base + start, "invalid raw string delimiter");
        Span<byte> close = stackalloc byte[open + 2];
        close[0] = (byte)')';
        s.Slice(i + 1, open).CopyTo(close[1..]);
        close[^1] = (byte)'"';
        ReadOnlySpan<byte> body = s[(i + open + 2)..];
        int len = body.IndexOf(close);
        if (len < 0) throw map.Error(file.Base + start, "unterminated raw string");
        i += open + 2 + len + close.Length;
        body = body[..len];
        var o = new List<byte>(len + 8);
        o.AddRange(s.Slice(start, prefix));
        o.Add((byte)'"');
        foreach (byte b in body)
        {
            if (b == '\n') { o.Add((byte)'\\'); o.Add((byte)'n'); continue; }
            if (b is (byte)'"' or (byte)'\\') o.Add((byte)'\\');
            o.Add(b);
        }
        o.Add((byte)'"');
        int at = i;
        i = SuffixEnd(s, i);
        o.AddRange(s[at..i]);
        return [.. o];
    }

    /// <summary>Past the suffix of a literal. A name that is not a suffix of the library's and does not start with '_'
    /// is a word of its own, as in <c>"%"PRId64</c>.</summary>
    private static int SuffixEnd(ReadOnlySpan<byte> s, int i)
    {
        int e = NameEnd(s, i);
        if (e == i) return i;
        ReadOnlySpan<byte> w = s[i..e];
        return w[0] == '_' || w.SequenceEqual("s"u8) || w.SequenceEqual("sv"u8) ? e : i;
    }

    /// <summary>Past the raw string whose R is at <paramref name="k"/>; 0 when there is none. Lines are not joined in it.</summary>
    private static int RawEnd(ReadOnlySpan<byte> s, int k)
    {
        if (k + 1 >= s.Length || s[k + 1] != '"' || (k > 0 && (Class[s[k - 1]] & ClsIdent) != 0 && s[k - 1] is not ((byte)'u' or (byte)'U' or (byte)'L' or (byte)'8'))) return 0;
        int open = s[(k + 2)..].IndexOf((byte)'(');
        if (open is < 0 or > 16) return 0;
        Span<byte> close = stackalloc byte[open + 2];
        close[0] = (byte)')';
        s.Slice(k + 2, open).CopyTo(close[1..]);
        close[^1] = (byte)'"';
        int len = s[(k + 2)..].IndexOf(close);
        return len < 0 ? 0 : k + 2 + len + close.Length;
    }
}

public sealed partial class Preprocessor
{
    public bool Cxx { get; init; }
    public int StdCxx { get; init; } = 2023;
    public bool Contracts { get; init; }
    /// <summary>The headers of the C++ library that were included, and those of C.</summary>
    public HashSet<string> Headers { get; } = [];

    private static readonly HashSet<string> CxxNames =
    [
        "algorithm", "any", "array", "atomic", "barrier", "bit", "bitset", "charconv", "chrono", "cmath", "compare", "complex",
        "concepts", "condition_variable", "coroutine", "deque", "exception", "execution", "expected", "filesystem", "flat_map",
        "flat_set", "format", "forward_list", "fstream", "functional", "future", "generator", "initializer_list", "inplace_vector",
        "iomanip", "ios", "iosfwd", "iostream", "istream", "iterator", "latch", "limits", "list", "locale", "map", "mdspan",
        "memory", "memory_resource", "mutex", "new", "numbers", "numeric", "optional", "ostream", "print", "queue", "random",
        "ranges", "ratio", "regex", "scoped_allocator", "semaphore", "set", "shared_mutex", "source_location", "span",
        "spanstream", "sstream", "stack", "stacktrace", "stdexcept", "stdfloat", "stop_token", "streambuf", "string",
        "string_view", "syncstream", "system_error", "thread", "tuple", "type_traits", "typeindex", "typeinfo", "unordered_map",
        "unordered_set", "utility", "valarray", "variant", "vector", "version", "cassert", "cctype", "cerrno", "cfenv", "cfloat",
        "cinttypes", "climits", "clocale", "csetjmp", "csignal", "cstdarg", "cstddef", "cstdint", "cstdio", "cstdlib", "cstring",
        "ctime", "cuchar", "cwchar", "cwctype", "ccomplex", "ciso646", "cstdalign", "cstdbool", "ctgmath", "codecvt", "strstream",
        "text_encoding", "debugging", "contracts", "bits/stdc++.h", "cxxabi.h", "ftl/debug.h", "ftl/sha256.h",
        "experimental/iterator", "experimental/propagate_const", "experimental/type_traits", "experimental/utility",
    ];

    private bool CxxHeader(string name)
    {
        bool c = IsBuiltinHeader(name);
        if (!c && !CxxNames.Contains(name)) return false;
        Headers.Add(name);
        DefineHeaderMacros();
        if (name is "cassert" or "assert.h" or "bits/stdc++.h") RedefineAssert();
        return true;
    }

    private bool _cxxMacros;

    private void CxxMacros()
    {
        if (_cxxMacros) return;
        _cxxMacros = true;
        Undefine("__STDC_VERSION__");
        Undefine("_Noreturn");
        DefineAll(Resource.Lines("hdr/cxx"), keep: true);
        if (Contracts) DefineAll(["__cpp_contracts 202502L"]);
        if (StdCxx < 2026) return;
        DefineAll(["__cplusplus 202400L", "__cpp_lib_constrained_equality 202403L", "__cpp_lib_saturation_arithmetic 202603L", "__cpp_lib_tuple_like 202311L"]);
        if (Contracts) DefineAll(["__cpp_lib_contracts 202502L", "__cpp_lib_replaceable_contract_violation_handler 202603L"]);
    }

    /// <summary>Macros of C's headers for what the C++ library declares.</summary>
    private void NotInCxx()
    {
        foreach (string l in TargetMacros.Headers)
            if (l.StartsWith("atomic_", StringComparison.Ordinal) || l.StartsWith("kill_dependency(", StringComparison.Ordinal)) Undefine(l[..l.IndexOf('(')]);
            else if (l.StartsWith("memory_order_", StringComparison.Ordinal)) Undefine(l[..l.IndexOf(' ')]);
        Undefine("assert");
        DefineAll(["NULL 0L"]);
    }
}

/// <summary>Which sections of the library a program sees: what it includes, and what follows from that.</summary>
internal static class CxxHeaders
{
    private static readonly string[] Streams =
        ["iostream", "sstream", "fstream", "iomanip", "ostream", "istream", "ios", "streambuf", "locale", "iterator", "filesystem", "syncstream", "spanstream"];

    // What programs take from a header that only happens to have it.
    private static readonly (string Gives, string[] From, string[] Words)[] Through =
    [
        ("algorithm", ["iostream", "ostream", "istream", "sstream", "fstream", "format", "print", "iomanip", "syncstream", "spanstream", "chrono", "thread", "regex", "complex", "valarray", "filesystem"],
            ["adjacent_find", "all_of", "any_of", "binary_search", "clamp", "copy_if", "count", "count_if", "equal_range", "find", "find_end", "find_first_of", "find_if", "find_if_not", "for_each",
            "generate", "generate_n", "includes", "inplace_merge", "is_heap", "is_heap_until", "is_partitioned", "is_permutation", "is_sorted", "is_sorted_until", "lexicographical_compare_three_way",
            "lower_bound", "make_heap", "max_element", "merge", "min_element", "minmax", "minmax_element", "next_permutation", "none_of", "nth_element", "partial_sort", "partial_sort_copy",
            "partition_copy", "partition_point", "pop_heap", "prev_permutation", "push_heap", "remove", "remove_copy", "remove_copy_if", "remove_if", "replace", "replace_copy", "replace_copy_if",
            "replace_if", "reverse_copy", "rotate", "rotate_copy", "sample", "search", "search_n", "set_difference", "set_intersection", "set_symmetric_difference", "set_union", "shuffle", "sort_heap",
            "transform", "unique", "unique_copy", "upper_bound"]),
        ("deque", ["regex"], ["deque"]),
        ("@wregex", ["regex"], ["basic_regex", "wregex", "regex_iterator", "wcregex_iterator", "wsregex_iterator", "regex_token_iterator", "wcregex_token_iterator", "wsregex_token_iterator", "wcmatch",
            "wsmatch", "wcsub_match", "wssub_match", "match_results", "pmr"]),
        ("memory", ["thread", "barrier", "stop_token"], ["unique_ptr", "make_unique", "make_unique_for_overwrite"]),
        ("memory", ["future", "condition_variable", "chrono", "filesystem", "regex"], ["unique_ptr", "make_unique", "shared_ptr", "make_shared", "weak_ptr", "shared_from_this", "enable_shared_from_this",
            "make_unique_for_overwrite", "make_shared_for_overwrite", "allocate_shared"]),
    ];

    /// <summary>Whether the program has a name with any of these in it.</summary>
    private static bool Mentions(HashSet<int> used, Interner names, params ReadOnlySpan<string> parts)
    {
        foreach (int n in used)
            foreach (string p in parts) if (names.Name(n).Contains(p, StringComparison.Ordinal)) return true;
        return false;
    }

    public static HashSet<string> Wanted(HashSet<string> included, Token[] tokens, Interner names)
    {
        var h = new HashSet<string>(included);
        if (h.Contains("tgmath.h") || h.Contains("ctgmath")) { h.Add("complex"); h.Add("cmath"); }
        if (h.Contains("complex.h") || h.Contains("ccomplex")) h.Add("complex");
        if (h.Contains("codecvt")) h.Add("locale");
        if (h.Contains("ftl/debug.h")) h.UnionWith(["format", "sstream", "cstring", "cstdio"]);
        if (h.Contains("ftl/sha256.h")) h.UnionWith(["array", "string", "string_view"]);
        bool all = h.Contains("bits/stdc++.h") || Parser.ImportsStd(tokens, names);
        if (all) h.Add("&all");
        if (h.Count == 0) return h;
        var used = new HashSet<int>();
        bool wideText = false;
        for (int i = 0; i < tokens.Length; i++)
        {
            ref readonly Token t = ref tokens[i];
            if (t.Kind == Tok.Ident) used.Add(t.Sym);
            else if (t.Kind is Tok.Str or Tok.Char && names.Bytes(t.Sym)[0] == 'L') wideText = true;
        }
        bool has(string n) => used.Contains(names.Intern(n));
        bool any(params ReadOnlySpan<string> ns) { foreach (string n in ns) if (h.Contains(n)) return true; return false; }
        if (any("string_view", "span", "iterator", "memory", "generator", "vector", "string", "deque", "list", "forward_list", "map", "set", "unordered_map", "unordered_set") && has("ranges")) h.Add("ranges");
        if (any("iostream", "istream", "ostream") && has("rdbuf")) h.Add("streambuf");
        if (any("chrono") && has("format")) h.Add("format");
        if (any("chrono") && !any("print") && has("formatter")) h.Add("format");
        if (any("memory") && Mentions(used, names, "atomic", "memory_order")) h.Add("atomic");
        if (any("ios", "iostream", "istream", "ostream", "sstream", "streambuf") && Mentions(used, names, "error_c", "io_errc", "iostream_category")) h.Add("system_error");
        if (any("functional") && !any("unordered_map", "unordered_set") && Mentions(used, names, "unordered_", "boyer_moore")) h.Add("unordered_map");
        foreach ((string gives, string[] from, string[] words) in Through)
            if (!h.Contains(gives) && Array.Exists(from, h.Contains) && Array.Exists(words, has)) h.Add(gives);
        bool wide = false, file = false, prim = false;
        if (all || any(Streams))
            for (int i = 0; i < tokens.Length; i++)
            {
                if (tokens[i].Kind != Tok.Ident) continue;
                ReadOnlySpan<byte> n = names.Bytes(tokens[i].Sym);
                if (n.Length < 4) continue;
                bool w = n[0] == 'w' && !n.StartsWith("wchar"u8);
                if (w) n = n[1..];
                else if (n.StartsWith("basic_"u8))
                {
                    n = n[6..];
                    if (n.StartsWith("string"u8) && (n.Length == 6 || n[6] == '_')) continue;
                    if (OfChar(tokens, i + 1, names)) { prim = true; continue; }
                }
                else continue;
                bool f = n.StartsWith("ofstream"u8) || n.StartsWith("ifstream"u8) || n.StartsWith("fstream"u8) || n.StartsWith("filebuf"u8);
                bool o = w && (n.SequenceEqual("cout"u8) || n.SequenceEqual("cin"u8) || n.SequenceEqual("cerr"u8) || n.SequenceEqual("clog"u8));
                file |= f;
                wide |= f || o || n.StartsWith("ostream"u8) || n.StartsWith("istream"u8) || n.StartsWith("iostream"u8) || n.StartsWith("ios"u8) || n.StartsWith("stream"u8)
                    || n.StartsWith("ostringstream"u8) || n.StartsWith("istringstream"u8) || n.StartsWith("stringstream"u8) || n.StartsWith("stringbuf"u8) || n.StartsWith("osync"u8)
                    || n.StartsWith("syncbuf"u8) || n.StartsWith("span"u8) || n.StartsWith("ospan"u8) || n.StartsWith("ispan"u8) || n.StartsWith("buffer_convert"u8);
                if (o) h.Add("&wcio");
            }
        if (wide || prim) { h.Add("&wprim"); h.Add("locale"); }
        if (wide) h.Add("&wide");
        if (file) h.Add("&wfile");
        if ((all || any("format", "print", "chrono")) && (wideText || has("wchar_t") || has("wstring") || has("wformat_context"))) h.Add("&wfmt");
        if (has("pmr") || has("allocator_arg") || has("allocator_arg_t") || Mentions(used, names, "uses_allocator", "using_allocator")) h.Add("@alloc");
        return h;
    }

    private static bool OfChar(Token[] t, int i, Interner names) =>
        t[i].Kind != Tok.Lt || (t[i + 1].Kind == Tok.Ident && names.Bytes(t[i + 1].Sym).SequenceEqual("char"u8) && (t[i + 2].Kind == Tok.Gt || (t[i + 2].Kind == Tok.Comma && UsualTraits(t, i + 3, names))));

    private static bool UsualTraits(Token[] t, int i, Interner names)
    {
        if (t[i].Kind == Tok.Ident && t[i + 1].Kind == Tok.ColonColon) i += 2;
        return t[i].Kind == Tok.Ident && names.Bytes(t[i].Sym).SequenceEqual("char_traits"u8);
    }
}
