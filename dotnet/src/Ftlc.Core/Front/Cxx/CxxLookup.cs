namespace Ftlc.Front;

// Scopes and names: unqualified, qualified and argument-dependent lookup, and members of classes with their bases.
public sealed partial class Parser
{
    private bool _cxx;
    private Scope _scope = null!, _global = null!, _root = null!, _std = null!;  // the unit's global namespace, inside the library's
    private bool _lib;                  // the tokens being read are the library's
    private readonly Dictionary<int, Sym?> _cSyms = [];
    private int _nStd;

    private int N(string s) => _names.Intern(s);

    private Scope Push(ScopeKind k) => _scope = new Scope(k, _scope);
    private void Pop() => _scope = _scope.Parent!;

    private Sym Declare(int name, SK kind) => _scope.Put(name, new Sym { Kind = kind, User = !_lib });

    // ---- where the parser is: saved while something else is read ----

    private struct Spot
    {
        public Token[] T;
        public int I, Unevaluated, Loops, PatDepth, Sees;
        public Scope Scope;
        public byte Access;
        public bool Lib, Pat, Runtime;
        public Func? Fn;
        public FnState? State;
        public Expr? This;
        public List<Expr>? Live;
        public bool InFull, Gt, C, Block;
    }

    private Spot Save() => new()
    {
        T = _t, I = _i, Unevaluated = _unevaluated, Loops = _loops, Scope = _scope, Lib = _lib, Pat = _pat, Runtime = _runtime, Fn = _fn, State = _state,
        This = _this, InFull = _inFull, Live = _flags, Gt = _noGt, PatDepth = _patDepth, Sees = _sees, Access = _access, C = _cLinkage, Block = _externBlock,
    };

    private void Restore(in Spot p)
    {
        (_t, _i, _unevaluated, _loops, _scope, _lib, _pat, _runtime, _fn, _state) = (p.T, p.I, p.Unevaluated, p.Loops, p.Scope, p.Lib, p.Pat, p.Runtime, p.Fn, p.State);
        (_this, _inFull, _flags, _noGt, _patDepth, _sees, _access, _cLinkage, _externBlock) = (p.This, p.InFull, p.Live, p.Gt, p.PatDepth, p.Sees, p.Access, p.C, p.Block);
    }

    private void GoTo(Src s, Scope scope)
    {
        _t = s.T!;
        _lib = ReferenceEquals(_t, _libTokens);         // (Also where synthesized code left it off.)
        _i = s.I;
        _scope = scope;
        _sees = int.MaxValue;
    }

    // Functions declared after this are found by their arguments only, and that only in an instance of a template.
    private int _sees = int.MaxValue;

    private static int SeesUpTo(Func f)
    {
        FuncInfo x = f.X!;
        if (x.Sees != 0) return x.Sees;
        if (x.Tmpl != null) return x.Tmpl.Lib ? int.MaxValue : (x.Tmpl.Def ?? x.Tmpl).Seq;
        if (x.Cls == null) return int.MaxValue;
        ClassInfo c = Info(x.Cls);
        if (c.Lambda) return c.LambdaIn != null ? SeesUpTo(c.LambdaIn) : int.MaxValue;
        return c.Tmpl is { Lib: false } t ? (c.Spec ?? t).Seq : int.MaxValue;
    }

    private Src Here => new(_t, _i);

    /// <summary>Reads something at another place, and comes back also when that fails.</summary>
    private T At<T>(Src s, Scope scope, Func<T> read)
    {
        Spot p = Save();
        if (++_nest > 900) throw Err("templates or functions nested too deeply");
        try
        {
            GoTo(s, scope);
            _noGt = _externBlock = false;
            if (ReferenceEquals(s.T, _libTokens)) _cLinkage = false;
            return read();
        }
        finally { _nest--; Restore(p); }
    }

    private int _nest;

    // ---- lookup ----

    private bool Seen(Sym s) => _lib || s.User || s.Hidden != true;

