using System.Text;
using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>One declaration of the library at namespace scope: its tokens and the headers that show it.</summary>
public readonly record struct LibDecl(int Start, int End, int Section);

/// <summary>A namespace of the library: what it declares, by name. Shared by all compilations.</summary>
public sealed class LibSpace
{
    public string Name = "";
    public bool Inline;
    public Dictionary<int, LibSpace> Kids = [];
    public List<LibDecl> Always = [];       // using-directives, namespace aliases
    // The names in order; the declarations of the k-th are _decls[_from[k].._from[k + 1]].
    private int[] _names = [], _from = [];
    private LibDecl[] _decls = [];

    public LibSpace() { }

    /// <summary>How many declarations it has, when they are numbered.</summary>
    public int Count { get; init; }
    public ReadOnlySpan<int> Names => _names;

    public ReadOnlyMemory<LibDecl> Of(int name) => Array.BinarySearch(_names, name) is var k and >= 0 ? _decls.AsMemory(_from[k].._from[k + 1]) : default;

    internal void Index(Dictionary<int, List<LibDecl>> all)
    {
        _names = [.. all.Keys.Where(n => all[n].Count > 0).Order()];
        _from = new int[_names.Length + 1];
        var d = new List<LibDecl>();
        for (int k = 0; k < _names.Length; k++) { d.AddRange(all[_names[k]]); _from[k + 1] = d.Count; }
        _decls = [.. d];
    }

    internal LibSpace(ImageReader r)
    {
        (Name, Inline, Count) = (r.Text(), r.Int() != 0, r.Int());
        (_names, _from, _decls, Always) = (r.Raw<int>(), r.Raw<int>(), r.Raw<LibDecl>(), [.. r.Raw<LibDecl>()]);
        for (int n = r.Int(); n > 0; n--) { int k = r.Int(); Kids[k] = new LibSpace(r); }
    }

    internal void Save(ImageWriter w)
    {
        w.Text(Name);
        w.Int(Inline ? 1 : 0);
        w.Int(Count);
        w.Raw<int>(_names);
        w.Raw<int>(_from);
        w.Raw<LibDecl>(_decls);
        w.Raw<LibDecl>([.. Always]);
        w.Int(Kids.Count);
        foreach (var (k, s) in Kids) { w.Int(k); s.Save(w); }
    }
}

/// <summary>The C++ standard library: source, lexed once per process and indexed by the names it declares. A name's
/// declarations are parsed when the name is first looked up.</summary>
public sealed class Library
{
    private static readonly Lazy<Library> Lazy = new(() => new Library());
    public static Library Instance => Lazy.Value;

    public Interner Names { get; }
    public SourceMap Map { get; }
    public Token[] Tokens { get; }
    public TokenStore Store { get; }
    public LibSpace Std { get; }
    /// <summary>The C runtime's part that only some headers of C declare.</summary>
    public LibSpace Global { get; }
    public List<string[]> Sections { get; } = [];

    private readonly List<(int Pos, int Section, bool C)> _starts = [];
    private readonly Dictionary<LibSpace, Dictionary<int, List<LibDecl>>> _found = [];
    private readonly HashSet<int> _dropped = [];        // where declarations stand that the port replaces

    private sealed class Embedded : IFileProvider { public byte[]? Read(string path) => null; }

