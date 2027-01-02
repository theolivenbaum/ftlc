using System.Globalization;

namespace Ftlc.Front;

/// <summary>Joins the files of a program: what has external linkage is one thing in all of them.</summary>
public sealed partial class Parser
{
    /// <summary>
    /// The names by which two files mean the same thing: those of the language's texts, where a type that has no name for
    /// other files (of an unnamed namespace, of a function, a lambda's) gets one that is its own. In an inline function such
    /// a type is again the same in all files: there its number or place is part of the name.
    /// </summary>
    private sealed class LinkKeys(Parser p)
    {
        [ThreadStatic] public static LinkKeys? On;

        private readonly Dictionary<object, string> _own = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, object> _taken = [];
        private readonly Dictionary<Func, string> _funcs = [];

        /// <summary>What to add to the name of this class.</summary>
        public string Of(CType t, ClassInfo x)
        {
            if (!x.Lambda && !x.Local && x.Name != 0) return "";
            if (_own.TryGetValue(x, out string? s)) return s;
            _own[x] = "@";      // while its function's name is made
            _open++;
            try { return Found(x); }
            finally { _open--; }
        }

        private int _open;
        /// <summary>Names of classes: those of templates are long, and parts of each other.</summary>
        private readonly Dictionary<ClassInfo, string> _texts = new(ReferenceEqualityComparer.Instance);
        public string? Text(ClassInfo x) => _texts.GetValueOrDefault(x);
        public void Keep(ClassInfo x, string s) { if (_open == 0 && x.Laid) _texts[x] = s; }

        private string Found(ClassInfo x)
        {
            string s;
            if (x.LambdaIn is { } f && f != p._initFn && Shared(f) && p._map.At(x.Pos) is { Line: > 0 } at)
            {
                s = x.Lambda && x.Order > 0 ? $"@{x.Order}[{Of(f)}]" : $"@{at.Line}:{at.Column}[{Of(f)}]";
                if (_taken.TryAdd(p._map.Describe(x.Pos) + "#" + UnitOf(x.Scope) + s, x)) return _own[x] = s;
            }
            return _own[x] = Next();
        }

        /// <summary>Of an unnamed namespace, or of a file.</summary>
        public string Of(object only) => _own.TryGetValue(only, out string? s) ? s : _own[only] = Next();

        private string Next() => "@" + _own.Count.ToString(CultureInfo.InvariantCulture);

        private int UnitOf(Scope s)
        {
            for (Scope? at = s; at != null; at = at.Parent) if (p._roots.TryGetValue(at, out int k)) return k;
            return 0;
        }

        /// <summary>Whether the function is the same one in all files that have it.</summary>
        private static bool Shared(Func f) => (!f.Static || f.X?.Cls != null) && f.X is { Make: null } x && (f.Inline || x.InClass || x.Tmpl != null || x.Constexpr || x.Cls != null && (Info(x.Cls).Lambda || Info(x.Cls).Tmpl != null));

        public string Of(Func f)
        {
            if (f.X is not { CLinkage: false } x) return f.LinkName;
            if (_funcs.TryGetValue(f, out string? s)) return s;
            LinkKeys? old = On;
            On = this;
            var b = new System.Text.StringBuilder(x.Cls != null ? TypeText(x.Cls.Unq) + "::" : ScopeText(x.Tmpl != null ? x.Tmpl.Scope : x.Scope.Space)).Append(f.Name);
            if (x.Conv) b.Append(' ').Append(TypeText(f.Ty.Base!));     // operator int and operator bool are two
            if (x.Args != null) b.Append(ArgsText(x.Args));
            b.Append('(').AppendJoin(",", f.Ty.Params.Select(TypeText)).Append(f.Ty.Variadic ? "...)" : ")");
            if (f.Ty.X is { } q && (q.FnQ != 0 || q.FnRef != 0)) b.Append((int)q.FnQ).Append(q.FnRef);
            if (x.Static) b.Append('s');
            if (x.ReqAt.Has) b.Append(" requires ").Append(p.ReqKey(x.ReqAt));      // V(const V&) requires A; V(const V&) requires (!A);
            On = old;
            return _funcs[f] = b.ToString();
        }

