using System.Runtime.InteropServices;
using System.Text;
using Ftlc.Plugins;
using Ftlc.Support;

namespace Ftlc.Front;

// Literals in backticks: template strings, and those of plugins. A literal is one token until it is used, so that # spells it
// and what is skipped is never looked at; then the code that it stands for is read in its place.
public sealed partial class Preprocessor
{
    /// <summary>Gets a line for all that a plugin writes: --plugin-trace.</summary>
    public Action<string>? Trace { get; init; }

    private List<Plugin>? _plugins;                 // that this source file uses
    private List<(int From, int To, string What, int At)>? _expansions;

    private void Uses(Plugin p)
    {
        if (_plugins?.Contains(p) == true) return;
        (_plugins ??= []).Add(p);
        foreach (string h in p.SupportHeaders) SupportHeader(h);
        if (p.Collects.Count > 0) SupportHeader("span");
    }

    private void SupportHeader(string h)
    {
        if (Headers.Contains(h)) return;
        CxxHeader(h);
        if (Verbatim) _out.Insert(0, new Token { Kind = Tok.Other, Flags = TokFlags.LineStart, Pos = _base, Sym = _names.Intern($"#include <{h}>") });
    }

    private void Expanded(int from, int to, string what, int at) => (_expansions ??= []).Add((from, to, what, at));

    (string, int)? IMacroTrace.ExpansionAt(int pos)
    {
        // The innermost: it is the last one that has the place.
        for (int k = (_expansions?.Count ?? 0) - 1; k >= 0; k--)
            if (_expansions![k] is var x && x.From <= pos && pos < x.To) return (x.What, x.At);
        return null;
    }

    /// <summary>The support code of the plugins, in front of everything.</summary>
    private void AddSupport()
    {
        var all = new List<Token>();
        foreach (Plugin p in _plugins!)
        {
            string text = p.Support + (_collected?.Contains(p) == true ? "\n" + string.Concat(p.Collects.Select(c => $"extern const ::std::span<const {c.Entry}> {Plugin.Table(p.Name, c.Attribute)};\n")) : "");
            if (text.Length == 0) continue;
            SourceFile f = _map.Add($"<plugin {p.Name}>", Encoding.UTF8.GetBytes(text), cxx: true);
            f.System = true;
            Token[] t = Lexer.Lex(f, _names, _map, true);
            for (int k = 0; k < t.Length - 1; k++)
            {
                if (t[k].Kind == Tok.Hash && t[k].LineStart) { while (!t[k + 1].LineStart) k++; continue; }
                all.Add(t[k]);
            }
        }
        int at = 0;
        while (at < _out.Count && _out[at].Kind == Tok.Other) at++;     // the headers of -E
        _out.InsertRange(at, all);
    }

    /// <summary>In a function-like macro a hole may name a parameter: then the code is the macro's body.</summary>
    private Token[] HolesInBody(Macro m)
    {
        var body = new List<Token>();
        foreach (Token t in m.Body)
        {
            if (t.Kind == Tok.Literal && Code(t, true) is { } code && Named(code, m.Params!)) body.AddRange(code);
            else body.Add(t);
        }
        return [.. body];
    }

    private bool Named(Token[] code, int[] parameters) =>
        Array.Exists(code, t => t.Kind == Tok.Ident ? Array.IndexOf(parameters, t.Sym) >= 0 : t.Kind == Tok.Literal && Code(t, true) is { } inner && Named(inner, parameters));

    private void ExpandLiteral(in Token t)
    {
        Token[] code = Code(t, false)!;
        Push(new Source { Tokens = code, End = code.Length });
    }