    private Library()
    {
        if (Prepared.Open("library") is { } image)
        {
            Names = new Interner(image);
            Map = new SourceMap(image, RuntimeSource.Text);
            for (int k = image.Int(); k > 0; k--) Sections.Add(image.Text().Split(' '));
            Std = new LibSpace(image);
            Global = new LibSpace(image);
            Store = image.Tokens();
            Tokens = Store.All;
            return;
        }
        Std = new LibSpace { Name = "std" };
        Global = new LibSpace();
        RuntimeSource rt = RuntimeSource.Instance;
        Names = new Interner(rt.Names);
        Map = new SourceMap(rt.Map);
        var text = new StringBuilder();
        var dropped = new HashSet<string>();
        var lines = new List<string>();
        var changes = new List<string[]>();
        var parts = new List<(string Name, string Text)>();
        void Own(string f)
        {
            string own = Encoding.UTF8.GetString(Resource.Bytes("cxx/" + f));
            foreach (string l in own.Split('\n'))
                if (l.StartsWith("//@drop ", StringComparison.Ordinal)) lines.Add(l[8..]);
                else if (l.StartsWith("//@change ", StringComparison.Ordinal)) changes.Add(l[10..].Split(" ==> "));
                else if (l.StartsWith("//@replace ", StringComparison.Ordinal)) foreach (string w in l[11..].Split(' ', StringSplitOptions.RemoveEmptyEntries)) dropped.Add(w);
            parts.Add(("port/" + f, own));
        }
        Own("overlay.hpp");
        Own("traits.hpp");
        Own("view.hpp");
        Own("builtins.hpp");
        Own("coroutine.hpp");
        Own("contract.hpp");
        foreach (string f in Resource.Lines("prelude/order.txt"))
        {
            string[] w = f.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 0 || w[0].StartsWith('#') || (w.Length > 1 && w[1] != "linux")) continue;
            if (w[0] is "intrinsics.hpp" or "coroutine.hpp") continue;
            parts.Add((w[0], Encoding.UTF8.GetString(Resource.Bytes("prelude/" + w[0]))));
        }
        Own("vector.hpp");
        Own("string.hpp");
        Own("more.hpp");
        foreach (string[] c in changes)
        {
            int k = parts.FindIndex(p => !p.Name.StartsWith("port/", StringComparison.Ordinal) && p.Text.Contains(c[0], StringComparison.Ordinal));
            if (k < 0) throw new InvalidDataException("the library has no text " + c[0]);
            parts[k] = (parts[k].Name, parts[k].Text.Replace(c[0], c[1], StringComparison.Ordinal));
        }
        var pp = new Preprocessor(Names, Map, new Embedded(), []) { Cxx = true };
        pp.DefineHeaderMacros(generic: false);
        var files = new List<SourceFile>();
        var overlayDecl = new HashSet<int>();
        foreach (var (name, body) in parts)
        {
            SourceFile file = Map.Add("<library>/" + name, Encoding.UTF8.GetBytes(body));
            files.Add(file);
            ReadOnlySpan<byte> b = file.Text;
            for (int at = 0; ;)
            {
                int k = b[at..].IndexOf("//@section"u8);
                if (k < 0) break;
                at += k + 10;
                int e = b[at..].IndexOf((byte)'\n');
                string line = Encoding.UTF8.GetString(b.Slice(at, e));
                bool c = line.StartsWith("-c", StringComparison.Ordinal) || line == " elf.h link.h";
                if (c) line = line[(line.IndexOf(' ') + 1)..];
                _starts.Add((file.Base + at, Sections.Count, c));
                Sections.Add(line.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                at += e;
            }
        }
        foreach (string l in lines)
        {
            byte[] want = Encoding.UTF8.GetBytes('\n' + l);
            SourceFile? f = files.Find(x => x.Text.AsSpan().IndexOf(want) >= 0 && !x.Path.StartsWith("<library>/port/", StringComparison.Ordinal));
            _dropped.Add(f == null ? throw new InvalidDataException("the library has no line " + l) : f.Base + f.Text.AsSpan().IndexOf(want) + 1);
        }
        Tokens = Parser.ForCxx(pp.Run([.. files]), Names);
        Store = new TokenStore(Tokens);
        int n = Tokens.Length;
        // Concepts that share their name with a function: the original keeps the two apart.
        foreach (string both in (string[])["__ftl_imove"])
        {
            int id = Names.Intern(both), own = Names.Intern(both + "_c");
            for (int k = 1; k < n; k++)
                if (Tokens[k].Sym == id && Tokens[k].Kind == Tok.Ident && (Tokens[k + 1].Kind == Tok.Lt || (Tokens[k - 1].Kind == Tok.Ident && Tokens[k - 1].Sym == (int)Kw.Concept))) Tokens[k].Sym = own;
        }
        // A member of match_results, not the null pointer.
        int nul = Names.Intern("__null"), member = Names.Intern("__null_sub");
        for (int k = 1; k < n; k++) if (Tokens[k].Sym == nul && Tokens[k].Kind == Tok.Ident) Tokens[k].Sym = member;
        Index(0, n - 1, null);
        foreach (string d in dropped)
        {
            int id = Names.Intern(d);
            if (_found[Std].TryGetValue(id, out var l)) l.RemoveAll(x => !Map.Find(Tokens[x.Start].Pos)!.Path.StartsWith("<library>/port/", StringComparison.Ordinal));
        }
        foreach (var (space, all) in _found) space.Index(all);
        _found.Clear();
    }