    private Sym? InSpace(Scope ns, int name, int depth = 0)
    {
        if (ns.Prefix != null) return Prefixed(ns, name);
        ns.Lazy?.Load(this, ns, name);
        Sym? s = ns.Find(name);
        if (s == null && ns.Lazy != null && ns.Lazy.LoadAll(this, ns, name, true)) s = ns.Find(name);
        if (s != null && !Seen(s)) s = null;
        if (s is { Kind: not SK.Func }) return s;
        if (s != null && ns == _std) s = WithC(s, name, FromC(name));
        else if (s != null && ns == _global && IsAllocator(name)) s = WithC(s, name, InSpace(_root, name));
        if (ns.InlineKids != null)
            foreach (Scope k in ns.InlineKids)
                if (InSpace(k, name, depth + 1) is { } x) { if (s == null) s = x; else s = Merge(s, x); if (s.Kind != SK.Func) return s; }
        if (ns.Used != null && depth < 20)
        {
            // Names from a using-directive count as if they were here; the namespace's own come first.
            foreach (Scope u in ns.Used)
            {
                if (u == ns) continue;
                if (InSpace(u, name, depth + 1) is not { } x) continue;
                if (s == null) s = x;
                else if (s.Kind == SK.Func && x.Kind == SK.Func) s = Merge(s, x);
            }
        }
        if (s == null && ns == _std && FromC(name) is { } c && (c.Kind != SK.Tag || _names.Name(name) is "tm" or "lconv" or "timespec")) s = c;
        if (s == null && depth == 0 && ns.Parent == _std && ns is { Name: "pmr", Lazy: not null } && !_names.Bytes(name).StartsWith("__"u8)) s = InSpace(_std, N("__ftl_pmr_" + _names.Name(name)));
        if (s == null && ns.Root) s = ns.Parent == null ? FromC(name) : InSpace(ns.Parent, name);
        return s;
    }

    private readonly Dictionary<(Scope, int), (int Object, int Name)> _prefixed = [];

    /// <summary>std::ranges::x is std::__ranges_x; where it is not called, the object that stands for the function if there is one.</summary>
    private Sym? Prefixed(Scope ns, int name)
    {
        if (ns.Find(name) is { } own) return own;
        if (!_prefixed.TryGetValue((ns, name), out var n)) _prefixed[(ns, name)] = n = (ns.Prefix == "__ranges_" ? N("__ranges_obj_" + _names.Name(name)) : 0, N(ns.Prefix + _names.Name(name)));
        if (n.Object != 0 && K is not (Tok.LParen or Tok.Lt or Tok.ColonColon) && InSpace(_std, n.Object) is { } o) return o;
        return InSpace(_std, n.Name);
    }

    private int[]? _allocators;

    private bool IsAllocator(int name) => (_allocators ??= [N("operator new"), N("operator delete"), N("operator new[]"), N("operator delete[]")]).AsSpan().Contains(name);

    private readonly Dictionary<int, (Sym From, int Count, Sym With)> _withC = [];

    /// <summary>std::pow is C's too, except for the signatures the library has itself.</summary>
    private Sym WithC(Sym s, int name, Sym? more)
    {
        int count = (s.Fns?.Count ?? 0) + (s.Tmpls?.Count ?? 0);
        if (_withC.TryGetValue(name, out var c) && c.From == s && c.Count == count) return c.With;
        Sym r = s;
        if (more is { Kind: SK.Func, Fns: { } l } && l.FindAll(f => !(s.Fns?.Exists(g => SameSig(g.Ty, f.Ty, false)) ?? false)) is { Count: > 0 } left)
            r = Merge(s, new Sym { Kind = SK.Func, Name = name, Owner = more.Owner, Fns = left });
        _withC[name] = (s, count, r);
        return r;
    }

    /// <summary>Two declarations of one function of C, in different namespaces.</summary>
    private static bool OneInC(Func a, Func b) => a.X is { CLinkage: true, Cls: null } x && b.X is { CLinkage: true, Cls: null } y && x.Name == y.Name && SameSig(a.Ty, b.Ty, false);

    private static Sym Merge(Sym a, Sym b)
    {
        if (ReferenceEquals(a, b) || a.Kind != SK.Func || b.Kind != SK.Func) return a;
        var m = new Sym { Kind = SK.Func, Name = a.Name, Owner = a.Owner, Access = a.Access, Tag = a.Tag ?? b.Tag, User = a.User || b.User };
        if (a.Fns != null || b.Fns != null) m.Fns = [.. a.Fns ?? [], .. (b.Fns ?? []).Where(g => a.Fns?.Exists(f => f == g || OneInC(f, g)) != true)];
        if (a.Tmpls != null || b.Tmpls != null) m.Tmpls = [.. (a.Tmpls ?? []).Union(b.Tmpls ?? [])];
        return m;
    }

