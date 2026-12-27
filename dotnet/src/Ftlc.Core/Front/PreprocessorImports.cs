using System.Runtime.InteropServices;
using System.Text;
using Ftlc.Plugins;
using Ftlc.Support;

namespace Ftlc.Front;

// __import("file"); and __import_type("file"): the declarations that a plugin makes of a file, in the call's place (class
// ProviderPass of src/driver/main.cpp). Runs over the preprocessed tokens of a source file that has these names.
public sealed partial class Preprocessor
{
    private sealed class Provided
    {
        public List<Token> Code = [];
        public string Type = "";
        public bool Failed;
    }

    private Dictionary<string, Provided>? _provided;                    // by the file's full path
    private readonly Dictionary<string, string> _given = [];            // what is declared already: "scope\npath", to the name of its type
    private readonly Dictionary<string, string> _importSpaces = [];     // namespaces of __import_type, by path
    private int _import, _importType;

    private void Imports()
    {
        (_import, _importType) = (_names.Find("__import"u8), _names.Find("__import_type"u8));
        if (_import < 0 && _importType < 0) return;
        Token[] all = [.. _out];
        List<Token> head = [], body = [];
        int start = 0;
        while (start < all.Length && all[start].Kind == Tok.Other) start++;     // the headers of -E
        Emit(all.AsSpan(start), "", head, body);
        _out.RemoveRange(start, _out.Count - start);
        _out.AddRange(head);
        _out.AddRange(body);
    }

    /// <summary>Whether a call with a string starts here: its end, and the path.</summary>
    private int CallAt(ReadOnlySpan<Token> t, int k, int name, out string path)
    {
        path = "";
        if (name < 0 || t[k].Kind != Tok.Ident || t[k].Sym != name || k + 3 >= t.Length || t[k + 1].Kind != Tok.LParen || t[k + 2].Kind != Tok.Str) return 0;
        int e = k + 2;
        for (; e < t.Length && t[e].Kind == Tok.Str; e++) path += Literal(t[e]);
        return e < t.Length && t[e].Kind == Tok.RParen ? e + 1 : 0;
    }

    /// <param name="scope">The namespace of an __import_type that the tokens are in.</param>
    /// <param name="head">Gets the declarations for __import_type; null in what a plugin wrote, where that is only a name.</param>
    private void Emit(ReadOnlySpan<Token> t, string scope, List<Token>? head, List<Token> to)
    {
        for (int k = 0; k < t.Length; k++)
        {
            if (CallAt(t, k, _import, out string path) is > 0 and var end)
            {
                if (end < t.Length && t[end].Kind == Tok.Semi) end++;
                else Reject(_map.Error(t[end - 1].Pos, "expected ';'").After(t[end - 1].Pos).Label("add ';' here").Fix(new Edit(EditKind.AfterToken, ";", t[end - 1].Pos)));
                Add(Parser.ImportMark + ";", t[k].Pos, to);
                Provide(path, t[k + 2].Pos, scope, false, to);
                k = end - 1;
            }
            else if (head != null && CallAt(t, k, _importType, out path) is > 0 and var close)
            {
                string name = Provide(path, t[k + 2].Pos, "", true, head);
                Add(name.Length == 0 ? "int" : name, t[k].Pos, to);
                k = close - 1;
            }
            else if (t[k].Kind == Tok.Ident && (t[k].Sym == _import || head != null && t[k].Sym == _importType))
            {
                Report(t[k].Pos, $"'{_names.Name(t[k].Sym)}' {(t[k].Sym == _import ? "" : "is C++ only and ")}takes one string literal: the file's path");
                while (k + 1 < t.Length && t[k].Kind != Tok.Semi) k++;
            }
            else to.Add(t[k]);
        }
    }

    private void Reject(CompileError e)
    {
        if (Engine == null) throw e;
        Engine.Error(e.Diagnostic);
    }

    private void Add(string code, int pos, List<Token> to)
    {
        var o = new Code();
        o.Add(code, 0);
        to.AddRange(Lexed(o, (_, _) => { }, _ => pos));
    }