    internal void Save(ImageWriter w)
    {
        Names.Save(w);
        Map.Save(w);
        w.Int(Sections.Count);
        foreach (string[] s in Sections) w.Text(string.Join(' ', s));
        Std.Save(w);
        Global.Save(w);
        w.Tokens(Tokens);
    }

    private (int Section, bool C) SectionAt(int pos)
    {
        int lo = 0, hi = _starts.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (_starts[mid].Pos <= pos) lo = mid; else hi = mid - 1;
        }
        return (_starts[lo].Section, _starts[lo].C);
    }

    // ---- which names a declaration declares ----

    private int Balanced(int i)
    {
        int d = 0;
        do
        {
            Tok k = Tokens[i].Kind;
            if (k is Tok.LParen or Tok.LBrace or Tok.LBracket) d++;
            else if (k is Tok.RParen or Tok.RBrace or Tok.RBracket) d--;
            i++;
        } while (d > 0);
        return i;
    }

    /// <summary>Past the '>' that closes the '&lt;' at <paramref name="i"/>.</summary>
    private int Angles(int i)
    {
        int d = 0, start = i;
        do
        {
            Tok k = Tokens[i].Kind;
            if (k is Tok.LParen or Tok.LBrace or Tok.LBracket) { i = Balanced(i); continue; }
            if (k is Tok.Semi or Tok.Eof or Tok.RParen or Tok.RBrace) return start + 1;        // "less than"
            if (k == Tok.Lt) d++;
            else if (k == Tok.Gt) d--;
            i++;
        } while (d > 0);
        return i;
    }

    private bool Is(int i, Kw k) => Tokens[i].Kind == Tok.Ident && Tokens[i].Sym == (int)k;

    private void Index(int i, int end, LibSpace? into)
    {
        var names = new List<int>();
        while (i < end)
        {
            Tok k = Tokens[i].Kind;
            if (k is Tok.Semi or Tok.RBrace) { i++; continue; }
            int start = i;
            var (section, c) = SectionAt(Tokens[i].Pos);
            LibSpace ns = into ?? (c ? Global : Std);
            if (k == Tok.LBracket) { i = Balanced(i); if (Tokens[i].Kind == Tok.Semi) { i++; continue; } if (Is(i, Kw.Template)) start = i; }
            if (Is(i, Kw.Extern) && Tokens[i + 1].Kind == Tok.Str && Tokens[i + 2].Kind == Tok.LBrace) { int e = Balanced(i + 2); Index(i + 3, e - 1, ns); i = e; continue; }
            bool inline = Is(i, Kw.Inline) && Is(i + 1, Kw.Namespace);
            if (inline) i++;
            if (Is(i, Kw.Namespace))
            {
                i++;
                int name = Tokens[i].Kind == Tok.Ident ? Tokens[i++].Sym : 0;
                if (Tokens[i].Kind == Tok.Assign)
                {
                    while (Tokens[i].Kind != Tok.Semi) i++;
                    Add(ns, [name], start, ++i, section);
                    continue;
                }
                if (into == null && Names.Name(name) == "abi") ns = Global;
                LibSpace at = Kid(ns, name, inline);
                while (Tokens[i].Kind == Tok.ColonColon) { at = Kid(at, Tokens[i + 1].Sym, false); i += 2; }
                int e = Balanced(i);
                Index(i + 1, e - 1, at);
                i = e;
                continue;
            }
            names.Clear();
            i = Declares(i, names, ns);
            if (names.Count == 0) { ns.Always.Add(new LibDecl(start, i, section)); continue; }
            Add(ns, names, start, i, section);
        }
    }

    private LibSpace Kid(LibSpace ns, int name, bool inline)
    {
        if (!ns.Kids.TryGetValue(name, out LibSpace? k)) ns.Kids[name] = k = new LibSpace { Name = Names.Name(name), Inline = inline };
        return k;
    }

    private void Add(LibSpace ns, List<int> names, int start, int end, int section)
    {
        if (_dropped.Contains(Tokens[start].Pos)) return;
        var d = new LibDecl(start, end, section);
        if (!_found.TryGetValue(ns, out var all)) _found[ns] = all = [];
        foreach (int n in names)
        {
            if (!all.TryGetValue(n, out var l)) all[n] = l = [];
            if (!l.Contains(d)) l.Add(d);
        }
    }

    private int Declares(int i, List<int> names, LibSpace ns)
    {
        while (Is(i, Kw.Template))
        {
            i = Tokens[i + 1].Kind == Tok.Lt ? Angles(i + 1) : i + 1;
            if (Is(i, Kw.Requires)) i = Constraint(i + 1);
        }
        if (Is(i, Kw.StaticAssert2)) { while (Tokens[i].Kind != Tok.Semi) i++; return i + 1; }
        if (Is(i, Kw.Concept)) { names.Add(Tokens[i + 1].Sym); while (Tokens[i].Kind != Tok.Semi) i = Tokens[i].Kind is Tok.LParen or Tok.LBrace or Tok.LBracket ? Balanced(i) : i + 1; return i + 1; }
        if (Is(i, Kw.Using))
        {
            if (Is(i + 1, Kw.Namespace)) { while (Tokens[i].Kind != Tok.Semi) i++; return i + 1; }
            if (Tokens[i + 2].Kind == Tok.Assign || Tokens[i + 2].Kind == Tok.LBracket) names.Add(Tokens[i + 1].Sym);
            for (; Tokens[i].Kind != Tok.Semi; i++)
            {
                if (Tokens[i].Kind is Tok.LParen or Tok.LBrace) { i = Balanced(i) - 1; continue; }
                if (Is(i, Kw.Operator)) { names.Add(OperatorName(ref i)); i--; continue; }
                if (names.Count == 0 || Tokens[i].Kind == Tok.Comma) if (Tokens[i + 1].Kind is Tok.Semi or Tok.Comma && Tokens[i].Kind == Tok.Ident) names.Add(Tokens[i].Sym);
            }
            return i + 1;
        }
        bool typedef = Is(i, Kw.Typedef), assigned = false, call = false, type = false;
        int name = 0, prev = 0;
        for (; ; i++)
        {
            Token t = Tokens[i];
            switch (t.Kind)
            {
                case Tok.Eof: return i;
                case Tok.Semi:
                    if (name == 0 && prev != 0) name = prev;
                    if (name != 0 && !names.Contains(name)) names.Add(name);
                    return i + 1;
                case Tok.LBracket: i = Balanced(i) - 1; if (name == 0) name = prev; continue;
                case Tok.Lt when prev != 0: i = Angles(i) - 1; continue;
                case Tok.Assign: if (name == 0) name = prev; assigned = true; continue;
                case Tok.Comma: if (name == 0) name = prev; if (name != 0 && !names.Contains(name)) names.Add(name); name = prev = 0; assigned = false; continue;
                case Tok.LParen:
                    if (name == 0 && !assigned)
                    {
                        if (prev == 0 || (typedef && Tokens[i + 1].Kind == Tok.Star) || (Tokens[i + 1].Kind is Tok.Star or Tok.Amp && Tokens[i + 2].Kind == Tok.Ident && Tokens[i + 3].Kind == Tok.RParen && (prev < (int)Kw.CxxCount || Tokens[i + 4].Kind == Tok.LParen)))
                        {
                            // (*name)(...)
                            int e = Balanced(i);
                            for (int k = i; k < e; k++) if (Tokens[k].Kind == Tok.Ident && Tokens[k].Sym >= (int)Kw.CxxCount) { name = Tokens[k].Sym; break; }
                            i = e - 1;
                            continue;
                        }
                        name = prev;
                    }
                    call = true;
                    i = Balanced(i) - 1;
                    continue;
                case Tok.LBrace:
                {
                    int e = Balanced(i);
                    if (assigned || type || (!call && prev != 0)) { if (!type && name == 0) name = prev; i = e - 1; if (type) prev = 0; continue; }
                    // A function's body, unless a member's braces before it.
                    if (Tokens[e].Kind is Tok.Comma or Tok.LBrace) { i = e - 1; continue; }
                    if (name != 0) names.Add(name);
                    return e;
                }
                case Tok.Ident:
                {
                    if (t.Sym is (int)Kw.Requires && !assigned) { i = Constraint(i + 1) - 1; continue; }
                    if (t.Sym is (int)Kw.Decltype or (int)Kw.Noexcept or (int)Kw.Alignas2 or (int)Kw.Attribute or (int)Kw.Typeof2 or (int)Kw.Explicit)
                    {
                        if (Tokens[i + 1].Kind == Tok.LParen) i = Balanced(i + 1) - 1;
                        continue;
                    }
                    if (t.Sym == (int)Kw.Operator)
                    {
                        name = OperatorName(ref i);
                        i--;
                        if (Member(i, out int o, true)) name = o;
                        continue;
                    }
                    if (t.Sym is (int)Kw.Class or (int)Kw.Struct or (int)Kw.Union or (int)Kw.Enum && !assigned)
                    {
                        bool isEnum = t.Sym == (int)Kw.Enum;
                        int j = i + 1;
                        if (isEnum && (Is(j, Kw.Class) || Is(j, Kw.Struct))) j++;
                        while (Tokens[j].Kind == Tok.LBracket) j = Balanced(j);
                        while (Is(j, Kw.Attribute) || Is(j, Kw.Alignas2)) j = Balanced(j + 1);
                        int n = Tokens[j].Kind == Tok.Ident ? Tokens[j++].Sym : 0;
                        while (Tokens[j].Kind == Tok.ColonColon) j += 2;
                        if (Tokens[j].Kind == Tok.Lt) j = Angles(j);
                        if (Tokens[j].Kind == Tok.Ident && Names.Name(Tokens[j].Sym) == "final") j++;
                        if (Tokens[j].Kind is Tok.LBrace or Tok.Colon or Tok.Semi)
                        {
                            if (n != 0) names.Add(n);
                            type = true;
                            while (Tokens[j].Kind is not (Tok.LBrace or Tok.Semi)) j = Tokens[j].Kind == Tok.Lt ? Angles(j) : j + 1;
                            if (isEnum && Tokens[j].Kind == Tok.LBrace)
                                for (int e = Balanced(j) - 1, q = j + 1; q < e;)
                                {
                                    names.Add(Tokens[q].Sym);
                                    while (q < e && Tokens[q].Kind != Tok.Comma) q = Tokens[q].Kind is Tok.LParen or Tok.LBrace or Tok.LBracket ? Balanced(q) : q + 1;
                                    q++;
                                }
                            prev = 0;
                            i = j - 1;
                            continue;
                        }
                        // struct tag name(...)
                        i = j - 1;
                        prev = 0;
                        continue;
                    }
                    if (name != 0 || assigned) continue;
                    if (t.Sym >= (int)Kw.CxxCount)
                    {
                        // An out-of-class member goes under the name of its class.
                        prev = Member(i, out int own, false) ? own : t.Sym;
                        type = false;
                    }
                    else if (t.Sym is not ((int)Kw.Const or (int)Kw.Volatile)) prev = t.Sym < (int)Kw.CxxCount && prev == 0 ? 0 : prev;
                    continue;
                }
                case Tok.Tilde: if (Member(i, out int ow, true)) { prev = ow; } continue;
                default: continue;
            }
        }
    }

    /// <summary>Whether A&lt;..&gt;:: stands before token <paramref name="i"/>; A is what the declaration belongs to.</summary>
    private bool Member(int i, out int owner, bool any)
    {
        owner = 0;
        while (any && Tokens[i].Kind != Tok.ColonColon && i > 0 && Tokens[i].Kind is not (Tok.Ident or Tok.Gt)) i--;
        if (any && Is(i, Kw.Operator)) { }
        bool found = false;
        int k = i;
        while (k > 0 && Tokens[k - 1].Kind == Tok.ColonColon)
        {
            k -= 2;
            if (Tokens[k].Kind == Tok.Gt)
            {
                int d = 0;
                do { if (Tokens[k].Kind == Tok.Gt) d++; else if (Tokens[k].Kind == Tok.Lt) d--; k--; } while (d > 0);
            }
            if (Tokens[k].Kind != Tok.Ident) break;
            owner = Tokens[k].Sym;
            found = true;
        }
        if (!found) return false;
        string n = Names.Name(owner);
        return n is not ("std" or "ranges" or "chrono");
    }

    /// <summary>Past a requires-clause, whose '||' and '&amp;&amp;' join primary expressions.</summary>
    private int Constraint(int i)
    {
        while (true)
        {
            while (Tokens[i].Kind == Tok.Bang) i++;
            if (Is(i, Kw.Requires))
            {
                i++;
                if (Tokens[i].Kind == Tok.LParen) i = Balanced(i);
                i = Balanced(i);
            }
            else if (Tokens[i].Kind == Tok.LParen) i = Balanced(i);
            else
            {
                i++;
                while (true)
                {
                    if (Tokens[i].Kind == Tok.ColonColon) { i += 2; if (Is(i - 1, Kw.Template)) i++; }
                    else if (Tokens[i].Kind == Tok.Lt) i = Angles(i);
                    else break;
                }
            }
            if (Tokens[i].Kind is Tok.AndAnd or Tok.OrOr) { i++; continue; }
            return i;
        }
    }

    private int OperatorName(ref int i)
    {
        i++;
        Token t = Tokens[i];
        string s;
        if (t.Kind == Tok.LParen) { s = "()"; i += 2; }
        else if (t.Kind == Tok.LBracket) { s = "[]"; i += 2; }
        else if (t.Kind == Tok.Str) { s = "\"\"" + Names.Name(t.Sym)[2..]; i++; if (s.Length == 2 && Tokens[i].Kind == Tok.Ident) s += Names.Name(Tokens[i++].Sym); }
        else if (t.Kind == Tok.Ident)
        {
            s = Names.Name(t.Sym);
            i++;
            if (s is "new" or "delete") { if (Tokens[i].Kind == Tok.LBracket) { s += "[]"; i += 2; } }
        }
        else
        {
            s = Encoding.UTF8.GetString(Lexer.Spelling(t.Kind));
            i++;
            if (t.Kind == Tok.Gt && Tokens[i].Kind is Tok.Gt or Tok.Ge && (Tokens[i].Flags & TokFlags.Glued) != 0) { s += Encoding.UTF8.GetString(Lexer.Spelling(Tokens[i].Kind)); i++; }
        }
        return Names.Intern(s is "new" or "delete" or "new[]" or "delete[]" ? "operator " + s : "operator" + s);
    }
}

