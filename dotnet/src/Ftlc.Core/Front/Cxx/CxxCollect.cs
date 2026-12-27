using System.Text;
using Ftlc.Plugins;
using Ftlc.Support;

namespace Ftlc.Front;

// The tables of __collect(plugin::attribute). Which declarations have the attribute is looked up at the end of each file: by the
// place of their names. After the last file the plugins write the entries, which are parsed where a table is used first, so that
// all names there have the types which that file knows; what it does not declare itself is declared for it. (src/plugin/view.cpp,
// collect.cpp: there all files share one table of symbols.)
public sealed partial class Parser
{
    private sealed record MarkedDecl(Decl D, Scope Unit, Func? F, Var? V, CType? Ty, bool Internal);

    /// <summary>Not at -c: then the tables are made at the link.</summary>
    public bool MakeTables { get; set; } = true;
    private readonly List<MarkedDecl> _marked = [];
    private readonly Dictionary<Scope, HashSet<string>> _unitHeaders = [];
    /// <summary>Gets a line for each table: --plugin-trace.</summary>
    public Action<string>? PluginTrace { get; set; }

    private void Complain(CompileError e)
    {
        if (Engine == null) throw e;
        Engine.Error(e.Diagnostic);
    }

    private SourcePlace PlaceOf(int pos)
    {
        Place p = _map.At(pos);
        return new SourcePlace(p.File, p.Line, p.Column, pos);
    }

    // ---- at the end of a file: what has an attribute ----

    private sealed class Entity { public Func? F; public Var? V; public CType? Ty, Of; public Field? Fld; public required string Name; public required Scope In; }

    private void FindMarks(HashSet<string> headers)
    {
        _unitHeaders[_global] = headers;
        Dictionary<(int, int), Entity>? at = null;
        ILookup<int, Entity>? named = null;
        var decls = new Dictionary<object, Decl>();
        var fields = new Dictionary<Field, List<PluginAttribute>>();
        var found = new List<(Entity E, List<PluginAttribute> A)>();
        for (int k = 0; k + 1 < _t.Length; k++)
        {
            if (_t[k].Kind != Tok.LBracket || _t[k + 1].Kind != Tok.LBracket) continue;
            List<(Plugin P, string Name, int At, int From, int To)> marks = [];
            int j = k + 2;
            for (; j + 2 < _t.Length && _t[j].Kind != Tok.RBracket; j++)
            {
                if (_t[j].Kind == Tok.Ident && _t[j + 1].Kind == Tok.ColonColon && _t[j - 1].Kind is Tok.LBracket or Tok.Comma && _t[j + 2].Kind == Tok.Ident)
                {
                    (string p, string a) = (_names.Name(_t[j].Sym), _names.Name(_t[j + 2].Sym));
                    int start = j;
                    j += 2;
                    int end = _t[j + 1].Kind == Tok.LParen ? Closing(j + 1) : j;
                    if (Plugin.All.FirstOrDefault(x => x.Name == p) is { } plugin && plugin.Collects.Any(c => c.Attribute == a)) marks.Add((plugin, a, start, j + 2, end));
                    j = end;
                }
                else if (_t[j].Kind is Tok.LParen or Tok.LBracket or Tok.LBrace) j = Closing(j);
            }
            if (marks.Count == 0) { k++; continue; }
            if (at == null)
            {
                at = [];
                Entities(_global, at, []);
                named = at.Values.Distinct().ToLookup(e => N(e.Name));
            }
            Entity? target = MarkedBy(k, j + 2, at, named!, out int name);
            if (target == null)
            {
                Complain(Err(_t[marks[0].At].Pos, $"plugin attribute '{marks[0].P.Name}::{marks[0].Name}': the declaration of {(name > 0 ? $"'{_names.Name(name)}'" : "what it is for")} was not found"));
                k = j;
                continue;
            }
            var list = new List<PluginAttribute>();
            foreach (var m in marks)
                if (Arguments(m.P, m.Name, m.From, m.To, target.In) is { } values) list.Add(new PluginAttribute(m.P.Name, m.Name, values, PlaceOf(_t[m.At].Pos)));
            if (target.Fld != null) { if (!fields.TryAdd(target.Fld, list)) fields[target.Fld].AddRange(list); }
            else found.Add((target, list));
            k = j;
        }
        foreach (var (e, list) in found)
        {
            object key = (object?)e.F ?? (object?)e.V ?? e.Ty!.Unq;
            if (!decls.TryGetValue(key, out Decl? d))
            {
                decls.Add(key, d = View(e, fields));
                _marked.Add(new MarkedDecl(d, _global, e.F, e.V, e.Ty, IsInternal(e)));
            }
            d.Attributes.AddRange(list);
        }
    }