        /// <summary>A value among template arguments: what two files must agree on, to the last bit.</summary>
        public string Of(TArg a)
        {
            CType t = a.VTy!;
            string s = a.C.Fn is { } f ? "&" + Of(f) + (f.Static && f.X?.Cls == null ? Of((object)f) : "") + "+" : "";
            if (a.C.Base is not { } v) return TypeText(t) + s + a.C.I + (t.IsFloat ? ":" + BitConverter.DoubleToInt64Bits(a.C.F).ToString("x", CultureInfo.InvariantCulture) + a.C.L : t.Is128 ? ":" + a.C.Hi : "");
            return TypeText(t) + (t.Kind == TypeKind.Struct ? Contents(v) : Target(v) + "+" + a.C.I);
        }

        private string Target(Var v) => v.IsString ? Contents(v) : "&" + Of(v) + (v.Static && v.X?.Cls == null ? Of((object)v) : "");

        private string Contents(Var v)
        {
            var b = new System.Text.StringBuilder("{").Append(v.Data == null ? "" : Convert.ToHexString(v.Data));
            foreach (Reloc r in v.Relocs) b.Append(CultureInfo.InvariantCulture, $",{r.Offset}:").Append(r.Target != null ? Target(r.Target) : r.Fn != null ? "&" + Of(r.Fn) + (r.Fn.Static && r.Fn.X?.Cls == null ? Of((object)r.Fn) : "") : "").Append(CultureInfo.InvariantCulture, $"+{r.Addend}");
            return b.Append('}').ToString();
        }

        public string Of(Var v)
        {
            if (v.X is not { } x) return v.LinkName;
            LinkKeys? old = On;
            On = this;
            string s = (x.Cls != null ? TypeText(x.Cls.Unq) + "::" : ScopeText(x.Tmpl != null ? x.Tmpl.Scope : x.Home?.Space)) + v.Name + (x.Args != null ? ArgsText(x.Args) : "");
            On = old;
            return s;
        }
    }

    private readonly Dictionary<Scope, int> _roots = [];
    private readonly Dictionary<Stmt, Var> _initOf = [];

    private static bool OutsideLinkage(Var v) => v.X is not { } x ? !v.Static : x.Owner == null && (x.Cls != null || x.Tmpl != null || x.Decl != null);

    /// <summary>An instance for a class that its file does not define.</summary>
    private static bool Unfinished(Func f) => f.X is { } x && (x.Args != null && Array.Exists(x.Args, Unfinished) || x.Cls is { } c && Info(c).Tmpl != null && Array.Exists(Info(c).Args, Unfinished));

    private static bool Unfinished(TArg a)
    {
        if (a.Pack != null) return Array.Exists(a.Pack, Unfinished);
        CType? t = a.Ty;
        while (t?.Base != null) t = t.Base;
        if (t is not { Kind: TypeKind.Struct }) return false;
        ClassInfo x = Info(t);
        return x.Tmpl != null ? Array.Exists(x.Args, Unfinished) : !x.Laid && !x.Completing && !x.Body.Has;
    }

    /// <summary>A definition that the program may have only once.</summary>
    private static bool Single(Func f) => f is { Inline: false, Weak: false } && f.X is not { } x
        || f is { Inline: false, Weak: false, X: { InClass: false, Constexpr: false, Tmpl: null, Synth: Synth.None or Synth.Body, Make: null, Defaulted: false } y } && (y.Cls == null || Info(y.Cls) is { Lambda: false, Tmpl: null });

    private static bool Single(Var v) => !v.Weak && !v.Common && (v.X is not { } x || !x.Inline && !x.Constexpr && x.Tmpl == null && (x.Cls == null || Info(x.Cls).Tmpl == null));