/// <summary>A namespace's part of the library in one compilation: what is parsed already.</summary>
public sealed class LibraryNames(LibSpace index)
{
    public LibSpace Index { get; } = index;
    private readonly HashSet<int> _done = [];

    public void Load(Parser p, Scope ns, int name)
    {
        if (Index.Of(name) is { Length: > 0 } l && _done.Add(name)) Run(p, ns, name, l, false);
    }

    /// <summary>The same, also when the name is being loaded already: those of its declarations that are not begun.</summary>
    public bool LoadAll(Parser p, Scope ns, int name, bool types = false)
    {
        if (Index.Of(name) is not { Length: > 0 } l) return false;
        if (_done.Add(name)) Run(p, ns, name, l, false);
        else if (_busy.Contains(name)) Run(p, ns, name, l, types);
        else return false;
        return true;
    }

    private readonly HashSet<int> _busy = [];

    private void Run(Parser p, Scope ns, int name, ReadOnlyMemory<LibDecl> l, bool again)
    {
        bool first = _busy.Add(name);
        try { p.LoadLibrary(ns, name, l, again); }
        finally { if (first) _busy.Remove(name); }
    }
}

public sealed partial class Parser
{
    private Token[]? _libTokens;
    private TokenStore _libStore = null!;
    private bool[] _shown = [], _gated = [];    // by section
    private readonly HashSet<LibDecl> _loadedDecls = [], _again = [];