    /// <returns>For __import_type: the type; empty after an error.</returns>
    private string Provide(string rel, int at, string scope, bool type, List<Token> to)
    {
        var bases = new List<string>();
        if (rel.StartsWith('/')) bases.Add("");
        else
        {
            string from = _map.At(at).File;
            bases.Add(from[..(from.LastIndexOf('/') + 1)]);
            bases.AddRange(_includeDirs.Select(d => d + "/"));
        }
        if (rel.AsSpan().IndexOfAny('*', '?') >= 0)
        {
            if (type) { Report(at, $"'__import_type' names one file: '{rel}' is a path pattern"); return ""; }
            foreach (string b in bases)
                if (Encoding.UTF8.GetString(_files.Read(Glob.Prefix + b + rel) ?? []) is { Length: > 0 } list)
                {
                    foreach (string f in list.Split('\n')) ProvideFile(f, _files.Read(f) ?? [], at, scope, false, to);
                    return "";
                }
            Report(at, $"'{rel}' matches no file");
            return "";
        }
        foreach (string b in bases) if (_files.Read(b + rel) is { } bytes) return ProvideFile(b + rel, bytes, at, scope, type, to);
        Report(at, $"'{rel}' file not found");
        return "";
    }

    private string ProvideFile(string path, byte[] bytes, int at, string scope, bool type, List<Token> to)
    {
        if (Plugin.Provider(path) is not { } plugin)
        {
            string list = string.Join(", ", Plugin.All.SelectMany(p => p.Providers));
            Report(at, $"no plugin provides declarations for '{path}' (providers: {(list.Length > 0 ? list : "none: this ftlc is built without plugins; ftlc-plugins has them")})");
            return "";
        }
        Uses(plugin);
        string id = Path.GetFullPath(path);
        if (type && !_importSpaces.TryGetValue(id, out scope!))
        {
            string name = "__ftl_import_" + string.Concat(path[(path.LastIndexOf('/') + 1)..].Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '$' ? c : '_'));
            scope = name;
            for (int n = 2; _importSpaces.ContainsValue(scope); n++) scope = $"{name}_{n}";
            _importSpaces.Add(id, scope);
        }
        string key = scope + "\n" + id;
        if (_given.TryGetValue(key, out string? known)) return known;
        _given.Add(key, "");
        if ((_provided ??= []).TryGetValue(id, out Provided? p) is false) _provided.Add(id, p = Produce(plugin, path, bytes, at));
        if (p!.Failed) return "";
        if (!type) { Emit(CollectionsMarshal.AsSpan(p.Code), scope, null, to); return ""; }
        if (p.Type.Length == 0) { Report(at, $"plugin {plugin.Name} names no type for '{path}'"); return ""; }
        Add($"namespace {scope} {{", at, to);
        Emit(CollectionsMarshal.AsSpan(p.Code), scope, null, to);
        Add("}", at, to);
        return _given[key] = $"::{scope}::{p.Type}";
    }

    private Provided Produce(Plugin plugin, string path, byte[] bytes, int at)
    {
        NoteHeader(path, false);
        SourceFile f = _map.Add(path, bytes, data: true);
        f.IncludedAt = at;
        string what = $"provider from plugin {plugin.Name}";
        Expanded(f.Base, f.Base + f.Length + 1, what, at);
        int Pos(int offset) => f.Base + Math.Clamp(offset, 0, f.Length);
        var o = new Code();
        try { plugin.Provide(new PluginFile(path, bytes, false), o); }
        catch (PluginError e)
        {
            CompileError x = _map.Error(Pos(e.At), e.Message);
            if (e.Length > 0) x.Span(Pos(e.At), e.Length);
            Reject(x);
            return new Provided { Failed = true };
        }
        foreach (var (k, w) in o.Warnings) Engine?.PluginWarning(plugin.Name, new Diagnostic(Pos(k), w));
        Trace?.Invoke($"{_map.Describe(at)}: plugin {plugin.Name}: provider {path} -> {o.Show(p => bytes.AsMemory(p.At..p.End))}");
        // What it includes has to be there: a plugin lists what it needs.
        for (int k = 0; k < o.Pieces.Count; k++)
        {
            if (o.Pieces[k] is not { Kind: Plugins.Code.Kind.Code } p || Encoding.UTF8.GetString(p.Text).TrimStart(' ', '\t') is not ['#', ..] text) continue;
            string d = text[1..].TrimStart(' ', '\t');
            int lt = d.IndexOf('<'), gt = d.IndexOf('>');
            if (!d.StartsWith("include", StringComparison.Ordinal) || lt < 0 || gt < lt) Report(Pos(p.At), $"plugin {plugin.Name}: a provider's output is declarations, not '{text}'");
            else if (d[(lt + 1)..gt] is var h && !Headers.Contains(h)) Report(at, $"the declarations of '{path}' use <{h}>: include it (plugin {plugin.Name} does not list it in its SupportHeaders)");
            o.Pieces.RemoveAt(k--);
        }
        return new Provided { Type = o.Type, Code = Lexed(o, (p, into) => into(bytes[p.At..p.End], Pos(p.At), true), p => Pos(p.At)) };
    }
}