    /// <summary>Functions and variables that one file declares and another defines, and those that several define alike.</summary>
    private void LinkUnits()
    {
        var keys = new LinkKeys(this);
        var defs = new Dictionary<string, Func>();
        var vars = new Dictionary<string, Var>();
        var users = new Dictionary<Func, List<Func>>();     // the functions that stand for this one
        int nf = 0, nv = 0;
        bool several = _unit > 1;
        LinkContracts();
        // What is bound may need more, which is bound in turn.
        do
        {
            if (!several) { Wanted(); goto Bind; }
            for (; nf < _prog.Funcs.Count; nf++)
            {
                Func f = _prog.Funcs[nf];
                if (!DefinesFunc(f) || defs.TryAdd(keys.Of(f), f)) continue;
                Func d = defs[keys.Of(f)];
                if (f.X == null && d.X == null || d == f) continue;
                if (Single(f) && Single(d)) { Twice(f.Pos, Pretty(f), d.Pos); continue; }
                if (d.Body == null && Unfinished(d) && !Unfinished(f))
                {
                    // ~unique_ptr<T> in a file that only declares T: another file's can be made.
                    defs[keys.Of(f)] = f;
                    if (users.Remove(d, out List<Func>? all))
                        foreach (Func g in all)
                        {
                            if (g.AliasTo == d) g.AliasTo = f;
                            if (g.Fallback == d) g.Fallback = f;
                            Uses(g, f);
                        }
                    d.AliasTo = f;
                    Uses(d, f);
                    if (d.Referenced) Refer(f);
                    continue;
                }
                f.AliasTo = d;
                Uses(f, d);
                if (f.Referenced) Refer(d);
            }
        Bind:
            foreach (Func f in _prog.Funcs)
                if (OpenFunc(f) && defs.TryGetValue(keys.Of(f), out Func? d) && d != f)
                {
                    f.Fallback = d;
                    Uses(f, d);
                    Refer(d);
                }
            for (; several && nv < _prog.Globals.Count; nv++)
            {
                Var v = _prog.Globals[nv];
                if (!DefinesVar(v) || vars.TryAdd(keys.Of(v), v)) continue;
                Var d = vars[keys.Of(v)];
                if (v.X == null && d.X == null || d == v) continue;
                if (Single(v) && Single(d)) { Twice(v.Pos, v.Name, d.Pos); continue; }
                v.AliasTo = d;
                if (v.X?.TlsInit is { } ti && d.X?.TlsInit is { } to && ti != to) { ti.AliasTo = to; Uses(ti, to); if (ti.Referenced) Refer(to); }
                if (v.Used) UseVar(d);
            }
            foreach (Var v in _prog.Globals)
                if (OpenVar(v) && vars.TryGetValue(keys.Of(v), out Var? d) && d != v)
                {
                    v.Fallback = d;
                    if (v.Used) UseVar(d);
                    if (v.X?.TlsInit is { } ti && d.X?.TlsInit is { } to) { ti.AliasTo = to; Uses(ti, to); if (ti.Referenced) Refer(to); }
                }
            Drain();
        } while (nf < _prog.Funcs.Count || nv < _prog.Globals.Count
            || _prog.Funcs.Exists(f => OpenFunc(f) && defs.TryGetValue(keys.Of(f), out Func? d) && d != f)      // a body of the last round asks for what was declared before
            || _prog.Globals.Exists(v => OpenVar(v) && vars.TryGetValue(keys.Of(v), out Var? d) && d != v));
        if (Engine is { } e) foreach (var (_, x) in _twice.OrderBy(t => t.Pos)) e.Error(x.Diagnostic);
        _twice.Clear();

        void Uses(Func f, Func d)
        {
            ref List<Func>? l = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(users, d, out _);
            (l ??= []).Add(f);
        }
        bool DefinesFunc(Func f) => !(f.Runtime || (f.Static && f.X?.Cls == null) || f.AliasTo != null || !WillHaveBody(f) || (f.X != null && f.X.Scope == null!))
            && (f.X is null or { Make: null, Synth: Synth.None or Synth.Body } or { UserProvided: true });     // the last: T::~T() = default;
        bool DefinesVar(Var v) => !(v.Runtime || !v.Defined || v.IsString || v.AliasTo != null || v.Name.StartsWith('.') || !OutsideLinkage(v));
        bool OpenFunc(Func f) => !f.Runtime && f.Referenced && f.AliasTo == null && !WillHaveBody(f) && (f.Fallback == null || f.Fallback.Runtime);
        bool OpenVar(Var v) => !v.Runtime && !v.Defined && v.AliasTo == null && (v.Fallback == null || v.Fallback.Runtime) && OutsideLinkage(v);
        // The part of the key that is there without making it.
        static string Plain(Func f) => f.X is { CLinkage: false } ? f.Name : f.LinkName;
        static string PlainVar(Var v) => v.X != null ? v.Name : v.LinkName;

        // Of one file: the keys only of what has the name of something without a definition.
        void Wanted()
        {
            var open = new HashSet<string>();
            foreach (Func f in _prog.Funcs) if (OpenFunc(f)) open.Add(Plain(f));
            defs.Clear();
            if (open.Count > 0) foreach (Func f in _prog.Funcs) if (open.Contains(Plain(f)) && DefinesFunc(f)) defs.TryAdd(keys.Of(f), f);
            open.Clear();
            foreach (Var v in _prog.Globals) if (OpenVar(v)) open.Add(PlainVar(v));
            vars.Clear();
            if (open.Count > 0) foreach (Var v in _prog.Globals) if (open.Contains(PlainVar(v)) && DefinesVar(v)) vars.TryAdd(keys.Of(v), v);
            (nf, nv) = (_prog.Funcs.Count, _prog.Globals.Count);
        }
    }