    /// <summary>What C++ wants of the tokens: '>>' as two, and the operators that are words.</summary>
    public static Token[] ForCxx(Token[] t, Support.Interner names)
    {
        var words = new Dictionary<int, Tok>
        {
            [names.Intern("and")] = Tok.AndAnd, [names.Intern("or")] = Tok.OrOr, [names.Intern("not")] = Tok.Bang, [names.Intern("xor")] = Tok.Caret,
            [names.Intern("bitand")] = Tok.Amp, [names.Intern("bitor")] = Tok.Pipe, [names.Intern("compl")] = Tok.Tilde, [names.Intern("and_eq")] = Tok.AmpEq,
            [names.Intern("or_eq")] = Tok.PipeEq, [names.Intern("xor_eq")] = Tok.CaretEq, [names.Intern("not_eq")] = Tok.Ne,
        };
        int extra = 0;
        foreach (Token x in t) if (x.Kind is Tok.Shr or Tok.ShrEq) extra++;
        var o = new Token[t.Length + extra];
        int n = 0;
        foreach (Token x in t)
        {
            Token y = x;
            if (x.Kind is Tok.Shr or Tok.ShrEq)
            {
                y.Kind = Tok.Gt;
                o[n++] = y;
                y.Kind = x.Kind == Tok.Shr ? Tok.Gt : Tok.Ge;
                y.Flags = TokFlags.Glued;
                y.Pos++;
            }
            else if (x.Kind == Tok.Ident && words.TryGetValue(x.Sym, out Tok w)) y.Kind = w;
            o[n++] = y;
        }
        return o;
    }