    /// <summary>The token that closes the bracket.</summary>
    private int Closing(int k)
    {
        for (int d = 0; k < _t.Length - 1; k++)
        {
            if (_t[k].Kind is Tok.LParen or Tok.LBracket or Tok.LBrace) d++;
            else if (_t[k].Kind is Tok.RParen or Tok.RBracket or Tok.RBrace && --d == 0) return k;
        }
        return k;
    }

    private void Entities(Scope s, Dictionary<(int, int), Entity> all, HashSet<Scope> seen)
    {
        if (!seen.Add(s) || s.Map == null) return;
        void Add(int pos, int name, Entity e) => all.TryAdd((pos, name), e);
        void Class(CType c, string name)
        {
            if (c.Struct?.X is not { Tmpl: null, Lambda: false } x || !seen.Add(x.Scope)) return;
            seen.Remove(x.Scope);
            Add(x.Pos, N(name), new Entity { Ty = c.Unq, Name = name, In = s });
            foreach (Field f in c.Struct.Fields)
                if (f is { Name: not 0, X: { } fx }) Add(fx.Pos, f.Name, new Entity { Fld = f, Of = c, Name = _names.Name(f.Name), In = x.Scope });
            Entities(x.Scope, all, seen);
        }
        foreach (Sym y in s.Map.Values.ToArray())
        {
            if (y.Using) continue;
            string name = _names.Name(y.Name);
            foreach (Func f in y.Fns ?? []) if (f.X is { Tmpl: null }) Add(f.Pos, y.Name, new Entity { F = f, Name = name, In = s });
            if (y.V is { } v) Add(v.Pos, y.Name, new Entity { V = v, Name = name, In = s });
            if (y.Kind == SK.Namespace && y.Ns != null && y.Ns.Parent == s) Entities(y.Ns, all, seen);
            foreach (CType? t in (ReadOnlySpan<CType?>)[y.Kind is SK.Type or SK.Tag ? y.Ty : null, y.Tag])
                if (t is { Enum: { } e } && e.Name == name) Add(-y.Name, y.Name, new Entity { Ty = t.Unq, Name = name, In = s });
                else if (t is { Kind: TypeKind.Struct, Struct: { } d } && d.Name == name) Class(t, name);
        }
    }