    /// <summary>The program has more files than one, which need each other's explicit instantiations.</summary>
    public bool MoreUnits;

    /// <summary>template class C&lt;int&gt;: all its members are there for other files.</summary>
    private void NeedMembers(CType cls)
    {
        foreach (Func f in _prog.Funcs.FindAll(f => f.X is { Tmpl: null, Make: null, Deleted: false } x && x.Cls?.Struct == cls.Struct && (!x.ReqAt.Has || ReqOk(f)))) NeedBody(f);
        foreach (Sym s in Info(cls).Scope.Map?.Values.ToArray() ?? []) if (s is { Kind: SK.Var, V: { } v, Using: false }) NeedInit(v);
    }

    /// <summary>template int f&lt;int&gt;(int); template void C&lt;int&gt;::m(); template int v&lt;int&gt;; after 'template'.</summary>
    private void NeedInstance()
    {
        Scope at = _scope;
        XSpec s = XSpecifiers();
        var d = new XDecl { A = s.A };
        CType t = XDeclarator(s.Ty, d);
        _scope = at;
        Scope home = d.Id?.In ?? at;
        if (t.Kind != TypeKind.Func)
        {
            if (d.Id is { T: { Kind: TK.Var } vt, Args: { } a }) NeedInit(InstVar(vt, a, d.Pos));
            else if (home.Find(d.Name) is { Kind: SK.Var, V: { } v }) NeedInit(v);
            return;
        }
        if (home.Kind == ScopeKind.Class && d.Id!.Args == null && home.Find(d.Name)?.Fns?.Find(g => SameSig(g.Ty, t, false)) is { } f) { NeedBody(f); return; }
        if (home.Kind == ScopeKind.Class && s.NoType && !d.Id!.Dtor && Specialized(d, t, home, out TArg[] ca) is { } ct) { NeedBody(InstFunc(ct, ca, d.Pos)); return; }
        if (home.Kind == ScopeKind.Class && (d.Id!.Dtor || s.NoType)) { NeedMembers(home.Cls!); return; }
        if (Specialized(d, t, home, out TArg[] args) is { } q) NeedBody(InstFunc(q, args, d.Pos));
    }

    /// <summary>Whether the initialization still counts: that of a variable that another file has as well runs once.</summary>
    private bool Runs(Stmt init) => !_initOf.TryGetValue(init, out Var? v) || v.AliasTo == null;
}