    /// <summary>The code that a literal stands for. With <paramref name="quiet"/>: null if there is something wrong with it, and nothing is noted.</summary>
    private Token[]? Code(in Token t, bool quiet)
    {
        byte[] s = _names.Bytes(t.Sym).ToArray();
        int open = s.AsSpan().IndexOf((byte)'`'), n = Lexer.Fence(s, open), at = t.Pos;
        // Code in a macro's text counts as written where the macro is used.
        SourceFile? file = _map.Find(at);
        bool own = file != null && file.Text.AsSpan(at - file.Base).StartsWith(s);
        int Pos(int offset) => own ? at + offset : at;
        CompileError Error(int offset, string text, int length = 0)
        {
            CompileError e = _map.Error(Pos(offset), text);
            return own && length > 0 ? e.Span(Pos(offset), length) : e;
        }

        string tag = Encoding.UTF8.GetString(s.AsSpan(0, open));
        Plugin? plugin = open > 0 ? Plugin.Literal(s.AsSpan(0, open)) : null;
        var parts = new List<Segment>();
        int close = Lexer.Body(s, open + n, n, plugin?.Holes ?? HoleStyle.Dollar, parts);
        if (close < 0) return quiet ? null : throw Error(0, $"unterminated literal (no closing backtick{(n == 1 ? "" : " fence")})");
        if (open > 0 && plugin == null)
            return quiet ? null : throw Error(0, $"no plugin provides the literal kind '{tag}' (available: {string.Concat(Plugin.All.SelectMany(p => p.Literals).Select(k => $"'{k}', "))}template strings (untagged))");
        byte[] text = Lexer.Normalize(s, open + n, close, out int[] map, out bool mixed);
        int From(int offset) => offset < map.Length ? map[offset] : close;
        int Offset(int from) { int k = Array.BinarySearch(map, from); return k < 0 ? ~k : k; }

        string what = plugin == null ? "template string" : $"literal from plugin {plugin.Name}";
        if (!quiet && own) Expanded(at, at + s.Length, what, at);
        var literal = new LiteralText(tag, text, n, [.. parts.Select(p => new LiteralPart(p.Hole, Offset(p.Begin), Offset(p.End))).Where(p => p.Hole || p.Begin < p.End)]);
        var o = new Code();
        try
        {
            if (plugin is not { EmptyHoles: true })
                foreach (LiteralPart p in literal.Parts)
                    if (p.Hole && literal.Part(p).IndexOfAnyExcept(" \t\r\n"u8) < 0) throw new PluginError(p.Begin, "empty hole: write an expression between the braces");
            if (plugin != null) plugin.Literal(literal, o);
            else TemplateString(literal, o);
        }
        catch (PluginError e) { return quiet ? null : throw Error(From(e.At), e.Message, e.Length); }

        if (!quiet)
        {
            if (mixed)
            {
                var d = new Diagnostic(at, "block literal indentation mixes tabs and spaces: only the common prefix is stripped");
                if (plugin == null) Engine?.Warning(Warn.TemplateString, d);
                else Engine?.PluginWarning(plugin.Name, d);
            }
            foreach (var (k, w) in o.Warnings) Engine?.PluginWarning(plugin!.Name, new Diagnostic(Pos(From(k)), w));
            Trace?.Invoke($"{_map.Describe(at)}: {(plugin == null ? "template string" : $"plugin {plugin.Name}: literal {tag}")} -> {o.Show(p => s.AsMemory(From(p.At)..From(p.End)))}");
            if (plugin != null) Uses(plugin);
            else foreach (string h in (ReadOnlySpan<string>)["string", "format"]) SupportHeader(h);
        }
        List<Token> code = Lexed(o, (p, into) =>
        {
            int from = From(p.At);
            into(s.AsSpan(from..From(p.End)).ToArray(), Pos(from), own);
        }, p => Pos(From(p.At)));
        if (code.Count > 0)
        {
            ref Token first = ref CollectionsMarshal.AsSpan(code)[0];
            first.Flags = first.Flags & ~(TokFlags.Space | TokFlags.LineStart) | t.Flags & (TokFlags.Space | TokFlags.LineStart);
        }
        return [.. code];
    }

    /// <summary>The tokens of what a plugin wrote.</summary>
    /// <param name="source">Reads bytes of the input: gives their text and where that is, and whether each has a place of its own.</param>
    /// <param name="place">Of all other code.</param>
    private List<Token> Lexed(Code o, Action<Code.Piece, Action<byte[], int, bool>> source, Func<Code.Piece, int> place)
    {
        var all = new List<Token>();
        void Add(byte[] text, int pos, bool each)
        {
            for (int k = 0; (k = Joint(text, k)) >= 0;) text[k++] = text[k++] = (byte)' ';
            Token[] l = Lexer.Lex(new SourceFile("<literal>", text, pos, data: true), _names, _map, true);
            foreach (Token x in l.AsSpan(..^1))
            {
                Token y = x;
                if (y.LineStart) y.Flags = y.Flags & ~TokFlags.LineStart | TokFlags.Space;
                if (!each) y.Pos = pos;
                all.Add(y);
            }
        }
        foreach (Code.Piece p in o.Pieces)
        {
            if (p.Kind == Plugins.Code.Kind.Source) source(p, Add);
            else if (p.Kind == Plugins.Code.Kind.Code) Add(p.Text, place(p), false);
            else all.Add(new Token { Kind = Tok.Str, Pos = place(p), Sym = _names.Intern(Plugins.Code.Quote(p.Text)) });
        }
        return all;
    }

    private static int Joint(byte[] text, int from)
    {
        int k = text.AsSpan(from).IndexOf("\\\n"u8);
        return k < 0 ? -1 : from + k;
    }

    /// <summary>A literal without a tag: std::format with the holes as arguments, or a std::string.</summary>
    private static void TemplateString(LiteralText t, Code o)
    {
        var text = new List<byte>();
        if (!t.Parts.Any(p => p.Hole))
        {
            foreach (LiteralPart p in t.Parts) text.AddRange(t.Part(p));
            o.Add("std::string(", 0);
            o.String(CollectionsMarshal.AsSpan(text), 0);
            o.Add($", {text.Count}UL)", 0);
            return;
        }
        foreach (LiteralPart p in t.Parts)
        {
            if (p.Hole) { text.AddRange("{}"u8); continue; }
            foreach (byte b in t.Part(p))
            {
                if (b is (byte)'{' or (byte)'}') text.Add(b);
                text.Add(b);
            }
        }
        o.Add("std::format(", 0);
        o.String(CollectionsMarshal.AsSpan(text), 0);
        foreach (LiteralPart p in t.Parts)
        {
            if (!p.Hole) continue;
            o.Add(", (", p.Begin);
            o.Source(p.Begin, p.End);
            o.Add(")", p.End);
        }
        o.Add(")", t.Text.Length);
    }
}