    /// <summary>What the attribute between two tokens belongs to.</summary>
    private Entity? MarkedBy(int open, int next, Dictionary<(int, int), Entity> at, ILookup<int, Entity> named, out int name)
    {
        name = 0;
        // int f [[a::b]] ();
        if (open > 0 && _t[open - 1].Kind == Tok.Ident && at.TryGetValue((_t[open - 1].Pos, _t[open - 1].Sym), out Entity? e)) return e;
        // struct [[a::b]] s {...};
        if (open > 0 && KwAt(open - 1) is Kw.Struct or Kw.Class or Kw.Union or Kw.Enum)
        {
            bool isEnum = KwAt(open - 1) == Kw.Enum || open > 1 && KwAt(open - 2) == Kw.Enum;
            while (_t[next].Kind == Tok.LBracket) next = Closing(next) + 1;
            if (_t[next].Kind != Tok.Ident) return null;
            name = _t[next].Sym;
            return at.TryGetValue((isEnum ? -name : _t[next].Pos, name), out e) ? e : named[name].FirstOrDefault(x => x.Ty != null);
        }
        int first = 0;
        for (int k = next; k < _t.Length - 1; k++)
        {
            if (_t[k].Kind == Tok.Ident)
            {
                if (at.TryGetValue((_t[k].Pos, _t[k].Sym), out e)) return e;
                if (first == 0 && _t[k + 1].Kind is Tok.LParen or Tok.Semi or Tok.Assign or Tok.LBrace or Tok.Comma && !(_t[k + 1].Kind == Tok.LParen && KwAt(k) != 0)) first = _t[k].Sym;
            }
            if (_t[k].Kind is Tok.Semi or Tok.LBrace or Tok.Assign) break;
            if (_t[k].Kind == Tok.LBracket) k = Closing(k);
        }
        // It was declared before, elsewhere.
        name = first;
        if (first == 0) return null;
        Entity[] same = [.. named[first].Where(x => x.Ty == null)];
        return same.Length == 1 ? same[0] : null;
    }

    private List<AttributeValue>? Arguments(Plugin p, string name, int from, int to, Scope scope)
    {
        var values = new List<AttributeValue>();
        for (int k = from; k < to;)
        {
            int e = k;
            bool text = true;
            for (int d = 0; e < to && (d > 0 || _t[e].Kind != Tok.Comma); e++)
            {
                text &= _t[e].Kind == Tok.Str;
                d += _t[e].Kind is Tok.LParen or Tok.LBracket or Tok.LBrace ? 1 : _t[e].Kind is Tok.RParen or Tok.RBracket or Tok.RBrace ? -1 : 0;
            }
            SourcePlace place = PlaceOf(_t[k].Pos);
            byte[] bytes = [];
            if (text)
            {
                var all = new List<byte>();
                for (int j = k; j < e; j++) Literals.DecodeString(_names.Bytes(_t[j].Sym), 1, all);
                bytes = [.. all];
            }
            Token[] own = [.. _t.AsSpan(k, e - k), _t[^1]];
            try
            {
                Const c = default;
                CType t = CType.Int;
                byte[]? s = null;
                At(new Src(own, 0), scope, () =>
                {
                    _unevaluated++;
                    Expr x = XConditional();
                    _unevaluated--;
                    if (K != Tok.Eof) throw Err("expected ','");
                    if (text) { s = bytes; return 0; }
                    x = XRvalue(x);
                    t = x.Ty;
                    if (!t.IsArith && t.Enum == null || !ConstEval(x, out c) || c.IsAddress) throw NotConst(x.Pos);
                    return 0;
                });
                values.Add(s != null ? new AttributeValue(ValueKind.String, 0, 0, Encoding.UTF8.GetString(s), place)
                    : new AttributeValue(t.IsFloat ? ValueKind.Float : t.Kind == TypeKind.Bool ? ValueKind.Bool : ValueKind.Int, c.I, t.IsFloat ? c.F : 0, "", place));
            }
            catch (CompileError)
            {
                Complain(Err(place.Pos, $"the argument of plugin attribute '{p.Name}::{name}' is not a constant expression"));
                return null;
            }
            k = e + 1;
        }
        return values;
    }

    // ---- what a plugin sees ----

    private static bool IsInternal(Entity e)
    {
        if (e.F is { Static: true, X.Cls: null } || e.V is { Static: true, X.Cls: null } || e.V is { X: { Cls: null, Inline: false, Extern: false } } v && v.Ty.Const) return true;
        for (Scope? s = e.In; s != null; s = s.Parent) if (s is { Kind: ScopeKind.Namespace, Root: false, Name: "" }) return true;
        return false;
    }