    /// <summary>What the C runtime declares, seen from C++.</summary>
    private Sym? FromC(int name)
    {
        if (_cSyms.TryGetValue(name, out Sym? s)) return s;
        Symbol? y = _names.Name(name) == "atomic_flag" ? null : Lookup(name);        // (The library's is a class.)
        CType? tag = LookupTag(name)?.Ty;
        if (y == null && tag == null) return _cSyms[name] = null;
        s = new Sym { Name = name, Owner = _root, Tag = tag };
        switch (y?.Kind)
        {
            case SymKind.Typedef: s.Kind = SK.Type; s.Ty = y.Ty; break;
            case SymKind.EnumConst: s.Kind = SK.Value; s.Val = IntLit(y.Value, 0, Plain(y.Ty!)); s.Ty = s.Val.Ty; break;
            case SymKind.Var: s.Kind = SK.Var; s.V = y.V; break;
            case SymKind.Func:
                s.Kind = SK.Func;
                y.F!.X ??= new FuncInfo { Scope = _root, CLinkage = true, Name = name };
                s.Fns = [y.F];
                break;
            default: s.Kind = SK.Tag; s.Ty = tag; s.Tag = null; break;
        }
        return _cSyms[name] = s;
    }

    /// <summary>Unqualified lookup.</summary>
    private Sym? Find(int name, bool types = false)
    {
        List<Scope>? used = null;
        Sym? inDep = null;
        // Out of what the program adds to std comes the program's global namespace, not the library's.
        for (Scope? s = _scope; s != null; s = s.Parent == _root && s != _global && !_lib ? _global : s.Parent)
        {
            Sym? y;
            if (s.Kind == ScopeKind.Class) y = MemberOf(s.Cls!, name);
            else if (s.Kind == ScopeKind.Namespace)
            {
                y = InSpace(s, name);
                // The program's part of namespace std sees the program's global names.
                if (s == _root && !_lib && (y == null || !y.User) && InSpace(_global, name) is { } own) y = own;
                if (used != null && (y == null || (types && !IsTypeSym(y)) || y.Kind == SK.Func))
                    foreach (Scope u in used)
                        if (InSpace(u, name) is { } x) { if (y == null || (types && !IsTypeSym(y))) y = x; else if (x.Kind == SK.Func) y = Merge(y, x); }
            }
            else
            {
                y = s.Map != null && s.Map.TryGetValue(name, out Sym? f) ? f : null;
                if (s.Used != null) (used ??= []).AddRange(s.Used);
            }
            if (y != null && (!types || IsTypeSym(y)))
            {
                // In a dependent base: a name outside of the class goes first, if there is one.
                if (!_lib && s.Kind == ScopeKind.Class && FromDependent(s.Cls!, name)) { inDep ??= y; continue; }
                return inDep != null && y.Hidden ? inDep : y;
            }
        }
        return inDep;
    }

    private bool FromDependent(CType cls, int name)
    {
        ClassInfo c = Info(cls);
        if (c.Bases.Count == 0 || c.Scope.Map?.ContainsKey(name) == true) return false;
        foreach (BaseInfo b in c.Bases) if (MemberOf(b.Ty, name) != null) return b.Dependent;
        return false;
    }

    /// <summary>A name that a template's argument is bound to.</summary>
    private bool Bound(int name)
    {
        for (Scope? s = _scope; s is { Kind: not ScopeKind.Namespace }; s = s.Parent)
            if (s.Find(name) != null) return s.Kind == ScopeKind.Template;
        return false;
    }

    private static bool IsTypeSym(Sym s) => s.Kind is SK.Type or SK.Tag or SK.Namespace || s.Tag != null || (s.Kind == SK.Template && s.T!.Kind is TK.Class or TK.Alias or TK.Param)
        || (s.Kind == SK.Pack && s.Elems != null);

    /// <summary>A member of a class or of its bases; for functions the using-declarations are resolved already.</summary>
    private Sym? MemberOf(CType cls, int name)
    {
        ClassInfo c = Info(cls);
        if (!c.Laid && !c.Completing) Complete(cls);
        if (c.Scope.Map != null && c.Scope.Map.TryGetValue(name, out Sym? s)) return s;
        foreach (BaseInfo b in c.Bases)
            if (MemberOf(b.Ty, name) is { } x) return x;
        return null;
    }

    private Sym? InScope(Scope s, int name) => s.Kind == ScopeKind.Namespace ? InSpace(s, name) : s.Kind == ScopeKind.Class ? MemberOf(s.Cls!, name) : s.Find(name);