    private readonly Dictionary<Scope, HashSet<string>> _wanted = [];       // by unit: the headers it includes
    private Scope? _libraryOf;                                              // the unit whose headers say what is hidden

    /// <summary>A body that is read after its file: the library is again as that file sees it.</summary>
    private void LibraryFor(Scope? s)
    {
        while (s != null && !_wanted.ContainsKey(s)) s = s.Parent;
        if (s == null || s == _libraryOf) return;
        _libraryOf = _global = s;               // (where "::" looks)
        Spot p = Save();
        StartLibrary(_wanted[s]);
        Restore(p);
    }

    private void StartLibrary(HashSet<string> headers)
    {
        Library lib = Ftlc.Front.Library.Instance;
        _libTokens = lib.Tokens;
        _libStore = lib.Store;
        _shown = new bool[lib.Sections.Count];
        bool all = headers.Contains("&all");
        _gated = new bool[_shown.Length];
        for (int k = 0; k < _shown.Length; k++)
        {
            bool on = all, gated = false;
            foreach (string s in lib.Sections[k])
            {
                if (s == "*") on = true;
                else if (s[0] == '&') gated |= !headers.Contains(s);
                else if (s[0] != '?' && headers.Contains(s)) on = true;
            }
            _shown[k] = on && !gated;
            _gated[k] = gated;
        }
        Attach(_std, lib.Std);
        Scope ranges = NewSpace(_std, N("ranges"), false), views = NewSpace(_std, N("views"), false);
        ranges.Prefix = "__ranges_";
        views.Prefix = "__views_";
        ranges.Put(N("views"), new Sym { Kind = SK.Namespace, Ns = views });
        Attach(_root, lib.Global);
    }