    private Decl View(Entity e, Dictionary<Field, List<PluginAttribute>> fields)
    {
        string qualified = ScopeText(e.In) + e.Name;
        if (e.F is { } f)
        {
            FuncInfo x = f.X!;
            return new Decl
            {
                Kind = DeclKind.Function, Name = e.Name, Qualified = qualified, Place = PlaceOf(f.Pos), Type = View(f.Ty.Base!),
                Parameters = [.. f.Ty.Params.Select((t, k) => new ParameterView(k < f.Params.Count && f.Params.Count == f.Ty.Params.Length ? f.Params[k].Name : "", View(t)))],
                IsMethod = x.Cls != null, IsStatic = f.Static || x.Static, IsVirtual = x.Virtual, IsConstexpr = x.Constexpr, HasBody = f.HasBody || x.Body.Has,
                IsConst = ((x.CallTy?.X?.FnQ ?? f.Ty.X?.FnQ ?? 0) & Quals.Const) != 0, IsNoexcept = f.Ty.X?.NoThrow ?? false,
            };
        }
        if (e.V is { } v)
            return new Decl { Kind = DeclKind.Variable, Name = e.Name, Qualified = qualified, Place = PlaceOf(v.Pos), Type = View(v.Ty), IsStatic = v.Static, IsConstexpr = v.X?.Constexpr ?? false, HasBody = v.Defined };
        CType t = e.Ty!;
        if (t.Enum is { } n)
            return new Decl { Kind = DeclKind.Enum, Name = e.Name, Qualified = qualified, Place = PlaceOf(0), Type = View(t), Enumerators = [.. n.Values.Select(m => new EnumeratorView(m.Name, m.Value))] };
        ClassInfo c = Info(t);
        return new Decl
        {
            Kind = DeclKind.Class, Name = e.Name, Qualified = qualified, Place = PlaceOf(c.Pos), Type = View(t), Bases = [.. c.Bases.Select(b => View(b.Ty))],
            Fields = [.. t.Struct!.Fields.Where(m => m is { Name: not 0, X: not { IsBase: true } and not { IsVptr: true } }).Select(m => new FieldView(_names.Name(m.Name), View(m.Ty), m.Offset, m.BitWidth, fields.GetValueOrDefault(m) ?? []))],
        };
    }

    private static TypeView View(CType t)
    {
        TypeViewKind k = t.Enum != null ? TypeViewKind.Enum : t.Kind switch
        {
            TypeKind.Void => TypeViewKind.Void, TypeKind.Bool => TypeViewKind.Bool,
            TypeKind.Char or TypeKind.SChar or TypeKind.UChar or TypeKind.WChar or TypeKind.Char8 or TypeKind.Char16 or TypeKind.Char32 => TypeViewKind.Char,
            TypeKind.Ptr => TypeViewKind.Pointer, TypeKind.Ref or TypeKind.RRef => TypeViewKind.Reference, TypeKind.Array => TypeViewKind.Array,
            TypeKind.Func => TypeViewKind.Function, TypeKind.Struct => TypeViewKind.Class, TypeKind.NullPtr => TypeViewKind.Nullptr,
            _ => t.IsInteger ? TypeViewKind.Int : t.IsFloat ? TypeViewKind.Float : TypeViewKind.Other,
        };
        bool sized = k is not (TypeViewKind.Void or TypeViewKind.Reference or TypeViewKind.Function) && t.IsComplete;
        return new TypeView(k, TypeText(t), sized ? t.Size : 0, sized ? t.Align : 0)
        {
            IsConst = t.Const, IsUnsigned = t.IsInteger && t.IsUnsigned, Count = k == TypeViewKind.Array ? t.Count : -1,
            Base = t.Enum != null ? View(t.Enum.Under) : k is TypeViewKind.Pointer or TypeViewKind.Reference or TypeViewKind.Array or TypeViewKind.Function ? View(t.Base!) : null,
        };
    }

    // ---- after the last file ----