    // ---- argument-dependent lookup ----

    private void Associated(CType t, HashSet<Scope> spaces, HashSet<object> seen)
    {
        while (t.Kind is TypeKind.Ptr or TypeKind.Array or TypeKind.Ref or TypeKind.RRef) t = t.Base!;
        if (t.Enum is { } en) { if (en.Outer is not { } o) return; Add(o.Space); if (o.Kind == ScopeKind.Class) seen.Add(o.Cls!.Struct!); return; }
        switch (t.Kind)
        {
            case TypeKind.Func:
                Associated(t.Base!, spaces, seen);
                foreach (CType p in t.Params) Associated(p, spaces, seen);
                return;
            case TypeKind.MemPtr: Associated(t.X!.Class!, spaces, seen); Associated(t.Base!, spaces, seen); return;
            case TypeKind.Struct:
            {
                // (A class that only encloses another counts without its bases, and as far as it is read.)
                ClassInfo c = Info(t);
                seen.Add(t.Struct!);
                if (!seen.Add(c)) return;
                if (c.Scope == null!) return;
                if (c.FromC) { spaces.Add(_global); return; }
                Add(c.Scope.Space);
                if ((c.Body.Has || c.Tmpl != null) && !c.Completing) Complete(t, soft: true);
                foreach (BaseInfo b in c.Bases) Associated(b.Ty, spaces, seen);
                if (c.Outer != null) seen.Add(c.Outer.Struct!);
                Args(c.Args);
                return;
            }
        }
        void Args(TArg[] a)
        {
            foreach (TArg x in a)
            {
                if (x.Pack != null) Args(x.Pack);
                else if (x.Ty != null) Associated(x.Ty, spaces, seen);
                else if (x.T != null) Add(x.T.Scope.Space);
            }
        }
        void Add(Scope s) { while (s.Inline && s.Parent != null) s = s.Parent; spaces.Add(s); }
    }

    /// <summary>Adds the functions that the arguments' namespaces and friends give.</summary>
    private void Adl(int name, ReadOnlySpan<Expr> args, List<Func> fns, List<Template> tmpls)
    {
        var spaces = new HashSet<Scope>();
        var seen = new HashSet<object>();
        foreach (Expr a in args)
        {
            if (a.Kind == ExprKind.Ovl)
            {
                if (a.X!.Fns != null) foreach (Func f in a.X.Fns) Associated(f.Ty, spaces, seen);
                continue;
            }
            if (a.Kind == ExprKind.List) continue;
            Associated(a.Ty, spaces, seen);
        }
        foreach (Scope s in spaces)
        {
            AddFrom(s);
            if (s.InlineKids != null) foreach (Scope k in s.InlineKids) AddFrom(k);
        }
        foreach (object o in seen)
            if (o is StructDef { X.Friends: { } fr })
                foreach (object f in fr)
                {
                    if (f is Func g && g.X!.Name == name) { if (!fns.Contains(g)) fns.Add(g); }
                    else if (f is Template t && t.Name == name && !tmpls.Contains(t) && !(t.Def is { } td && tmpls.Contains(td))) tmpls.Add(t);
                }
        void AddFrom(Scope s)
        {
            s.Lazy?.Load(this, s, name);
            if (s.Find(name) is not { Kind: SK.Func } y) return;
            if (y.Fns != null) foreach (Func f in y.Fns) if (!fns.Contains(f)) fns.Add(f);
            if (y.Tmpls != null) foreach (Template t in y.Tmpls) if (!tmpls.Contains(t)) tmpls.Add(t);
        }
    }

    // ---- classes as scopes ----

    /// <summary>Where <paramref name="to"/> is a base of <paramref name="from"/>: how many there are, and the way.</summary>
    private int BasePath(CType from, CType to, out List<BaseInfo>? path)
    {
        path = null;
        if (from.Struct == to.Struct) { path = []; return 1; }
        Complete(from, soft: true);
        int n = 0;
        bool viaVirtual = false;
        foreach (BaseInfo b in Info(from).Bases)
        {
            int k = BasePath(b.Ty, to, out var p);
            if (k == 0) continue;
            bool v = b.Virtual || p!.Exists(x => x.Virtual);
            if (n > 0 && v && viaVirtual)
            {
                // The same virtual base again: one way that is open is enough.
                p!.Insert(0, b);
                if (path!.Exists(q => q.Access != 0) && !p.Exists(q => q.Access != 0)) path = p;
                continue;
            }
            n += k;
            viaVirtual = v;
            if (path == null) { p!.Insert(0, b); path = p; }
        }
        return n;
    }