    private void Attach(Scope s, LibSpace x)
    {
        s.Lazy = new LibraryNames(x);
        foreach (var (name, k) in x.Kids)
        {
            Scope c = NewSpace(s, name, k.Inline);
            Attach(c, k);
        }
        foreach (LibDecl d in x.Always) if (!_gated[d.Section]) { _libStore.Need(d.Start, d.End); At(new Src(_libTokens, d.Start), s, () => { TopDecl(); return 0; }); }
    }

    private Scope NewSpace(Scope parent, int name, bool inline)
    {
        if (parent.Find(name) is { Kind: SK.Namespace } old) return old.Ns!;
        var s = new Scope(ScopeKind.Namespace, parent) { Name = name == 0 ? "" : _names.Name(name), Inline = inline };
        if (inline) (parent.InlineKids ??= []).Add(s);
        parent.Put(name == 0 ? -1 - (parent.Map?.Count ?? 0) : name, new Sym { Kind = SK.Namespace, Ns = s, User = !_lib });
        return s;
    }

    /// <summary>Parses the declarations of a name of the library, in their order.</summary>
    internal void LoadLibrary(Scope ns, int name, ReadOnlyMemory<LibDecl> decls, bool again)
    {
        bool shown = false, any = false, named = false;
        Spot p = Save();
        try
        {
            _unevaluated = 0;
            _pat = false;
            _this = null;
            _noGt = false;
            _runtime = false;
            _fn = null;
            _state = null;
            foreach (LibDecl d in decls.Span)
            {
                if (_gated[d.Section]) continue;
                _libStore.Need(d.Start, d.End);
                // hash<path> matters to who has path.
                if (!_shown[d.Section] && d.Section != decls.Span[0].Section && _libTokens![d.Start].Sym == (int)Kw.Template && _libTokens[d.Start + 2].Kind == Tok.Gt) continue;
                shown |= _shown[d.Section];
                named |= _shown[d.Section] && !Ftlc.Front.Library.Instance.Sections[d.Section].Contains("*");
                any = true;
                // A type's name that its own declaration leads to is declared twice; that does no harm.
                if (!_loadedDecls.Add(d) && !(again && ns.Find(name) == null && _again.Add(d) && _libTokens![d.Start].Sym is (int)Kw.Typedef or (int)Kw.Using)) continue;
                GoTo(new Src(_libTokens, d.Start), ns);
                _lib = true;
                while (_i < d.End && !(K == Tok.Semi && _i == d.End - 1)) TopDecl();
            }
        }
        finally { Restore(p); }
        if (any && ns.Find(name) is { User: false } s) { s.Soft = !named; s.Hidden = !shown; }       // of the file at hand
    }
}