    /// <summary>The tables: the plugins write them, and they are parsed.</summary>
    private void Collect()
    {
        var program = new ProgramView();
        var known = new Dictionary<string, Decl>();
        var all = new List<MarkedDecl>();
        foreach (MarkedDecl m in _marked)
        {
            // What a header declares is there once for each file.
            string key = m.D.Kind + " " + m.D.Qualified + "(" + string.Join(", ", m.D.Parameters.Select(p => p.Type.Name)) + (m.D.IsConst ? ") const" : ")") + (m.Internal ? _roots[m.Unit].ToString() : "");
            if (!known.TryAdd(key, m.D)) continue;
            program.Decls.Add(m.D);
            all.Add(m);
        }
        foreach (Plugin p in Plugin.All)
            foreach (var (attribute, entry) in p.Collects)
            {
                int table = N(Plugin.Table(p.Name, attribute));
                Scope? home = _unitHeaders.Keys.FirstOrDefault(g => g.Find(table) != null);
                var marked = all.FindAll(m => m.D.Attribute(p.Name, attribute) != null);
                if (home == null && marked.Count == 0) continue;
                bool bad = false;
                foreach (MarkedDecl m in marked.Where(m => m.Internal))
                {
                    bad = true;
                    Complain(Err(m.D.Attribute(p.Name, attribute)!.Place.Pos, $"'[[{p.Name}::{attribute}]]' on '{m.D.Name}', which has internal linkage: '__collect' builds its table for the whole program, which cannot name it")
                        .Help("give it external linkage: not 'static', not a namespace-scope 'const' variable, not in an unnamed namespace"));
                }
                if (bad) continue;
                int at = home?.Find(table)!.V?.Pos ?? marked[0].D.Attribute(p.Name, attribute)!.Place.Pos;
                var o = new Code();
                try { p.Collect(program, attribute, o); }
                catch (PluginError e) { Complain(Err(e.Place?.Pos ?? at, e.Message)); continue; }
                foreach (var (place, w) in o.PlacedWarnings) Engine?.PluginWarning(p.Name, new Diagnostic(place.Pos, w));
                foreach (var (_, w) in o.Warnings) Engine?.PluginWarning(p.Name, new Diagnostic(at, w));
                if (home == null)
                {
                    PluginTrace?.Invoke($"plugin {p.Name}: collect {attribute} ({marked.Count} marked): not used by '__collect'");
                    continue;
                }
                string text = Table(o, entry, Plugin.Table(p.Name, attribute));
                PluginTrace?.Invoke($"plugin {p.Name}: collect {attribute} ({marked.Count} marked) -> {text.TrimEnd()}");
                ParseTable(home, $"<plugin {p.Name}: collect {attribute}>", Known(home, marked) + text);
            }
    }

    private static string Table(Code o, string entry, string table)
    {
        string entries = o.Show(_ => throw new PluginError(PluginError.AtCall, "a collector has no input to copy"));
        bool empty = entries.AsSpan().IndexOfAnyExcept(" \t\r\n,") < 0;
        return o.Declarations + "\n" + (empty ? "" : $"static constexpr {entry} {table}_data[] = {{{entries}\n}};\n") + $"extern constexpr ::std::span<const {entry}> {table}{(empty ? "{}" : $"{{{table}_data}}")};\n";
    }

    /// <summary>Declares in a file what others have: classes are theirs, the rest is declared again.</summary>
    private string Known(Scope home, List<MarkedDecl> marked)
    {
        var o = new StringBuilder();
        foreach (MarkedDecl m in marked)
        {
            if (m.Unit == home) continue;
            Scope? cls = null;
            for (Scope? s = m.Ty != null ? Owner(m.Ty) : (m.F?.X!.Cls ?? m.V?.X?.Cls) is { } c ? Info(c).Scope.Parent : null; s != null && s.Kind != ScopeKind.Namespace; s = s.Parent) cls = s;
            foreach (CType t in (IEnumerable<CType>)[.. m.F == null ? [] : (IEnumerable<CType>)[m.F.Ty], .. m.V == null ? [] : (IEnumerable<CType>)[m.V.Ty], .. m.Ty == null ? [] : (IEnumerable<CType>)[m.Ty], .. (m.F?.X!.Cls ?? m.V?.X?.Cls) is { } k ? (IEnumerable<CType>)[k] : []])
                Lend(home, t);
            if (m.Ty != null || m.F?.X!.Cls != null || m.V?.X?.Cls != null) continue;
            Scope space = m.F != null ? m.F.X!.Scope.Space : m.V!.X?.Home ?? m.Unit;
            var path = new List<Scope>();
            for (Scope? s = space; s is { Root: false }; s = s.Parent) path.Insert(0, s);
            foreach (Scope s in path) o.Append(s.Inline ? "inline namespace " : "namespace ").Append(s.Name).Append(" { ");
            if (m.F is { } f) o.Append(f.X!.CLinkage ? "extern \"C\" " : "").Append(Around(f.Ty, m.D.Name));
            else o.Append("extern ").Append(Around(m.V!.Ty, m.D.Name));
            o.Append(';').Append(' ').Append('}', path.Count).Append('\n');
        }
        return o.ToString();
    }