    private bool DerivedFrom(CType from, CType to) => from.Kind == TypeKind.Struct && to.Kind == TypeKind.Struct && from.Struct != to.Struct && BasePath(from, to, out _) > 0;

    /// <summary>The class around the code being read, for access and implicit 'this'.</summary>
    private CType? EnclosingClass()
    {
        for (Scope? s = _scope; s != null; s = s.Parent) if (s.Kind == ScopeKind.Class) return s.Cls;
        return null;
    }

    /// <summary>Whether the current place may name a member of that access, found in <paramref name="owner"/>.</summary>
    private bool MayAccess(CType owner, byte access, CType? via = null)
    {
        if (access == 0 || _noAccess > 0) return true;
        ClassInfo o = Info(owner);
        for (Scope? s = _scope; s != null; s = s.Parent)
        {
            if (s.Kind == ScopeKind.Class)
            {
                CType c = s.Cls!;
                if (c.Struct == owner.Struct || (access == 1 && DerivedFrom(c, owner))) return true;
                if (Befriended(o, c)) return true;
                if (_fn?.X is { } me && me.Cls?.Struct == c.Struct && o.Friends?.Contains(_fn) == true) return true;
                if (via != null && access == 1 && IsClass(via) && Befriended(Info(via), c)) return true;
            }
            else if (s.Kind == ScopeKind.Params && s.Fn is { } f)
            {
                if (o.Friends != null && (o.Friends.Contains(f) || (f.X!.Tmpl != null && FriendTemplate(o, f.X.Tmpl)))) return true;
                if (via != null && access == 1 && IsClass(via) && Info(via).Friends is { } vf && vf.Contains(f)) return true;
            }
        }
        return false;
    }

    private static bool FriendTemplate(ClassInfo o, Template t)
    {
        foreach (object f in o.Friends!) if (f is Template g && (g == t || g.Def == t || t.Def == g)) return true;
        return false;
    }

    private bool Befriended(ClassInfo o, CType c)
    {
        if (o.Friends == null) return false;
        if (o.Friends.Contains(c.Struct!)) return true;
        ClassInfo i = Info(c);
        return i.Tmpl != null && o.Friends.Contains(i.Tmpl);
    }

    private int _noAccess;

    // What the type before a declarator may not name, unless the declarator is a member of the class: A::Private A::f().
    private List<(CType Owner, byte Access, int Pos, string Name)>? _late;

    private Scope? _lateScope;

    /// <summary>The type before the declarator of a class template's member: it may name what only members may.</summary>
    private XSpec MemberSpecs()
    {
        _noAccess++;
        try { return XSpecifiers(); }
        finally { _noAccess--; }
    }

    private void LateAccess(XDecl d)
    {
        if (_late is not { } l) return;
        _late = null;
        if (l.Count == 0) return;
        Scope at = _scope;
        if (d.Id?.In is { } home) _scope = home;
        foreach (var (owner, access, pos, name) in l) CheckAccess(owner, access, pos, name);
        _scope = at;
    }

    /// <summary>Whether a using-declaration in <paramref name="cls"/> or a base of it lets others use a base's member.</summary>
    private static bool Opened(CType cls, Func f)
    {
        ClassInfo x = Info(cls);
        if (x.Opened != null && (x.Opened.Contains(f) || f.X!.Tmpl is { } t && x.Opened.Contains(t))) return true;
        foreach (BaseInfo b in x.Bases) if (Opened(b.Ty, f)) return true;
        return false;
    }

    private void CheckAccess(CType owner, byte access, int pos, Func f, CType? via = null)
    {
        if (access != 0 && !_lib && !MayAccess(owner, access, via) && !(via != null && IsClass(via) && Opened(via, f))) CheckAccess(owner, access, pos, Pretty(f), via);
    }

    private void CheckAccess(CType owner, byte access, int pos, string name, CType? via = null)
    {
        if (access == 0 || _lib || MayAccess(owner, access, via)) return;
        if (_late != null && _scope == _lateScope && _sfinae == 0) { _late.Add((owner, access, pos, name)); return; }
        throw Err(pos, $"'{name}' is {(access == 1 ? "protected" : "private")} within this context");
    }
}