    private static Scope? Owner(CType t) => t.Enum != null ? t.Enum.Outer : Info(t).Scope.Parent;

    /// <summary>Puts the classes and enumerations that a type names where a file does not declare them itself.</summary>
    private void Lend(Scope home, CType t)
    {
        foreach (CType p in t.Params) Lend(home, p);
        if (t.Base != null) Lend(home, t.Base);
        if (t.X?.Class is { } mp) Lend(home, mp);
        if (t.Enum == null && t.Struct?.X == null) return;
        if (t.Struct?.X is { Tmpl: { } from } inst)
        {
            foreach (TArg a in inst.Args) if (a.Ty != null) Lend(home, a.Ty);
            if (!from.Lib) Lend(home, from.Scope, from.Name, from.Scope.Find(from.Name));
            return;
        }
        // The outermost class has the others.
        Scope? s = Owner(t);
        string name = t.Enum?.Name ?? t.Struct!.Name;
        while (s is { Kind: ScopeKind.Class }) { ClassInfo outer = Info(s.Cls!); (name, s) = (s.Cls!.Struct!.Name, outer.Scope.Parent); }
        if (s is { Kind: ScopeKind.Namespace } && s.Find(N(name)) is { } y) Lend(home, s, N(name), y);
    }

    private void Lend(Scope home, Scope from, int name, Sym? y)
    {
        if (y is not { User: true }) return;
        var path = new List<Scope>();
        Scope? s = from.Space;
        for (; s is { Root: false }; s = s.Parent) path.Insert(0, s);
        if (s == home || s == _root) return;
        Scope to = home;
        foreach (Scope p in path) to = NewSpace(to, N(p.Name), p.Inline);
        if (to.Find(name) == null) to.Put(name, new Sym { Kind = y.Kind, Ty = y.Ty, T = y.T, Tag = y.Tag, User = true });
    }

    // A table may name functions that only another file declares, with that file's types.
    [ThreadStatic] private static bool _oneProgram;

    /// <summary>While a table is read: whether two classes or enumerations of different files are one by their names.</summary>
    private static bool SameInProgram(CType a, CType b) => _oneProgram && (a.Enum == null) == (b.Enum == null) && a.Struct?.X is { Lambda: true } == b.Struct?.X is { Lambda: true }
        && TypeText(a) is var t && t == TypeText(b) && !t.Contains('{') && !t.Contains("<unnamed");

    private void ParseTable(Scope home, string name, string text)
    {
        SourceFile f = _map.Add(name, Encoding.UTF8.GetBytes(text), cxx: true);
        f.System = true;
        _cxx = true;
        Token[] tokens = ForCxx(Lexer.Lex(f, _names, _map, true), _names);
        StartLibrary(_unitHeaders[home]);
        _scope = _global = home;
        (_t, _i, _lib, _runtime, _pack) = (tokens, 0, false, false, 0);
        try
        {
            _oneProgram = true;
            while (K != Tok.Eof) GuardedX(null);
        }
        finally { _oneProgram = false; }
        Drain();
        _poison.Clear();
    }
}
